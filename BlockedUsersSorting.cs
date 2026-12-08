using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppBigscreen;
using Il2CppBigscreen.Cloud;
using Il2CppBigscreen.UI;
using MelonLoader;

namespace BigscreenModeratorAlerts
{
    internal sealed class BlockedUsersSorting
    {
        private readonly MelonLogger.Instance logger;
        private SocialBlockedTablePage? page;
        private SocialGraphTableDataSource? source;
        private Il2CppSystem.Threading.CancellationTokenSource? cancellation;
        private object? routine;

        public BlockedUsersSorting(MelonLogger.Instance logger) => this.logger = logger;

        public void Start(SocialBlockedTablePage currentPage, Il2CppSystem.Threading.Tasks.Task initialLoad)
        {
            Stop();
            page = currentPage;
            source = currentPage.dataSource;
            if (source == null || initialLoad == null)
            {
                Fail("Blocked-user page or initial load is unavailable.");
                return;
            }
            cancellation = new Il2CppSystem.Threading.CancellationTokenSource();
            routine = MelonCoroutines.Start(Run(initialLoad));
        }

        public bool SuppressPrefetch(SocialGraphTableDataSource candidate)
        {
            return page != null && page.gameObject.activeInHierarchy && source != null &&
                source.Pointer == candidate.Pointer;
        }

        public void Stop()
        {
            cancellation?.Cancel();
            if (routine != null)
                MelonCoroutines.Stop(routine);
            Clear();
        }

        private void Clear()
        {
            routine = null;
            cancellation?.Dispose();
            cancellation = null;
            source = null;
            page = null;
        }

        private IEnumerator Run(Il2CppSystem.Threading.Tasks.Task initialLoad)
        {
            IEnumerator worker = Load(initialLoad);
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
                    routine = null;
                    Fail(ex.Message);
                    yield break;
                }
                if (!more)
                    break;
                yield return current;
            }
            routine = null;
        }

        private IEnumerator Load(Il2CppSystem.Threading.Tasks.Task initialLoad)
        {
            while (!initialLoad.IsCompleted)
            {
                if (!PageAvailable())
                {
                    cancellation?.Cancel();
                    Clear();
                    yield break;
                }
                yield return null;
            }
            if (initialLoad.IsCanceled || initialLoad.IsFaulted)
                throw new InvalidOperationException("Initial blocked-user list failed or was cancelled: " + initialLoad.Exception);
            yield return null;
            if (!PageAvailable())
            {
                cancellation?.Cancel();
                Clear();
                yield break;
            }

            string accountId = BIG_STATIC_SINGLETONS.localUserModel?.CurrentUser?.Profile?.SocialId ?? "";
            if (string.IsNullOrWhiteSpace(accountId))
                throw new InvalidOperationException("Bigscreen account is not ready.");
            var token = cancellation!.Token;
            var items = new List<SocialGraphItem>();
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            bool legacy = false;
            int pages = 0;
            while (true)
            {
                if (++pages > 10000)
                    throw new InvalidOperationException("Blocked-user pagination exceeded the safety limit.");
                var request = legacy ? Api.GetBlockList(cursor, token) : Api.GetBlockList2(cursor, token);
                if (request == null)
                    throw new InvalidOperationException("Blocked-user request did not start.");
                while (!request.IsCompleted)
                {
                    if (!PageAvailable())
                    {
                        cancellation?.Cancel();
                        Clear();
                        yield break;
                    }
                    yield return null;
                }
                if (!PageAvailable())
                {
                    cancellation?.Cancel();
                    Clear();
                    yield break;
                }
                if (BIG_STATIC_SINGLETONS.localUserModel?.CurrentUser?.Profile?.SocialId != accountId)
                    throw new InvalidOperationException("Account changed while loading blocked users.");
                if (request.IsCanceled || request.IsFaulted)
                    throw new InvalidOperationException("Blocked-user request failed or was cancelled: " + request.Exception);
                var result = request.Result;
                if (result == null || result.Items == null)
                {
                    if (pages == 1 && !legacy)
                    {
                        logger.Warning("Blocked-user list returned an incomplete response; trying the alternate API.");
                        legacy = true;
                        pages = 0;
                        continue;
                    }
                    throw new InvalidOperationException("Blocked-user list returned an incomplete response.");
                }
                foreach (SocialGraphItem item in result.Items)
                {
                    if (item == null || item.Profile == null)
                        throw new InvalidOperationException("Blocked-user list contains an incomplete entry.");
                    items.Add(item);
                    if (items.Count > 10000)
                        throw new InvalidOperationException("Blocked-user list exceeds the 10,000-user safety limit.");
                }
                cursor = result.CursorId;
                if (string.IsNullOrEmpty(cursor))
                    break;
                if (!cursors.Add(cursor))
                    throw new InvalidOperationException("Blocked-user list repeated a pagination cursor.");
            }

            var ordered = BlockListOrder.NewestFirst(items, item => item.CreatedAt.Ticks);
            var newItems = new Il2CppSystem.Collections.Generic.List<SocialGraphItem>();
            foreach (SocialGraphItem item in ordered)
                newItems.Add(item);

            var table = (UITableView)page!.tableView;
            var visible = new List<IndexPath>();
            foreach (var cellObject in table.visibleCells)
            {
                var cell = cellObject.GetComponent<BigTableViewCell>();
                if (cell != null)
                {
                    IndexPath path = table.IndexPathForCell(cell);
                    if (path != null && path.Row >= 0 && path.Row < ordered.Count)
                        visible.Add(path);
                }
            }
            source!.graphItems = newItems;
            source.CursorId = null;
            table.UpdateList();
            foreach (IndexPath path in visible)
                table.reloadRow(path);
            logger.Msg($"Sorted {ordered.Count} blocked users by most recently blocked.");
        }

        private bool PageAvailable() => page != null && page.gameObject.activeInHierarchy;

        private void Fail(string message)
        {
            Stop();
            logger.Error("Cannot sort blocked users: " + message);
            if (BIG_STATIC_SINGLETONS.bigTabletUI != null)
                BIG_STATIC_SINGLETONS.bigTabletUI.ShowFloatingNotification(
                    "Cannot sort blocked users. Check MelonLoader log.", (BigUIState)19, 5f, "f129", "");
        }
    }
}
