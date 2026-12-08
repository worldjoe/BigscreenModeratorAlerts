using System;
using System.Collections.Generic;
using System.Text.Json;
using BigscreenModeratorAlerts;

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

Check(SpeechTracker.WithinWindow(599.99f), "under ten minutes");
Check(!SpeechTracker.WithinWindow(600f), "ten-minute boundary");
Check(!SpeechTracker.WithinWindow(-1f), "negative age");
Check(!SpeechTracker.WithinWindow(float.NaN), "unknown age");
Check(!SpeechTracker.WithinWindow(float.PositiveInfinity), "infinite age");
Check(SpeechTracker.WithinObservedWindow(1, 1200), "existing user qualifies after local arrival");
Check(SpeechTracker.WithinObservedWindow(599.99, float.NaN), "unknown user age qualifies within local arrival window");
Check(!SpeechTracker.WithinObservedWindow(600, 1200), "existing user expires at ten minutes after local arrival");
Check(SpeechTracker.WithinObservedWindow(900, 599.99f), "later arrival gets their own ten minutes");
Check(!SpeechTracker.WithinObservedWindow(900, 600), "later arrival expires at their ten-minute boundary");
Check(!SpeechTracker.WithinObservedWindow(600, float.NaN), "unknown user age after local window");
Check(!SpeechTracker.WithinObservedWindow(double.NaN, float.NaN), "unknown ages are ineligible");
Check(SpeechTracker.Eligible(true, AlertMode.FirstTenMinutes, true, false), "timed mode");
Check(!SpeechTracker.Eligible(true, AlertMode.FirstTenMinutes, false, false), "timed expiration");
Check(!SpeechTracker.Eligible(true, AlertMode.Always, true, true), "friend exclusion");
Check(SpeechTracker.Eligible(true, AlertMode.Always, false, false), "always mode");
Check(!SpeechTracker.Eligible(false, AlertMode.Always, true, false), "master switch");
Check(!SpeechTracker.Eligible(true, AlertMode.Off, true, false), "room mode off");
Check(SpeechTracker.TryParseMode("first", out var selected) && selected == AlertMode.FirstTenMinutes, "saved timed mode");
Check(SpeechTracker.TryParseMode("always", out selected) && selected == AlertMode.Always, "saved always mode");
Check(SpeechTracker.TryParseMode("off", out selected) && selected == AlertMode.Off, "saved off mode");
Check(!SpeechTracker.TryParseMode("unknown", out selected) && selected == AlertMode.FirstTenMinutes, "invalid saved mode reported with default");

var blocks = new List<(string Id, long Time)>
{
    ("old", 10), ("same-1", 20), ("unknown", 0), ("new", 30), ("same-2", 20)
};
var sortedBlocks = BlockListOrder.NewestFirst(blocks, block => block.Time);
Check(string.Join(",", sortedBlocks.ConvertAll(block => block.Id)) == "new,same-1,same-2,old,unknown",
    "blocked users sort newest first across pages, preserving ties and placing missing timestamps last");
Check(blocks[0].Id == "old" && BlockListOrder.NewestFirst(new List<long>(), value => value).Count == 0,
    "sorting preserves input and handles an empty list");

var backup = BlockListData.Serialize(new List<BlockEntry>
{
    new BlockEntry { SocialId = "id-1", Username = "One" },
    new BlockEntry { SocialId = "id-2", Username = "Two" },
    new BlockEntry { SocialId = "id-1", Username = "Duplicate" }
});
var restored = BlockListData.Parse(backup);
Check(restored.Count == 2 && restored[0].SocialId == "id-1" && restored[1].Username == "Two", "block list round trip and deduplication");
var friendList = new List<BlockEntry> { new BlockEntry { SocialId = "id-2", Username = "Renamed friend" } };
var existing = new List<BlockEntry> { new BlockEntry { SocialId = "id-1", Username = "Renamed" } };
var missing = BlockListData.MissingFrom(restored, existing, friendList, "id-self", out int skippedFriends, out bool skippedSelf);
Check(missing.Count == 0 && skippedFriends == 1 && !skippedSelf, "merge skips friends by ID and preserves existing blocks");
var withNew = new List<BlockEntry>(restored) { new BlockEntry { SocialId = "id-3", Username = "New" } };
missing = BlockListData.MissingFrom(withNew, existing, friendList, "id-self", out skippedFriends, out skippedSelf);
Check(missing.Count == 1 && missing[0].SocialId == "id-3" && skippedFriends == 1, "merge adds only non-friends");
var duplicates = new List<BlockEntry>(withNew)
{
    new BlockEntry { SocialId = "id-2", Username = "Duplicate friend" },
    new BlockEntry { SocialId = "id-3", Username = "Duplicate non-friend" }
};
var blockedIncludingFriend = new List<BlockEntry>(restored);
missing = BlockListData.MissingFrom(duplicates, blockedIncludingFriend, friendList, "id-self", out skippedFriends, out skippedSelf);
Check(missing.Count == 1 && missing[0].SocialId == "id-3" && skippedFriends == 1
    && blockedIncludingFriend.Count == 2, "duplicates and already-blocked friends do not change existing blocks");
