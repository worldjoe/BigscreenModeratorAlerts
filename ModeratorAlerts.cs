using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppAssets.Scripts.UI;
using Il2CppBigscreen;
using Il2CppBigscreen.Browser;
using Il2CppBigscreen.Cloud;
using Il2CppBigscreen.UI;
using Il2CppBigscreen.Users;
using MelonLoader;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(BigscreenModeratorAlerts.ModeratorAlerts), "Bigscreen Moderator Alerts", "0.6.0", "Copilot")]
[assembly: MelonGame("Bigscreen Inc.", "Bigscreen")]

namespace BigscreenModeratorAlerts
{
    public sealed class ModeratorAlerts : MelonMod
    {
        private const string TimedKey = "BigscreenModeratorAlerts.Timed";
        private const string ModeKey = "BigscreenModeratorAlerts.Mode";
        private static ModeratorAlerts? instance;
        private readonly SpeechTracker speech = new SpeechTracker();
        private readonly Queue<Alert> pending = new Queue<Alert>();
        private readonly HashSet<string> present = new HashSet<string>();
        private readonly List<string> stale = new List<string>();
        private readonly HashSet<string> known = new HashSet<string>();
        private App? subscribedApp;
        private Il2CppSystem.Action? switchListener;
        private string? roomId;
        private double roomEnteredAt;
        private bool enabled;
        private AlertMode mode = AlertMode.FirstTenMinutes;
        private double nextNotification;
        private FloatingNotification? alertNotification;
        private string? alertSessionId;
        private string? alertRoomId;
        private Toggle? menuToggle;
        private UnityAction<bool>? menuListener;
        private float nextMenuSearch;
        private MenuScrolling? menuScrolling;
        private BlockListTransfer? blockListTransfer;
        private BlockedUsersSorting? blockedUsersSorting;
        private EditRoomPageNext? roomPage;
        private Il2CppSystem.Action<string>? roomCallback;
        private string roomScript = "";
        private int roomGeneration;
        private bool roomRequestPending;
        private double nextRoomRequest;
        private double roomRequestStarted;
        private int missingRoomControls;

        private sealed class Alert
        {
            public string Id = "";
            public bool WithinWindow;
        }

        private static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        public override void OnInitializeMelon()
        {
            instance = this;
            menuScrolling = new MenuScrolling(LoggerInstance);
            blockListTransfer = new BlockListTransfer(LoggerInstance);
            blockedUsersSorting = new BlockedUsersSorting(LoggerInstance);
            enabled = PlayerPrefs.GetInt(TimedKey, 1) == 1;
            string savedMode = PlayerPrefs.GetString(ModeKey, "first");
            if (!SpeechTracker.TryParseMode(savedMode, out mode))
                LoggerInstance.Warning("Invalid saved alert mode; using First 10 minutes.");
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
                "BigscreenModeratorAlerts.RoomControls.js") ??
                throw new InvalidOperationException("Moderator Alerts room controls resource is missing.");
            using var reader = new StreamReader(stream);
            roomScript = reader.ReadToEnd();
            LoggerInstance.Msg("Moderator Alerts loaded. Enable it in Mod Selection.");
        }

