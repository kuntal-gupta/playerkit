using System;
using PlayerKit;
using UnityEngine;

namespace PlayerKit.Samples
{
    /// <summary>
    /// A quick test of Player Kit: add this to an empty GameObject in a test scene and press Play.
    /// Set up the kit first in Tools > Player Kit > Setup Window, and add a leaderboard with the key
    /// "high_score" (or change <see cref="leaderboardKey"/>).
    /// It draws with OnGUI so it needs no UI setup; build your real screens in the editor.
    /// </summary>
    public class PlayerKitDemo : MonoBehaviour
    {
        [Serializable]
        private class Progress
        {
            public int level = 1;
            public int coins;
        }

        [SerializeField] private string leaderboardKey = "high_score";

        private SaveSlot<Progress> _progress;
        private string _status = "Starting…";
        private string _board = "";
        private string _name = "";

        private void Start()
        {
            // The whole save in one object. It is on the device at once and in the cloud a few seconds later.
            _progress = new SaveSlot<Progress>("progress");
            _progress.Reloaded += p => _status = $"Cloud save loaded: level {p.level}, {p.coins} coins";

            PlayerAccount.SignedIn += () => _status = "Signed in as " + PlayerAccount.PlayerId;
            PlayerAccount.SignInFailed += r => _status = "Sign-in failed: " + r.Message;
            // Sign In On Start does this by itself; calling it again is harmless.
            PlayerAccount.SignIn();
        }

        private void OnDestroy() => _progress?.Dispose();

        private void OnGUI()
        {
            GUI.matrix = Matrix4x4.Scale(Vector3.one * Mathf.Max(1f, Screen.dpi / 160f));
            GUILayout.BeginArea(new Rect(16, 16, 340, 900));

            GUILayout.Label($"Player: {PlayerAccount.DisplayName ?? "(no name)"}  ·  {PlayerAccount.State}");
            GUILayout.Label($"Level {_progress.Data.level}  ·  {_progress.Data.coins} coins" +
                            (PlayerSave.HasUnsyncedChanges ? "  (not uploaded yet)" : ""));
            GUILayout.Label(_status);
            GUILayout.Space(8);

            if (GUILayout.Button("+10 coins"))
            {
                _progress.Data.coins += 10;
                _progress.Save();
            }
            if (GUILayout.Button("Next level"))
            {
                _progress.Data.level++;
                _progress.Save();
                SubmitScore(_progress.Data.level * 100 + _progress.Data.coins);
            }
            if (GUILayout.Button("Sync now"))
                PlayerSave.Sync(r => _status = r.Success ? "Synced" : "Sync: " + r);

            GUILayout.Space(8);
            _name = GUILayout.TextField(_name, 50);
            if (GUILayout.Button("Set name"))
                _ = SetName(_name);

            GUILayout.Space(8);
            if (GUILayout.Button("Show top 10 + me"))
            {
                PlayerLeaderboards.GetTopWithPlayer(leaderboardKey, 10, r =>
                {
                    if (!r.Success) { _board = r.ToString(); return; }
                    _board = "";
                    foreach (var e in r.Value.Entries)
                        _board += $"{e.Position}. {e.DisplayName}  {e.Score}{(e.IsCurrentPlayer ? "  ← you" : "")}\n";
                    if (r.Value.IsEmpty) _board = "No scores yet.";
                });
            }
            GUILayout.Label(_board);

            GUILayout.EndArea();
        }

        private void SubmitScore(double score)
        {
            PlayerLeaderboards.SubmitScore(leaderboardKey, score, r =>
            {
                if (!r.Success) _status = "Score: " + r;
                else if (r.Value.Queued) _status = $"Score {score} kept, sent after sign-in";
                else if (r.Value.SkippedNotBetter) _status = $"Score {score} is not a new best";
                else _status = $"Score sent: position {r.Value.Entry?.Position}";
            });
        }

        private async System.Threading.Tasks.Task SetName(string name)
        {
            var result = await PlayerAccount.SetPlayerNameAsync(name);
            _status = result.Success ? "Name set: " + result.Value : "Name: " + result;
        }
    }
}
