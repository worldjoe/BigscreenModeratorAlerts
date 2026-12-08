# Bigscreen Moderator Alerts

MelonLoader mod for Bigscreen PC VR. Alerts use the game's synchronized
microphone level and friend status. Block-list transfers use Bigscreen's
account service; this mod does not send audio or room information. Bigscreen
Behind is required for its Mod Selection menu.
This is an unofficial community mod, not affiliated with Bigscreen, Inc.

## Use

- In the desktop **Bigscreen Behind > Mod Selection** dropdown, enable
  **Moderator Alerts**. This master switch defaults ON, persists across
  restarts, and enables the room controls.
  Use the mouse wheel or drag the dropdown to reach entries below the screen.
- In the VR tablet, open **Host My Room**. Next to **Avatar Movement**, use
  **Moderator Alerts for all non-friends** to choose **First 10 minutes**,
  **Always**, or **Off**. The last choice is saved across room changes and
  restarts and applies in rooms you join, including public rooms. The default
  is **First 10 minutes**. Alerts only operate while the master switch is enabled.
  In timed mode, people already present are eligible for your first 10 minutes
  in the room; people who arrive later are eligible for their first 10 minutes.
- The same page has **Blocked users > Export** and **Import** buttons.
- With Moderator Alerts enabled, opening **Blocked Users** fetches every page
  and sorts by block date, newest first. Until loading finishes, the game's
  original list is shown. Entries without a date appear last. If loading fails,
  the original list stays in place; check the notification and MelonLoader log.

## Block-list backup

Export writes two new timestamped JSON files to:

`C:\Program Files (x86)\Steam\steamapps\common\Bigscreen\UserData\ModeratorAlerts\BlockLists`

For another Steam library, use the same path under that Bigscreen installation.
`blocked-users-<timestamp>-<suffix>.json` and `friends-<timestamp>-<suffix>.json`
share the same suffix. Exports never overwrite earlier backups. Both files
contain social IDs and usernames; treat them as private. Export creates the
folder if needed. If export fails, discard any incomplete pair.
If Bigscreen cancels a list request, check the MelonLoader log for the
request duration and cancellation status, then retry after the account
connection is ready.
If the initial block-list export request returns an incomplete response, export
tries Bigscreen's alternate block-list API. The log identifies the API used.
Incomplete responses still fail; they are not exported as empty lists. Imports
do not use this fallback.

Both files contain a `format` string and a `users` array of objects with
`socialId` and `username` fields. The block-list format is
`bigscreen-moderator-block-list-v1`; the friends-list format is
`bigscreen-moderator-friends-list-v1`. Compare users by `socialId`, not
username. The import accepts only the block-list format.

> **WARNING: IMPORT IS UNTESTED.** Importing may cause account problems,
> including suspension or a ban. Use it at your own risk. This software is
> provided without warranty of any kind.

To import, copy or rename a compatible exported file to `import.json` in that
folder, then select **Import**. Import adds missing blocks to your Bigscreen
account; it never unblocks existing users. It skips your own account by social
ID, even if it appears in the import file. If your account ID is unavailable,
the import stops. Each import fetches the current
friends list from Bigscreen and skips matching social IDs; it also checks each
remaining user's current profile before blocking. If the friends list cannot
be fetched, no users are blocked. The separate friends export is for offline
tools, not the import's safety check. Avoid changing friendships during import:
Bigscreen does not provide an atomic friend-check-and-block operation.

During import, the mod waits at least 10 seconds after each account-service
response before starting the next request, including list pages, profile checks,
and block requests. Large imports can take a long time. Users are imported
regardless of online status; the mod does not check presence. Keep Bigscreen
running until the completion notification appears.

A failed import may have already added some users: retrying skips users already
blocked. Restart Bigscreen after importing to refresh local block state. Check
the in-game notification and MelonLoader log for the result.

Notifications display locally, one at a time. Click a speaking notification
before it disappears to open that user's profile directly, with the same
moderation controls as their room-list profile. If the user leaves
or you switch rooms, the notification cannot open their profile.
A pause of 0.8 seconds separates
speaking turns. Bigscreen's synchronized microphone level is an activity
indicator, not speech recognition: background noise may trigger alerts, and
muted or unavailable voice data may not. Friend status and room time depend on
data supplied by the game. This tool is available to the local player; it
does not check or grant moderator privileges.

The VR controls, live voice detection and room transitions require testing in
the target game version. UI layout and game internals may change between
Bigscreen updates.

## Build

Requires .NET 6 SDK (or a newer SDK with .NET 6 targeting packs), an installed
Bigscreen PC build, MelonLoader, and generated IL2CPP assemblies.

```powershell
dotnet build .\BigscreenModeratorAlerts.csproj -c Release
```

For a different installation, add `-p:GameDir="C:\path\to\Bigscreen"`.
Output: `bin\Release\net6.0\BigscreenModeratorAlerts.dll`.

Run focused logic tests with:

```powershell
dotnet run --project ".\BigscreenModeratorAlerts.Tests\BigscreenModeratorAlerts.Tests.csproj" -c Release
```

Run this command from the `BigscreenModeratorAlerts` project directory.

## Install or remove

Exit Bigscreen, then copy `BigscreenModeratorAlerts.dll` to Bigscreen's
`Mods` folder. Restart Bigscreen. Remove that DLL while the game is closed to
uninstall. Do not copy the game's dependency DLLs into `Mods`.