        public override void OnUpdate()
        {
            if (Time.unscaledTime >= nextMenuSearch)
            {
                nextMenuSearch = Time.unscaledTime + 2f;
                EnsureMenu();
            }
            App app = BIG_STATIC_SINGLETONS.currentApp;
            if ((app == null ? IntPtr.Zero : app.Pointer) !=
                (subscribedApp == null ? IntPtr.Zero : subscribedApp.Pointer))
            {
                Unsubscribe();
                ResetRoom();
                subscribedApp = app;
                if (app != null)
                {
                    switchListener = (Il2CppSystem.Action)new Action(ResetRoom);
                    app.RoomSwitchStarted += switchListener;
                }
            }
            string? currentId = app?.CurrentRoom?.RoomId;
            if (string.IsNullOrEmpty(currentId))
            {
                if (roomId != null)
                    ResetRoom();
                UpdateRoomControls();
                return;
            }
            if (roomId != currentId)
            {
                ResetRoom();
                roomId = currentId;
                roomEnteredAt = Now;
            }
            UpdateRoomControls();

            var manager = BIG_STATIC_SINGLETONS.remoteUsersManager;
            if (manager == null || manager.RemoteUserControllers == null)
                return;
            double now = Now;
            present.Clear();
            foreach (RemoteUserController user in manager.RemoteUserControllers.Values)
            {
                if (user == null || string.IsNullOrEmpty(user.remoteUserSessionId))
                    continue;
                string id = user.remoteUserSessionId;
                present.Add(id);
                known.Add(id);
                if (!speech.IsPending(id, now) || !TryEligibility(user, now, out bool withinWindow))
                    continue;
                pending.Enqueue(new Alert { Id = id, WithinWindow = withinWindow });
                speech.MarkAnnounced(id);
            }
            stale.Clear();
            foreach (string id in known)
                if (!present.Contains(id))
                    stale.Add(id);
            foreach (string id in stale)
            {
                known.Remove(id);
                speech.Remove(id);
            }

            if (pending.Count == 0 || now < nextNotification)
                return;
            if (BIG_STATIC_SINGLETONS.bigTabletUI == null)
                return;
            Alert next = pending.Dequeue();
            foreach (RemoteUserController user in manager.RemoteUserControllers.Values)
            {
                if (user != null && user.remoteUserSessionId == next.Id &&
                    SpeechTracker.Eligible(enabled, mode, next.WithinWindow, false) && IsNonFriend(user))
                {
                    string name = user.RemoteUser.SocialProfile.Username;
                    name = name.Replace("<", "").Replace(">", "");
                    BIG_STATIC_SINGLETONS.bigTabletUI.ShowFloatingNotification(
                        name + " is speaking", BigUIState.NameListPage, 3f, "f130", "");
                    GameObject notificationObject = BIG_STATIC_SINGLETONS.bigTabletUI.lastNotif;
                    FloatingNotification? notification = notificationObject != null
                        ? notificationObject.GetComponentInChildren<FloatingNotification>(true) : null;
                    if (notification != null)
                    {
                        alertNotification = notification;
                        alertSessionId = user.remoteUserSessionId;
                        alertRoomId = roomId;
                    }
                    else
                        LoggerInstance.Warning("Cannot attach profile action: moderator notification not found.");
                    nextNotification = now + 3.1;
                    break;
                }
            }
        }

        private static bool IsNonFriend(RemoteUserController user)
        {
            return user.RemoteUser != null && user.RemoteUser.SocialProfile != null &&
                !string.IsNullOrWhiteSpace(user.RemoteUser.SocialProfile.Username) &&
                user.RemoteUser.SocialProfile.SocialGraphType != SocialGraphType.Friends;
        }

        private bool TryEligibility(RemoteUserController user, double now, out bool withinWindow)
        {
            withinWindow = false;
            if (!enabled || mode == AlertMode.Off || !IsNonFriend(user) || user.remoteUserSync == null)
                return false;
            float userAge = user.remoteUserSync.RemoteUserState != null
                ? user.remoteUserSync.GetSecondsInRoom() : float.NaN;
            withinWindow = SpeechTracker.WithinObservedWindow(now - roomEnteredAt, userAge);
            return SpeechTracker.Eligible(enabled, mode, withinWindow, false);
        }

        private void Observe(RemoteUserSync sync, float level)
        {
            if (!enabled || mode == AlertMode.Off || roomId == null || sync == null || sync.remoteUserController == null)
                return;
            string id = sync.remoteUserController.remoteUserSessionId;
            if (string.IsNullOrEmpty(id))
                return;
            known.Add(id);
            float threshold = Il2CppBigscreen.Networking.Constants.MIC_SYNC_LOUDNESS_THRESH;
            speech.Sample(id, level > threshold && level > 0f, Now);
        }

        private void ResetRoom()
        {
            roomId = null;
            ClearAlertTarget();
            speech.Clear();
            pending.Clear();
            known.Clear();
            nextNotification = 0;
            InvalidateRoomRequest();
        }

        private void Unsubscribe()
        {
            if (subscribedApp != null && switchListener != null)
                subscribedApp.RoomSwitchStarted -= switchListener;
            subscribedApp = null;
            switchListener = null;
        }

        public override void OnDeinitializeMelon()
        {
            ClearAlertTarget();
            instance = null;
            Unsubscribe();
            if (menuToggle != null)
            {
                if (menuListener != null)
                    menuToggle.onValueChanged.RemoveListener(menuListener);
                UnityEngine.Object.Destroy(menuToggle.gameObject);
            }
            menuScrolling?.Dispose();
            blockListTransfer?.Stop();
            blockedUsersSorting?.Stop();
            if (roomPage != null && roomPage.gameObject.activeInHierarchy)
            {
                var webView = BackgroundBrowser.GetWebView(roomPage.webViewId);
                if (webView != null)
                    webView.ExecuteJavaScript("document.getElementById('bigscreen-moderator-alerts')?.remove()");
            }
            InvalidateRoomRequest();
        }

