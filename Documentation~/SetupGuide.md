# Player Kit: Setup Guide

This guide takes you from an empty project to a signed-in player with a cloud save and a leaderboard.

1. [Install the kit](#1-install-the-kit)
2. [Link the project to Unity Cloud](#2-link-the-project-to-unity-cloud)
3. [The setup window](#3-the-setup-window)
4. [Sign-in](#4-sign-in)
5. [Cloud save](#5-cloud-save)
6. [Leaderboards](#6-leaderboards)
7. [Account deletion](#7-account-deletion)
8. [Results and errors](#8-results-and-errors)
9. [Testing](#9-testing)

## 1. Install the kit

**Package Manager → + → Add package from git URL…** and paste:

```
https://github.com/kuntal-gupta/playerkit.git#v1.0.2
```

Or add `"com.puzzlecraftgames.playerkit": "https://github.com/kuntal-gupta/playerkit.git#v1.0.2"` to the `dependencies` in `Packages/manifest.json`. The `#v1.0.2` tag pins a version.

### Scripting define

The kit adds the `PLAYER_KIT` scripting define for Android, iOS and Standalone when it loads, and removes it just before the package is uninstalled (while its code can still run). Put every line of game code that names a Player Kit type, the `using PlayerKit;` too, inside `#if PLAYER_KIT`, with a fallback in `#else` where a value is returned. Removing the package then only turns the feature off. The kit's own code never uses the define.

## 2. Link the project to Unity Cloud

Unity Gaming Services need to know which Unity Cloud project your game belongs to. Without the link every call fails with a missing project ID.

1. Open **Edit → Project Settings → Services**.
2. Sign in with your Unity account and pick your organization.
3. Choose an existing Unity Cloud project, or create a new one for the game.
4. The setup window (next step) shows "Linked to Unity Cloud project …" when it worked.

Use one Unity Cloud project per game. If the game already uses Unity IAP or LevelPlay, it is probably linked already: use the same project.

### Environments

A Unity Cloud project starts with a `production` environment. You can add another one (for example `development`) in the Unity Dashboard to test without touching real players' data, and type its name in **Environment Name** in the setup window. Leave it empty for `production`. Leaderboards and Cloud Save data are separate per environment.

## 3. The setup window

Open **Tools → Player Kit → Setup Window** and click **Create Settings**. This creates `Assets/Resources/PlayerKit/PlayerKitSettings.asset`, which the kit loads at runtime.

The window shows:

- **Unity Cloud link:** whether the project is linked, with a button to Project Settings → Services.
- **Packages:** Authentication, Cloud Save and Leaderboards from the Unity registry, each with an **Install** button, and **Install All Missing**. Authentication brings Services Core with it. Install only what you use: without Cloud Save the save stays on the device, and without Leaderboards those calls return `NotAvailable`.
- **Settings:** sign-in, Cloud Save, leaderboards and debug options, explained below. Problems (a leaderboard without an ID, a key used twice) show as warnings under them.
- **Play Mode status:** sign-in state, player ID and name, whether save changes are waiting, the last sync, and waiting scores, with **Sign In** and **Sync Save** buttons.
- **Show Save File / Delete Local Save:** the save file on this computer. Deleting it does not touch the cloud copy, which comes back at the next sign-in.

Turn on **Verbose Logs** while you set things up: the kit then logs each sign-in, sync and upload with `[PlayerKit]`.

## 4. Sign-in

With **Sign In On Start** on (the default) you need no code. When the game starts, the kit starts Unity Gaming Services and signs the player in anonymously. Unity keeps the session on the device, so the same player comes back every launch. When the device is offline, the kit tries again after 5 seconds, then 10, 20 and so on up to 2 minutes (**Retry Sign In**).

Anonymous sign-in is on by default in a new Unity Cloud project. If it was turned off, turn it back on in the Unity Dashboard under **Authentication → Identity providers**.

```csharp
using PlayerKit;

PlayerAccount.SignedIn += () => Debug.Log("Player " + PlayerAccount.PlayerId);
PlayerAccount.SignInFailed += result => Debug.Log("Sign-in failed: " + result.Error);

if (PlayerAccount.IsSignedIn) { /* … */ }
```

With **Sign In On Start** off, call `await PlayerAccount.SignInAsync()` (or `PlayerAccount.SignIn(result => …)`) when you are ready, for example after a consent screen.

A player who deletes the app or clears its data gets a new anonymous player and loses their cloud save and scores. To keep players across devices, link a Google Play Games or Apple account (see below).

### Player names

Leaderboards show a player name. Unity makes up a random one; to let players choose:

```csharp
var result = await PlayerAccount.SetPlayerNameAsync(inputField.text);
if (result.Success) nameLabel.text = PlayerNames.WithoutSuffix(result.Value);
```

Spaces become `_` and the name is cut to 50 characters. Unity adds a `#1234` suffix so names don't have to be unique; `PlayerAccount.DisplayName` and `LeaderboardEntryData.DisplayName` leave it out.

### Google Play Games or Apple sign-in (later)

The kit signs in anonymously by default. To sign in another way, set `PlayerAccount.CustomSignIn` before the first sign-in and turn **Sign In On Start** off, so you can get the platform's token first:

```csharp
PlayerAccount.CustomSignIn = () =>
    Unity.Services.Authentication.AuthenticationService.Instance.SignInWithGooglePlayGamesAsync(authCode);
await PlayerAccount.SignInAsync();
```

Set up the identity provider in the Unity Dashboard under **Authentication → Identity providers** first. Getting the auth code needs the Google Play Games plugin (or Sign in with Apple on iOS); the kit does not include them.

## 5. Cloud save

### Save and load

```csharp
PlayerSave.SetInt("coins", 250);
PlayerSave.SetString("last_level", "forest_3");
PlayerSave.SetBool("tutorial_done", true);

int coins = PlayerSave.GetInt("coins");          // 0 when missing
int lives = PlayerSave.GetInt("lives", 5);       // or your own default
```

Keys are 1 to 255 letters, digits, `_` or `-`. A key that breaks the rule is refused with an error in the Console.

Every `Set` call saves on the device first, so it works offline and before sign-in. Then:

- the change is uploaded **Upload Delay** seconds (3) after the last change, so a burst of saves becomes one request;
- if changes keep coming, it is uploaded after **Max Upload Wait** seconds (30) anyway;
- uploads never come closer than **Min Seconds Between Uploads** (10), which keeps the game under Cloud Save's rate limits; if the service still says "too many requests", the kit waits as long as it asks;
- with **Upload On Pause** on, pending changes are uploaded right away when the app goes to the background.

### A whole save in one object

```csharp
[System.Serializable]
public class Progress
{
    public int level = 1;
    public int coins;
    public List<string> unlockedThemes = new List<string>();
}

var progress = new SaveSlot<Progress>("progress");
progress.Data.coins += 10;
progress.Save();

progress.Reloaded += data => RefreshScreens();   // another device's save arrived
```

The object is stored as JSON with `JsonUtility`, so the class needs `[Serializable]` and public or `[SerializeField]` fields. `PlayerSave.SetObject` and `GetObject<T>` do the same for any key.

One slot is the simplest choice for most puzzle games. Use separate keys when parts of the save change often and independently (settings and progress, for example): the conflict rule then decides each part on its own.

### Sync and conflicts

With **Sync On Sign In** on, the kit downloads the cloud save right after sign-in and merges it with the device's save, key by key:

- a key changed only on this device is uploaded;
- a key changed only in the cloud (on another device) replaces the device's value;
- a key deleted on another device is deleted here too;
- a key changed in both places since the last sync is a **conflict**, settled by the **Conflict Rule**:

| Rule | Keeps |
|---|---|
| Newest Wins (default) | The value written last. Times come from the devices' clocks; a tie keeps the cloud value. |
| Cloud Wins | The cloud value. |
| Local Wins | This device's value. |
| Custom | What `PlayerSave.ConflictResolver` returns. |

A custom resolver gets the key and both values (null means deleted) and returns the value to keep:

```csharp
PlayerSave.ConflictResolver = (key, local, cloud) =>
{
    if (key != "progress") return cloud;
    var a = JsonUtility.FromJson<Progress>(local);
    var b = JsonUtility.FromJson<Progress>(cloud);
    return a.level >= b.level ? local : cloud;      // keep the further progress
};
```

After a sync, `PlayerSave.DataChanged` lists the keys whose value changed on this device. Reload them there (a `SaveSlot` reloads itself). The sync also runs after `PlayerSave.SyncAsync()`, for a "Sync now" button.

Uploads use Cloud Save write locks: if another device wrote the same key since this device last saw it, the upload is refused and the kit merges again with the conflict rule instead of overwriting.

If the device's save belongs to another account (a different player signed in on this device), the cloud save of the new player replaces it. When that player has no cloud save yet, the device's save is kept and uploaded for them.

In the Cloud Save dashboard each value looks like `pk1:1733580000000:{"level":3}`: the number is when it was written, used for Newest Wins.

## 6. Leaderboards

### Create a leaderboard in the Unity Dashboard

1. Open the [Unity Dashboard](https://cloud.unity.com/), pick your project and environment.
2. Go to **Leaderboards** (under Products; add it to the project if it isn't there) and **Create leaderboard**.
3. Give it an **ID** (for example `HighScore`). Code uses this ID, so keep it short and stable.
4. Pick the **sort order**: higher scores first for points, lower first for times or moves.
5. Pick the **update type**. "Keep best score" fits most games: a worse score never replaces a better one.
6. Save. Optional: a reset schedule for weekly boards, tiers or buckets.

### Add it to the settings

In the setup window, under **Leaderboards**, add an entry:

- **Key:** the name your code uses, for example `high_score`.
- **Leaderboard ID:** the ID from the dashboard, for example `HighScore`.
- **Order:** the same sort order as in the dashboard.
- **Submit Only If Better:** skip sending a score that doesn't beat the player's best (saves requests).
- **Format:** how a `LeaderboardView` shows scores: Integer, Decimal, Time Seconds (`1:05`) or Time Milliseconds (`1:05.250`).

You can also pass a dashboard ID straight to the calls without adding it to the settings; it is then treated as "higher is better" and every score is sent.

### Submit and read scores

```csharp
var submit = await PlayerLeaderboards.SubmitScoreAsync("high_score", score);
if (submit.Success && submit.Value.Submitted)
    Debug.Log("Now #" + submit.Value.Entry.Position);

var top   = await PlayerLeaderboards.GetTopScoresAsync("high_score", 10);
var me    = await PlayerLeaderboards.GetPlayerScoreAsync("high_score");   // NotFound: no score yet
var near  = await PlayerLeaderboards.GetScoresAroundPlayerAsync("high_score", 5);
var list  = await PlayerLeaderboards.GetTopWithPlayerAsync("high_score", 10);  // top 10, plus you if lower
var page  = await PlayerLeaderboards.GetScoresAsync("high_score", offset: 20, limit: 10);
```

- `Position` is the place to show (1 = first). `Rank` is Unity's value (0 = first).
- A submit while offline or before sign-in succeeds with `Queued` set: the kit keeps the best of those scores per leaderboard and sends it after sign-in.
- With **Submit Only If Better**, a score that doesn't beat the best this device knows of succeeds with `SkippedNotBetter` and sends nothing.
- The callback versions (`PlayerLeaderboards.GetTopScores(key, 10, result => …)`) call back on the main thread.

### A leaderboard list in the UI

`LeaderboardView` fills a list from a row template you build in the editor:

1. Build a panel with a **Vertical Layout Group** for the rows (a Scroll View's Content works well).
2. Build one row: a position label, a name label and a score label (Text or TextMeshPro), and optionally a highlight for the player's own row and a "…" gap marker. Add **Leaderboard Row View** to it and assign the labels.
3. Put the row under the list parent and turn it off, or make it a prefab.
4. Add **Leaderboard View** to the panel. Set **Leaderboard Key**, **Mode** (Top, Around Player, Top And Player) and **Count**, and assign the **Row Template** and **Row Parent**. A status label and a refresh button are optional.

The view refreshes when it is enabled, when the refresh button is clicked, and after sign-in if it was waiting for it. Rows are copies of the template, reused on each refresh. Empty required fields are logged as errors naming the field.

## 7. Account deletion

Store rules ask games with accounts to let players delete them.

```csharp
var result = await PlayerAccount.DeleteAccountAsync();
```

This deletes all of the player's Cloud Save data, the save on the device, the scores waiting on the device, and the Unity player account. The player is then signed out; the next sign-in creates a new player. Check Unity's documentation for what account deletion removes from other services, such as leaderboard entries.

To delete only the save (a "reset progress" button): `await PlayerSave.DeleteAllAsync(includeCloud: true)`.

## 8. Results and errors

Every call returns a `PlayerResult` (or `PlayerResult<T>` with a `Value`) and never throws into game code:

| `Error` | Meaning | What to do |
|---|---|---|
| `NotAvailable` | The services package is not installed. | Install it from the setup window. |
| `NotConfigured` | Turned off in the settings, an unknown leaderboard, or the project isn't linked. | Check the setup window. |
| `NotSignedIn` | Sign-in hasn't finished or failed. | Wait for `PlayerAccount.SignedIn`. |
| `Offline` | No connection or a timeout. | Try later; saves and scores are kept. |
| `RateLimited` | Too many requests. | Wait `RetryAfter` seconds. |
| `NotFound` | Nothing there, e.g. no score yet. | Show an empty state. |
| `InvalidInput` | A key, name or score was refused. | Fix the value. |
| `Unauthorized` | The session or project isn't allowed. | Check sign-in and environment. |
| `Conflict` | Data changed elsewhere first. | The kit handles it for saves. |
| `ServiceError`, `Unknown` | The service failed. | `Message` says more. |

`result.IsTemporary` is true for errors where trying again later may work.

## 9. Testing

- **In the Editor:** press Play in any scene. The kit needs no GameObject; it runs from Unity's player loop. Turn on **Verbose Logs** and watch the Console and the setup window's Play Mode section.
- **Two devices:** run the game in the Editor and on a phone with the same account (or use the Unity Dashboard's player view) to see a save move between them.
- **Offline:** turn off the network, save and submit scores, turn it back on: uploads and scores go through after the next sign-in or upload.
- **Fresh start:** **Delete Local Save** in the setup window clears the device's save. To get a new anonymous player, call `PlayerAccount.SignOut(forgetPlayer: true)`.
- **Dashboard:** the Unity Dashboard shows each player's Cloud Save data and each leaderboard's scores, and can reset a leaderboard.
- **Tests:** the kit's EditMode tests run in **Window → General → Test Runner** when the package is in the project's `testables` list.
