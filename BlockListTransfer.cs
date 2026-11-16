using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Il2CppBigscreen;
using Il2CppBigscreen.Cloud;
using Il2CppBigscreen.UI;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

namespace BigscreenModeratorAlerts
{
    internal sealed class BlockListTransfer
    {
        private const long MaxImportBytes = 5 * 1024 * 1024;
        private readonly MelonLogger.Instance logger;
        private readonly ImportRequestPacer requestPacer = new ImportRequestPacer();
        private object? routine;
        private Il2CppSystem.Threading.CancellationTokenSource? cancellation;
        private bool busy;
        private string status = "idle";

        public BlockListTransfer(MelonLogger.Instance logger) => this.logger = logger;

        public bool Busy => busy;
        public string Status => status;
        private static string DirectoryPath => Path.Combine(MelonEnvironment.UserDataDirectory, "ModeratorAlerts", "BlockLists");
        private static string ImportPath => Path.Combine(DirectoryPath, "import.json");

        public void Start(bool import)
        {
            if (busy)
            {
                Notify("Block-list transfer already in progress.");
                return;
            }
            cancellation = new Il2CppSystem.Threading.CancellationTokenSource();
            busy = true;
            status = "busy";
            Notify(import ? "Importing blocked users..." : "Exporting blocked users and friends...");
            routine = MelonCoroutines.Start(Run(import));
        }

        public void Stop()
        {
            cancellation?.Cancel();
            if (routine != null)
                MelonCoroutines.Stop(routine);
            Finish();
        }

        private void Finish()
        {
            routine = null;
            busy = false;
            cancellation?.Dispose();
            cancellation = null;
        }

        private IEnumerator Run(bool import)
        {
            IEnumerator worker = Transfer(import);
            while (true)
            {
                bool more;
                object? current = null;
                try
                {
                    more = worker.MoveNext();
                    if (more)
                        current = worker.Current;
                }
                catch (Exception ex)
                {
                    Finish();
                    Fail(ex.Message);
                    yield break;
                }
                if (!more)
                    break;
                yield return current;
            }
            Finish();
            status = "success";
        }