        private void EnsureMenu()
        {
            GameObject canvas = GameObject.Find("ModCanvas");
            if (canvas == null)
                return;
            Transform? content = canvas.transform.Find("DropdownPanel/Content");
            if (content == null)
                return;
            if (menuToggle != null)
            {
                Canvas canvasComponent = canvas.GetComponent<Canvas>();
                if (canvasComponent != null)
                    menuScrolling?.Refresh(content, canvasComponent);
                return;
            }
            Toggle? template = null;
            for (int i = 0; i < content.childCount; i++)
            {
                Transform child = content.GetChild(i);
                if (child.name == "Screen Grab" || child.name == "Passthrough" ||
                    child.name == "Cam 2 follow" || child.name == "Moderator Alerts")
                    continue;
                Toggle candidate = child.GetComponent<Toggle>();
                if (candidate != null && child.Find("Label") != null)
                {
                    template = candidate;
                    break;
                }
            }
            if (template == null)
            {
                LoggerInstance.Error("Cannot add Moderator Alerts: Mod Selection toggle template not found.");
                nextMenuSearch = Time.unscaledTime + 30f;
                return;
            }
            GameObject item = UnityEngine.Object.Instantiate(template.gameObject, content);
            item.name = "Moderator Alerts";
            Toggle toggle = item.GetComponent<Toggle>();
            Transform labelTransform = item.transform.Find("Label");
            Text? label = labelTransform != null ? labelTransform.GetComponent<Text>() : null;
            if (toggle == null || label == null)
            {
                LoggerInstance.Error("Cannot add Moderator Alerts: cloned Mod Selection toggle is incomplete.");
                UnityEngine.Object.Destroy(item);
                nextMenuSearch = Time.unscaledTime + 30f;
                return;
            }
            label.text = "Moderator Alerts";
            toggle.onValueChanged.RemoveAllListeners();
            toggle.SetIsOnWithoutNotify(enabled);
            LayoutElement layout = item.GetComponent<LayoutElement>();
            if (layout == null)
                layout = item.AddComponent<LayoutElement>();
            layout.minHeight = 30f;
            layout.preferredHeight = 30f;
            menuListener = (UnityAction<bool>)SetEnabled;
            toggle.onValueChanged.AddListener(menuListener);
            menuToggle = toggle;
            LoggerInstance.Msg("Added Moderator Alerts toggle to Mod Selection.");
            Canvas menuCanvas = canvas.GetComponent<Canvas>();
            if (menuCanvas != null)
                menuScrolling?.Refresh(content, menuCanvas);
        }

        private void SetEnabled(bool value)
        {
            enabled = value;
            PlayerPrefs.SetInt(TimedKey, value ? 1 : 0);
            PlayerPrefs.Save();
            if (!value)
            {
                pending.Clear();
                speech.Clear();
                ClearAlertTarget();
                blockedUsersSorting?.Stop();
            }
            InvalidateRoomRequest();
            LoggerInstance.Msg($"Moderator Alerts {(value ? "enabled" : "disabled")}.");
        }

        private void InvalidateRoomRequest()
        {
            roomGeneration++;
            roomRequestPending = false;
            nextRoomRequest = 0;
        }

