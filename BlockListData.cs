using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BigscreenModeratorAlerts
{
    internal sealed class BlockEntry
    {
        [JsonPropertyName("socialId")]
        public string? SocialId { get; set; }

        [JsonPropertyName("username")]
        public string? Username { get; set; }
    }

    internal sealed class BlockSnapshot
    {
        [JsonPropertyName("format")]
        public string? Format { get; set; }

        [JsonPropertyName("users")]
        public List<BlockEntry?>? Users { get; set; }
    }

    internal static class BlockListData
    {
        private const string BlockFormat = "bigscreen-moderator-block-list-v1";
        private const string FriendsFormat = "bigscreen-moderator-friends-list-v1";
        private const int MaxUsers = 10000;
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true };

        public static List<BlockEntry> Parse(string json)
        {
            BlockSnapshot? snapshot = JsonSerializer.Deserialize<BlockSnapshot>(json);
            if (snapshot == null || snapshot.Format != BlockFormat || snapshot.Users == null)
                throw new FormatException("Invalid block-list format or missing users.");
            return Normalize(snapshot.Users);
        }

        public static string Serialize(List<BlockEntry> users) => Serialize(users, BlockFormat);

        public static string SerializeFriends(List<BlockEntry> users) => Serialize(users, FriendsFormat);

        private static string Serialize(List<BlockEntry> users, string format)
        {
            var validated = Normalize(users);
            return JsonSerializer.Serialize(new BlockSnapshot
            {
                Format = format,
                Users = validated.ConvertAll<BlockEntry?>(user => user)
            }, Options);
        }

        public static List<BlockEntry> MissingFrom(List<BlockEntry> imported, List<BlockEntry> existing,
            List<BlockEntry> friends, string accountId, out int skippedFriends, out bool skippedSelf)
        {
            if (string.IsNullOrWhiteSpace(accountId))
                throw new ArgumentException("Current account ID is missing.", nameof(accountId));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (BlockEntry user in Normalize(existing))
                ids.Add(user.SocialId!);
            var friendIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BlockEntry user in Normalize(friends))
                friendIds.Add(user.SocialId!);
            var result = new List<BlockEntry>();
            skippedFriends = 0;
            skippedSelf = false;
            foreach (BlockEntry user in Normalize(imported))
            {
                if (string.Equals(user.SocialId, accountId, StringComparison.Ordinal))
                    skippedSelf = true;
                else if (friendIds.Contains(user.SocialId!))
                    skippedFriends++;
                else if (ids.Add(user.SocialId!))
                    result.Add(user);
            }
            return result;
        }

        public static List<BlockEntry> Normalize(IEnumerable<BlockEntry?> users)
        {
            var result = new List<BlockEntry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            int count = 0;
            foreach (BlockEntry? user in users)
            {
                if (++count > MaxUsers)
                    throw new FormatException("Block list exceeds the 10,000-user safety limit.");
                if (user == null || string.IsNullOrWhiteSpace(user.SocialId) || user.SocialId.Length > 256)
                    throw new FormatException("Block list contains a missing or invalid social ID.");
                string id = user.SocialId;
                foreach (char character in id)
                    if (char.IsWhiteSpace(character) || char.IsControl(character))
                        throw new FormatException("Block list contains a malformed social ID.");
                if (user.Username != null && user.Username.Length > 256)
                    throw new FormatException("Block list contains an invalid username.");
                if (ids.Add(id))
                    result.Add(new BlockEntry { SocialId = id, Username = user.Username });
            }
            return result;
        }
    }
}