        private IEnumerator Transfer(bool import)
        {
            List<BlockEntry>? imported = null;
            if (import)
            {
                var file = new FileInfo(ImportPath);
                if (!file.Exists)
                    throw new FileNotFoundException("Import file not found. See the Moderator Alerts README for its location.");
                if (file.Length > MaxImportBytes)
                    throw new InvalidDataException("Import file exceeds the 5 MB safety limit.");
                imported = BlockListData.Parse(File.ReadAllText(ImportPath, Encoding.UTF8));
            }

            string accountId = CurrentAccountId();
            if (string.IsNullOrWhiteSpace(accountId))
                throw new InvalidOperationException("Bigscreen account is not ready.");
            var token = (cancellation ?? throw new InvalidOperationException("Transfer cancellation source is unavailable.")).Token;
            var friends = new List<BlockEntry>();
            IEnumerator friendRequest = FetchUsers(true, friends, accountId, token, import);
            while (friendRequest.MoveNext())
                yield return friendRequest.Current;
            friends = BlockListData.Normalize(friends);
            var existing = new List<BlockEntry>();
            IEnumerator blockRequest = FetchUsers(false, existing, accountId, token, import);
            while (blockRequest.MoveNext())
                yield return blockRequest.Current;
            existing = BlockListData.Normalize(existing);
            if (!import)
            {
                string blockJson = BlockListData.Serialize(existing);
                string friendsJson = BlockListData.SerializeFriends(friends);
                Directory.CreateDirectory(DirectoryPath);
                string suffix = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") +
                    "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json";
                string friendsPath = Path.Combine(DirectoryPath, "friends-" + suffix);
                string blockPath = Path.Combine(DirectoryPath, "blocked-users-" + suffix);
                try
                {
                    WriteSnapshot(friendsPath, friendsJson);
                    WriteSnapshot(blockPath, blockJson);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    throw new IOException($"Export failed; an incomplete pair may exist at {friendsPath} and {blockPath}. {ex.Message}", ex);
                }
                logger.Msg($"Block and friends lists exported to {DirectoryPath}.");
                Notify($"Exported {existing.Count} blocked users and {friends.Count} friends.");
                yield break;
            }

            List<BlockEntry> missing = BlockListData.MissingFrom(imported!, existing, friends, accountId,
                out int skippedFriends, out bool skippedSelf);
            int added = 0;
            foreach (BlockEntry user in missing)
            {
                IEnumerator wait = WaitForImportRequest();
                while (wait.MoveNext())
                    yield return wait.Current;
                EnsureAccount(accountId);
                var lookup = Api.GetSocialProfile(user.SocialId, token);
                if (lookup == null)
                    throw new InvalidOperationException($"Import stopped after {added} additions: profile request did not start.");
                while (!lookup.IsCompleted)
                    yield return null;
                requestPacer.RequestCompleted();
                EnsureAccount(accountId);
                if (lookup.IsCanceled)
                    throw new InvalidOperationException($"Import cancelled after {added} additions; existing blocks were preserved.");
                if (lookup.IsFaulted)
                    throw new InvalidOperationException($"Profile check failed after {added} additions: {lookup.Exception}. Existing blocks were preserved.");
                var profile = lookup.Result;
                if (profile == null || profile.SocialId != user.SocialId)
                    throw new InvalidOperationException($"Import stopped after {added} additions: profile check was incomplete.");
                if (profile.SocialGraphType == SocialGraphType.Friends)
                {
                    skippedFriends++;
                    continue;
                }
                if (profile.SocialGraphType == SocialGraphType.Blocked)
                    continue;
                if (string.Equals(profile.SocialId, accountId, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Import stopped after {added} additions: cannot block the current account.");
                wait = WaitForImportRequest();
                while (wait.MoveNext())
                    yield return wait.Current;
                EnsureAccount(accountId);
                var request = Api.BlockUser(profile, token);
                if (request == null)
                    throw new InvalidOperationException($"Import stopped after {added} additions: request did not start.");
                while (!request.IsCompleted)
                    yield return null;
                requestPacer.RequestCompleted();
                EnsureAccount(accountId);
                if (request.IsCanceled)
                    throw new InvalidOperationException($"Import cancelled after {added} additions. Existing blocks were preserved; retry the import.");
                if (request.IsFaulted)
                    throw new InvalidOperationException($"Import failed after {added} additions: {request.Exception}. Existing blocks were preserved; retry the import.");
                if (!request.Result)
                    throw new InvalidOperationException($"Bigscreen rejected an import after {added} additions. Existing blocks were preserved; retry the import.");
                added++;
            }
            string selfMessage = skippedSelf ? ", own account skipped" : "";
            logger.Msg($"Block-list import completed: {added} added, {skippedFriends} friends skipped{selfMessage}.");
            Notify($"Import complete: {added} added, {skippedFriends} friends skipped{selfMessage}. Restart Bigscreen to refresh.");
        }

        private IEnumerator FetchUsers(bool friends, List<BlockEntry> users, string accountId,
            Il2CppSystem.Threading.CancellationToken token, bool import)
        {
            var seenCursors = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            int pages = 0;
            bool legacyBlockApi = false;
            string label = friends ? "Friends" : "Block";
            while (true)
            {
                if (import)
                {
                    IEnumerator wait = WaitForImportRequest();
                    while (wait.MoveNext())
                        yield return wait.Current;
                }
                EnsureAccount(accountId);
                if (++pages > 10000)
                    throw new InvalidOperationException($"{label}-list pagination exceeded the safety limit.");
                var elapsed = Stopwatch.StartNew();
                var request = friends ? Api.GetFriendsList(cursor, token) :
                    legacyBlockApi ? Api.GetBlockList(cursor, token) : Api.GetBlockList2(cursor, token);
                if (request == null)
                    throw new InvalidOperationException($"Bigscreen did not start the {label.ToLowerInvariant()}-list request.");
                while (!request.IsCompleted)
                    yield return null;
                requestPacer.RequestCompleted();
                EnsureAccount(accountId);
                if (request.IsCanceled)
                    throw new InvalidOperationException($"{label}-list request was cancelled after {elapsed.Elapsed.TotalSeconds:F1}s (transfer cancellation requested: {token.IsCancellationRequested}).");
                if (request.IsFaulted)
                    throw new InvalidOperationException($"Bigscreen {label.ToLowerInvariant()}-list request failed: " + request.Exception);
                var result = request.Result;
                if (result == null || result.Items == null)
                {
                    string detail = result == null ? "null result" : "null items";
                    if (!friends && !import && pages == 1 && !legacyBlockApi)
                    {
                        logger.Warning($"GetBlockList2 returned {detail} on page 1; retrying export with GetBlockList.");
                        legacyBlockApi = true;
                        pages = 0;
                        continue;
                    }
                    string method = friends ? "GetFriendsList" : legacyBlockApi ? "GetBlockList" : "GetBlockList2";
                    throw new InvalidOperationException($"Bigscreen {method} returned {detail} on page {pages}; transfer stopped.");
                }
                foreach (SocialGraphItem item in result.Items)
                {
                    if (item == null || item.Profile == null || string.IsNullOrWhiteSpace(item.Profile.SocialId))
                        throw new InvalidOperationException($"Bigscreen returned a {label.ToLowerInvariant()}-list user without a social ID.");
                    users.Add(new BlockEntry { SocialId = item.Profile.SocialId, Username = item.Profile.Username });
                    if (users.Count > 10000)
                        throw new InvalidOperationException($"{label} list exceeds the 10,000-user safety limit.");
                }
                cursor = result.CursorId;
                if (string.IsNullOrEmpty(cursor))
                    break;
                if (!seenCursors.Add(cursor))
                    throw new InvalidOperationException($"Bigscreen repeated a {label.ToLowerInvariant()}-list cursor; transfer stopped.");
            }
            if (!friends && !import)
                logger.Msg($"Block-list export used {(legacyBlockApi ? "GetBlockList" : "GetBlockList2")}: {pages} page(s), {users.Count} entries.");
        }

        private IEnumerator WaitForImportRequest()
        {
            double remaining;
            while ((remaining = requestPacer.RemainingSeconds()) > 0)
                yield return new WaitForSecondsRealtime((float)remaining);
        }

        private static void WriteSnapshot(string path, string json)
        {
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(json);
        }

        private static string CurrentAccountId()
        {
            return BIG_STATIC_SINGLETONS.localUserModel?.CurrentUser?.Profile?.SocialId ?? "";
        }

        private static void EnsureAccount(string accountId)
        {
            if (CurrentAccountId() != accountId)
                throw new InvalidOperationException("Account changed during transfer; operation stopped.");
        }

        private void Fail(string message)
        {
            status = "failure";
            logger.Error("Block-list transfer failed: " + message);
            Notify("Block-list transfer failed. Check MelonLoader log and README.");
        }

        private static void Notify(string message)
        {
            if (BIG_STATIC_SINGLETONS.bigTabletUI != null)
                BIG_STATIC_SINGLETONS.bigTabletUI.ShowFloatingNotification(message, (BigUIState)19, 5f, "f129", "");
        }
    }
}
