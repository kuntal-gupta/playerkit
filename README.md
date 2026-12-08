# Player Kit

Player sign-in, cloud save and leaderboards for Unity mobile games, on Unity Gaming Services.

- **Sign-in:** starts Unity Gaming Services and signs the player in anonymously when the game starts. The same player comes back every launch. Optional player names for leaderboards, and a hook for Google Play Games or Apple sign-in later.
- **Cloud save:** save strings, numbers and whole objects with one call. They are saved on the device at once, so the game works offline, and uploaded to Cloud Save a few seconds later in one request. After sign-in the cloud copy is merged key by key with a clear conflict rule.
- **Leaderboards:** submit scores (only better ones, if you like), get the top scores, the player's rank and the scores around them. Scores made offline are sent after sign-in. A simple uGUI leaderboard list is included.
- **Safe calls:** every call works offline, before sign-in and without the services packages. It returns a result that says what went wrong; it never throws into your game.
- **One-click setup:** a setup window installs the packages, shows whether the project is linked to Unity Cloud, and holds all settings.

**New here? Follow the [Setup Guide](Documentation~/SetupGuide.md)**: linking the project, creating leaderboards in the Unity Dashboard, and the code, step by step.

## Requirements

- Unity 2022.3 or newer (Leaderboards 2.4 needs Unity 6; use Leaderboards 2.3 on 2022.3)
- A Unity Cloud project linked to your Unity project (free tier is enough to start)
- These Unity packages, installed from the setup window:
  - `com.unity.services.authentication` 3.0 or newer (brings `com.unity.services.core`)
  - `com.unity.services.cloudsave` 3.1 or newer, for cloud save
  - `com.unity.services.leaderboards` 2.0 or newer, for leaderboards

Tested against Authentication 3.9.0, Cloud Save 3.4.2, Leaderboards 2.4.0 and Core 1.19.0.

## Installation

**Package Manager → + → Add package from git URL…**

```
https://github.com/kuntal-gupta/playerkit.git#v1.0.0
```

Or add it to `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.puzzlecraftgames.playerkit": "https://github.com/kuntal-gupta/playerkit.git#v1.0.0"
  }
}
```

The `#v1.0.0` tag pins a version. Then open **Tools → Player Kit → Setup Window**, click **Create Settings** and install the packages it lists.

## Scripting define

When Player Kit is installed it adds the `PLAYER_KIT` scripting define for Android, iOS and Standalone, and it removes it just before the package is uninstalled. Wrap game code that names kit types in it, so the game still compiles without the kit:

```csharp
#if PLAYER_KIT
using PlayerKit;
#endif

public bool IsOnline()
{
#if PLAYER_KIT
    return PlayerAccount.IsSignedIn;
#else
    return false;
#endif
}
```

The kit's own code never uses the define.

## Quick start

```csharp
using PlayerKit;

// Saving: works offline and before sign-in, reaches the cloud by itself.
PlayerSave.SetInt("coins", 250);
int coins = PlayerSave.GetInt("coins");

// Or keep the whole save in one object.
var progress = new SaveSlot<Progress>("progress");   // Progress is a [Serializable] class
progress.Data.level++;
progress.Save();

// Reload what another device changed, after the sign-in sync.
PlayerSave.DataChanged += keys => progress.Load();

// Leaderboards: use the key you gave the leaderboard in the settings.
var result = await PlayerLeaderboards.SubmitScoreAsync("high_score", 1200);
var top = await PlayerLeaderboards.GetTopWithPlayerAsync("high_score", 10);
if (top.Success)
    foreach (var entry in top.Value.Entries)
        Debug.Log($"{entry.Position}. {entry.DisplayName} {entry.Score}");
else
    Debug.Log(top.Error);   // NotSignedIn, Offline, RateLimited, NotAvailable…
```

Every call also has a callback version (`PlayerLeaderboards.GetTopScores(key, 10, result => …)`) that calls back on the main thread.

## What's in the box

| Class | What it does |
|---|---|
| `PlayerAccount` | Sign-in, player ID and name, sign-out, account deletion |
| `PlayerSave` | Keyed save on the device, synced with Cloud Save |
| `SaveSlot<T>` | A whole save in one object under one key |
| `PlayerLeaderboards` | Submit scores, top scores, player rank, scores around the player |
| `PlayerKit.UI.LeaderboardView` | A uGUI list you build in the editor and assign in the Inspector |
| `PlayerKitSettings` | The settings asset in `Resources/PlayerKit` |

## Samples

Import **Basic Integration** from the package's Samples tab in Package Manager. It signs in, keeps a save slot, sets a player name and submits and lists scores.

## License

MIT. See [LICENSE.md](LICENSE.md).