Check(BlockListData.MissingFrom(restored, restored, new List<BlockEntry>(), "id-self", out skippedFriends, out skippedSelf).Count == 0, "repeat import adds nothing");
var withSelf = new List<BlockEntry>(withNew)
{
    new BlockEntry { SocialId = "id-self", Username = "Old name" },
    new BlockEntry { SocialId = "id-self", Username = "Duplicate" }
};
missing = BlockListData.MissingFrom(withSelf, existing, friendList, "id-self", out skippedFriends, out skippedSelf);
Check(skippedSelf && skippedFriends == 1 && missing.Count == 1 && missing[0].SocialId == "id-3",
    "self is skipped by ID, even with duplicates or a changed username");
missing = BlockListData.MissingFrom(restored, existing, friendList, "id-1", out skippedFriends, out skippedSelf);
Check(skippedSelf && skippedFriends == 1 && missing.Count == 0 && existing.Count == 1,
    "already-blocked self is skipped without changing existing blocks");
missing = BlockListData.MissingFrom(withSelf, existing, friendList, "id-2", out skippedFriends, out skippedSelf);
Check(skippedSelf && skippedFriends == 0 && missing.Count == 2,
    "self takes precedence over friend status; other IDs are unchanged");
try
{
    BlockListData.MissingFrom(restored, existing, friendList, "", out skippedFriends, out skippedSelf);
    throw new Exception("Missing current account ID was accepted");
}
catch (ArgumentException) { }
Check(BlockListData.Parse("{\"format\":\"bigscreen-moderator-block-list-v1\",\"users\":[]}").Count == 0, "empty list");
static void Reject(string json)
{
    try { BlockListData.Parse(json); }
    catch (FormatException) { return; }
    catch (JsonException) { return; }
    throw new Exception("Invalid import was accepted");
}
Reject("{}");
Reject("{\"format\":\"wrong\",\"users\":[]}");
Reject("{\"format\":\"bigscreen-moderator-block-list-v1\",\"users\":[null]}");
Reject("{\"format\":\"bigscreen-moderator-block-list-v1\",\"users\":[{\"socialId\":\"bad id\"}]}");
Reject("not json");
Reject(BlockListData.SerializeFriends(friendList));

double clock = 100;
var pacer = new ImportRequestPacer(() => clock);
Check(pacer.RemainingSeconds() == 0, "first import request starts immediately");
pacer.RequestCompleted();
clock += 9;
Check(pacer.RemainingSeconds() == 1, "next request waits ten seconds after completion");
clock += 1;
Check(pacer.RemainingSeconds() == 0, "next request may start at ten seconds");
clock += 3;
pacer.RequestCompleted();
clock += 4;
Check(pacer.RemainingSeconds() == 6, "each response starts a new ten-second interval");
clock += 20;
Check(pacer.RemainingSeconds() == 0, "elapsed intervals never produce a negative delay");

var tracker = new SpeechTracker();
tracker.Sample("a", true, 0);
Check(tracker.IsPending("a", 0), "new utterance");
tracker.MarkAnnounced("a");
tracker.Sample("a", true, 0.4);
Check(!tracker.IsPending("a", 0.5), "ongoing utterance");
tracker.Sample("a", false, 0.9);
tracker.Sample("a", true, 1.19);
Check(!tracker.IsPending("a", 1.19), "short pause");
tracker.Sample("a", true, 2.0);
Check(tracker.IsPending("a", 2.0), "new utterance after silence");
tracker.MarkAnnounced("a");
tracker.Sample("b", true, 2.1);
Check(tracker.IsPending("b", 2.1), "independent speaker");
tracker.Remove("b");
Check(!tracker.IsPending("b", 2.1), "leave removes state");
tracker.Clear();
Check(!tracker.IsPending("a", 2.1), "room reset clears state");
Console.WriteLine("Moderator alert logic passed.");