        private void UpdateRoomControls()
        {
            if (roomPage == null || !roomPage.gameObject.activeInHierarchy)
                return;
            double now = Now;
            if (roomRequestPending)
            {
                if (now - roomRequestStarted < 5)
                    return;
                LoggerInstance.Warning("Moderator Alerts room control did not respond; retrying.");
                InvalidateRoomRequest();
            }
            if (now < nextRoomRequest)
                return;
            var webView = BackgroundBrowser.GetWebView(roomPage.webViewId);
            if (webView == null || string.IsNullOrEmpty(webView.Url) ||
                webView.Url.IndexOf("room.html", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            int generation = roomGeneration;
            string currentMode = mode == AlertMode.Always ? "always" :
                mode == AlertMode.Off ? "off" : "first";
            string script = roomScript.Replace("__MOD_ENABLED__", enabled && roomId != null ? "true" : "false")
                .Replace("__MOD_STATE__", "'" + currentMode + "'")
                .Replace("__MOD_GENERATION__", roomGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("__MOD_BUSY__", blockListTransfer != null && blockListTransfer.Busy ? "true" : "false")
                .Replace("__MOD_TRANSFER_STATUS__", blockListTransfer?.Status ?? "idle");
            roomRequestPending = true;
            roomRequestStarted = now;
            nextRoomRequest = now + 0.5;
            roomCallback = (Il2CppSystem.Action<string>)new Action<string>(result =>
            {
                if (generation != roomGeneration)
                    return;
                roomRequestPending = false;
                string response = (result ?? "").Trim().Trim('"');
                if (response == "missing")
                {
                    if (++missingRoomControls == 20)
                        LoggerInstance.Error("Cannot find Avatar Movement on the Host My Room page.");
                    return;
                }
                missingRoomControls = 0;
                if (response == "import" || response == "export")
                {
                    if (enabled && roomId != null)
                        blockListTransfer?.Start(response == "import");
                    return;
                }
                if (SpeechTracker.TryParseMode(response, out AlertMode selectedMode))
                {
                    if (!enabled || roomId == null)
                        return;
                    mode = selectedMode;
                    PlayerPrefs.SetString(ModeKey, response);
                    PlayerPrefs.Save();
                    if (mode == AlertMode.Off)
                    {
                        pending.Clear();
                        speech.Clear();
                        ClearAlertTarget();
                    }
                    LoggerInstance.Msg($"Non-friend alerts mode: {mode} (saved for all rooms).");
                }
                else if (response != "idle")
                    LoggerInstance.Error("Moderator Alerts room control returned an unexpected response.");
            });
            webView.ExecuteJavaScript(script, roomCallback);
        }

        private void SetRoomPage(EditRoomPageNext? page)
        {
            if (roomPage != null && page == null)
            {
                missingRoomControls = 0;
            }
            roomPage = page;
            InvalidateRoomRequest();
        }

        private void ClearAlertTarget()
        {
            if (alertNotification != null)
                alertNotification.StateOnClicked = BigUIState.None;
            alertNotification = null;
            alertSessionId = null;
            alertRoomId = null;
        }

        private void PrepareAlertClick(FloatingNotification notification)
        {
            if (alertNotification == null || notification.Pointer != alertNotification.Pointer)
                return;
            string? sessionId = alertSessionId;
            string? targetRoom = alertRoomId;
            ClearAlertTarget();
            var room = BIG_STATIC_SINGLETONS.currentApp?.CurrentRoom;
            if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(targetRoom) ||
                roomId != targetRoom || room?.RoomId != targetRoom)
            {
                LoggerInstance.Warning("Cannot open speaker profile: room changed.");
                return;
            }
            var users = room.RemoteUsersDictionary;
            if (users == null || !users.TryGetValue(sessionId, out RemoteUser user) ||
                user == null || user.SocialProfile == null || string.IsNullOrWhiteSpace(user.LegacyUserId))
            {
                LoggerInstance.Warning("Cannot open speaker profile: user is no longer available.");
                return;
            }
            BigUI ui = BIG_STATIC_SINGLETONS.bigTabletUI;
            UserProfile? profile = ui != null ? ui.GetPage(BigUIState.UserProfile)?.GetComponent<UserProfile>() : null;
            if (profile == null)
            {
                LoggerInstance.Warning("Cannot open speaker profile: profile page is unavailable.");
                return;
            }
            profile.RemoteUserId = user.LegacyUserId;
            profile.RemoteUser = user;
            profile.SocialProfile = user.SocialProfile;
            profile.UpdateUI();
            WireProfileModerationButtons(profile, user);
            notification.StateOnClicked = BigUIState.UserProfile;
        }

        private void WireProfileModerationButtons(UserProfile profile, RemoteUser user)
        {
            BigUIButton? kickButton = profile.kickUserButton;
            if (kickButton != null)
            {
                kickButton.OnPoked.RemoveAllListeners();
                UnityAction<Il2CppSystem.Object> listener =
                    (UnityAction<Il2CppSystem.Object>)new Action<Il2CppSystem.Object>(_ => StartKick(user));
                kickButton.OnPoked.AddListener(listener);
            }
            BigUIButton? blockButton = profile.blockUserButton;
            if (blockButton != null)
            {
                blockButton.OnPoked.RemoveAllListeners();
                UnityAction<Il2CppSystem.Object> listener =
                    (UnityAction<Il2CppSystem.Object>)new Action<Il2CppSystem.Object>(_ =>
                        StartBlock(user.SocialProfile));
                blockButton.OnPoked.AddListener(listener);
            }
        }

        private void StartKick(RemoteUser user)
        {
            MelonCoroutines.Start(RunKick(user));
        }

        private IEnumerator RunKick(RemoteUser user)
        {
            var cancellation = new Il2CppSystem.Threading.CancellationTokenSource();
            var request = Api.KickUserFromRoom(user, cancellation.Token);
            if (request == null)
            {
                LoggerInstance.Error("Kick request did not start.");
                yield break;
            }
            while (!request.IsCompleted)
                yield return null;
            if (request.IsCanceled)
                LoggerInstance.Warning("Kick request was cancelled.");
            else if (request.IsFaulted)
                LoggerInstance.Error("Kick request failed: " + request.Exception);
            else if (request.Result)
                LoggerInstance.Msg("Kicked " + user.SocialProfile.Username + " from the room.");
            else
                LoggerInstance.Warning("Bigscreen rejected the kick.");
        }

        private void StartBlock(RemoteSocialProfile socialProfile)
        {
            MelonCoroutines.Start(RunBlock(socialProfile));
        }

        private IEnumerator RunBlock(RemoteSocialProfile remoteProfile)
        {
            var cancellation = new Il2CppSystem.Threading.CancellationTokenSource();
            var lookup = Api.GetSocialProfile(remoteProfile.SocialId, cancellation.Token);
            if (lookup == null)
            {
                LoggerInstance.Error("Block request did not start: profile lookup unavailable.");
                yield break;
            }
            while (!lookup.IsCompleted)
                yield return null;
            if (lookup.IsCanceled)
            {
                LoggerInstance.Warning("Block profile lookup was cancelled.");
                yield break;
            }
            if (lookup.IsFaulted)
            {
                LoggerInstance.Error("Block profile lookup failed: " + lookup.Exception);
                yield break;
            }
            SocialProfile? profile = lookup.Result;
            if (profile == null)
            {
                LoggerInstance.Error("Block request did not receive a profile.");
                yield break;
            }
            var request = Api.BlockUser(profile, cancellation.Token);
            if (request == null)
            {
                LoggerInstance.Error("Block request did not start.");
                yield break;
            }
            while (!request.IsCompleted)
                yield return null;
            if (request.IsCanceled)
                LoggerInstance.Warning("Block request was cancelled.");
            else if (request.IsFaulted)
                LoggerInstance.Error("Block request failed: " + request.Exception);
            else if (request.Result)
                LoggerInstance.Msg("Blocked " + remoteProfile.Username + ".");
            else
                LoggerInstance.Warning("Bigscreen rejected the block.");
        }

        [HarmonyPatch(typeof(SocialBlockedTablePage), "Reload")]
        private static class BlockedPageReloadPatch
        {
            private static void Postfix(SocialBlockedTablePage __instance, Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (instance?.enabled == true)
                    instance.blockedUsersSorting?.Start(__instance, __result);
            }
        }

        [HarmonyPatch(typeof(SocialGraphTableDataSource), nameof(SocialGraphTableDataSource.LoadItemsWithCursor))]
        private static class BlockedPagePrefetchPatch
        {
            private static bool Prefix(SocialGraphTableDataSource __instance, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (instance?.blockedUsersSorting?.SuppressPrefetch(__instance) != true)
                    return true;
                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                return false;
            }
        }

        [HarmonyPatch(typeof(BigUI), nameof(BigUI.ShowFloatingNotification))]
        private static class NotificationShownPatch
        {
            private static void Prefix() => instance?.ClearAlertTarget();
        }

        [HarmonyPatch(typeof(FloatingNotification), nameof(FloatingNotification.OnClicked))]
        private static class NotificationClickPatch
        {
            private static void Prefix(FloatingNotification __instance) => instance?.PrepareAlertClick(__instance);
        }

        [HarmonyPatch(typeof(FloatingNotification), nameof(FloatingNotification.Hide))]
        private static class NotificationHidePatch
        {
            private static void Prefix(FloatingNotification __instance)
            {
                if (instance?.alertNotification != null && instance.alertNotification.Pointer == __instance.Pointer)
                    instance.ClearAlertTarget();
            }
        }

        [HarmonyPatch(typeof(RemoteUserSync), nameof(RemoteUserSync.SyncTickState))]
        private static class TickPatch
        {
            private static void Postfix(RemoteUserSync __instance, TickState __0) => instance?.Observe(__instance, __0.micLoudness);
        }

        [HarmonyPatch(typeof(RemoteUserSync), nameof(RemoteUserSync.SyncTickNoPose))]
        private static class TickNoPosePatch
        {
            private static void Postfix(RemoteUserSync __instance, TickState __0) => instance?.Observe(__instance, __0.micLoudness);
        }

        [HarmonyPatch(typeof(EditRoomPageNext), nameof(EditRoomPageNext.Show))]
        private static class RoomShowPatch
        {
            private static void Postfix(EditRoomPageNext __instance) => instance?.SetRoomPage(__instance);
        }

        [HarmonyPatch(typeof(EditRoomPageNext), nameof(EditRoomPageNext.Hide))]
        private static class RoomHidePatch
        {
            private static void Postfix() => instance?.SetRoomPage(null);
        }
    }
}
