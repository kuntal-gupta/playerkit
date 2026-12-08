# Changelog

All notable changes to this package are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [1.0.3] - 2026-12-08

### Fixed
- Loading a board for a player who has no score on it yet no longer logs a console warning. It still answers `NotFound`, as before.

## [1.0.2] - 2026-12-08

### Fixed
- The `PLAYER_KIT` scripting define keeps its place in the list when it is already there. 1.0.1 moved it to the end on every load, so beside another kit that did the same (Notifications Kit 1.1.0) Unity recompiled without end.

## [1.0.1] - 2026-12-08

### Added
- The `PLAYER_KIT` scripting define is added for Android, iOS and Standalone when the kit is installed, and removed just before it is uninstalled, so game code can wrap kit calls in `#if PLAYER_KIT`. The kit's own code doesn't use it.

## [1.0.0] - 2026-12-07

### Added
- **Sign-in** (`PlayerAccount`): starts Unity Gaming Services and signs the player in anonymously when the game starts (**Sign In On Start**), reusing the session Unity keeps on the device. Retries with growing waits when the device is offline (**Retry Sign In**). `IsSignedIn`, `PlayerId`, `PlayerName`, `DisplayName`, `State`, `LastError`, and the `SignedIn`, `SignedOut`, `SignInFailed` and `PlayerNameChanged` events on the main thread. Optional **Environment Name**.
- `PlayerAccount.SetPlayerNameAsync` cleans the name (no spaces, up to 50 characters) and returns it with Unity's "#1234" suffix; `FetchPlayerNameAsync` reads it.
- `PlayerAccount.CustomSignIn` to sign in another way (for example Google Play Games or Apple) instead of anonymously.
- `PlayerAccount.DeleteAccountAsync` for account deletion requests: deletes the player's Cloud Save data, the save on the device, and the Unity player account.
- **Cloud save** (`PlayerSave`): `SetString/Int/Long/Float/Bool/Object` and their `Get` versions, `HasKey`, `DeleteKey`, `Keys`. Every change is written to a file in `Application.persistentDataPath/PlayerKit` at once, so the game works offline and before sign-in.
- Changes are uploaded **Upload Delay** seconds after the last one (3 s), at the latest after **Max Upload Wait** (30 s), never more often than **Min Seconds Between Uploads** (10 s), and right away when the app goes to the background. Cloud Save rate limits pause uploads for the time the service asks for.
- After sign-in the cloud copy is downloaded and merged key by key. A key changed only on one side takes that side; a key changed on both follows the **Conflict Rule**: Newest Wins (default), Cloud Wins, Local Wins, or Custom through `PlayerSave.ConflictResolver`. Uploads use Cloud Save write locks, so a device never overwrites a newer cloud value it hasn't seen; it merges again instead. Save data from another account on the device is replaced by that account's cloud save.
- `PlayerSave.DataChanged` lists the keys a sync changed; `Synced`, `SyncAsync`, `UploadNowAsync`, `SaveLocalNow`, `HasUnsyncedChanges`, `LastSyncTime`.
- `PlayerSave.DeleteAllAsync` deletes the save on the device and, optionally, all of the player's Cloud Save data.
- `SaveSlot<T>` keeps a whole save in one object under one key and reloads it when the cloud copy changes.
- **Leaderboards** (`PlayerLeaderboards`): `SubmitScoreAsync`, `GetTopScoresAsync`, `GetScoresAsync` (pages), `GetPlayerScoreAsync`, `GetScoresAroundPlayerAsync` and `GetTopWithPlayerAsync` ("top 10 + you"), each with a callback version. Leaderboards are named by a key in the settings, with their dashboard ID, sort order, score format and **Submit Only If Better**.
- Scores made offline or before sign-in are kept on the device (the best per leaderboard) and sent after sign-in.
- `LeaderboardView` and `LeaderboardRowView`: a uGUI list with Top, Around Player and Top And Player modes, loading, empty, offline and signed-out messages, and a refresh button. Labels can be legacy Text or TextMeshPro.
- Every call returns a `PlayerResult` with `Success`, `Error` (NotAvailable, NotConfigured, NotSignedIn, Offline, RateLimited, NotFound, InvalidInput, Unauthorized, Conflict, ServiceError, Unknown), `Message` and `RetryAfter`, and never throws into game code. Without a services package the kit compiles and each call returns NotAvailable.
- **Setup window** (Tools > Player Kit > Setup Window): creates the settings asset, installs Authentication, Cloud Save and Leaderboards in one click, shows whether the project is linked to a Unity Cloud project, checks the settings, shows sign-in and sync status in Play Mode, and shows or deletes the local save file.
- Plain C# logic for conflict resolution, save merging, upload timing, the "only if better" rule, pending scores, rank windows, player names and score formatting, with EditMode tests.
- Basic Integration sample.
