using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace PlayerKit.Tests
{
    public class PlayerKitSettingsTests
    {
        private PlayerKitSettings _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = ScriptableObject.CreateInstance<PlayerKitSettings>();
            _settings.leaderboards.Add(new LeaderboardDefinition { key = "high_score", leaderboardId = "HighScore" });
            _settings.leaderboards.Add(new LeaderboardDefinition { key = "fastest", leaderboardId = "Fastest", order = ScoreOrder.LowerIsBetter });
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_settings);

        [Test]
        public void GetLeaderboard_ByKeyOrId()
        {
            Assert.AreEqual("HighScore", _settings.GetLeaderboard("high_score").leaderboardId);
            Assert.AreEqual("fastest", _settings.GetLeaderboard("Fastest").key);
            Assert.IsNull(_settings.GetLeaderboard("missing"));
            Assert.IsNull(_settings.GetLeaderboard(null));
        }

        [Test]
        public void Validate_FindsProblems()
        {
            Assert.IsEmpty(_settings.Validate());
            _settings.leaderboards.Add(new LeaderboardDefinition { key = "high_score", leaderboardId = "" });
            var problems = _settings.Validate();
            Assert.AreEqual(2, problems.Count);
        }

        [Test]
        public void Defaults_AreSafe()
        {
            Assert.IsTrue(_settings.signInOnStart);
            Assert.IsTrue(_settings.cloudSaveEnabled);
            Assert.AreEqual(ConflictRule.NewestWins, _settings.conflictRule);
            Assert.GreaterOrEqual(_settings.minSecondsBetweenUploads, 1f);
        }
    }

    public class LocalSaveFileTests
    {
        [Test]
        public void Json_RoundTrips()
        {
            var cache = new SaveCache { OwnerPlayerId = "p1" };
            cache.Set("coins", "42", 100);
            cache.Set("name", "Rook \"the\" é", 200);
            cache.MarkUploaded(cache.SnapshotDirty());
            cache.Delete("coins", 300);

            var back = new SaveCache();
            LocalSaveFile.FromJson(LocalSaveFile.ToJson(cache), back);
            Assert.AreEqual("p1", back.OwnerPlayerId);
            Assert.AreEqual("Rook \"the\" é", back.Get("name"));
            Assert.IsFalse(back.Has("coins"));
            Assert.IsTrue(back.GetRecord("coins").deleted);
            Assert.AreEqual(200, back.GetRecord("name").syncedModified);
        }

        [Test]
        public void EmptyJson_GivesEmptySave()
        {
            var cache = new SaveCache();
            LocalSaveFile.FromJson("", cache);
            Assert.AreEqual(0, cache.Count);
            Assert.IsNull(cache.OwnerPlayerId);
        }
    }

    public class PlayerSaveLocalTests
    {
        [System.Serializable]
        private class Progress
        {
            public int level;
            public string[] unlocked = new string[0];
        }

        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "PlayerKitTests_" + System.Guid.NewGuid().ToString("N"));
            PlayerSave.ResetForTests(Path.Combine(_dir, "save.json"));
        }

        [TearDown]
        public void TearDown()
        {
            PlayerSave.ResetForTests(null);
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void TypedValues_RoundTrip()
        {
            Assert.IsTrue(PlayerSave.SetInt("coins", 250));
            PlayerSave.SetFloat("volume", 0.75f);
            PlayerSave.SetBool("music", true);
            PlayerSave.SetLong("big", 9_000_000_000L);
            Assert.AreEqual(250, PlayerSave.GetInt("coins"));
            Assert.AreEqual(0.75f, PlayerSave.GetFloat("volume"));
            Assert.IsTrue(PlayerSave.GetBool("music"));
            Assert.AreEqual(9_000_000_000L, PlayerSave.GetLong("big"));
            Assert.AreEqual(7, PlayerSave.GetInt("missing", 7));
        }

        [Test]
        public void InvalidKey_IsRefused()
        {
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not a valid save key"));
            Assert.IsFalse(PlayerSave.SetString("bad key", "x"));
            Assert.IsFalse(PlayerSave.HasKey("bad key"));
        }

        [Test]
        public void Objects_AreSavedAsJson_AndWrittenToDisk()
        {
            PlayerSave.SetObject("progress", new Progress { level = 3, unlocked = new[] { "a", "b" } });
            Assert.IsTrue(File.Exists(Path.Combine(_dir, "save.json")), "Outside play mode the file is written at once.");

            PlayerSave.ResetForTests(Path.Combine(_dir, "save.json")); // reload from disk
            var back = PlayerSave.GetObject<Progress>("progress");
            Assert.AreEqual(3, back.level);
            CollectionAssert.AreEqual(new[] { "a", "b" }, back.unlocked);
            Assert.IsTrue(PlayerSave.HasUnsyncedChanges);
        }

        [Test]
        public void SaveSlot_LoadsAndSaves()
        {
            using (var slot = new SaveSlot<Progress>("slot"))
            {
                Assert.AreEqual(0, slot.Data.level);
                slot.Data.level = 9;
                slot.Save();
            }
            using (var again = new SaveSlot<Progress>("slot"))
                Assert.AreEqual(9, again.Data.level);
        }

        [Test]
        public void DeleteKey_Removes()
        {
            PlayerSave.SetString("k", "v");
            PlayerSave.DeleteKey("k");
            Assert.IsFalse(PlayerSave.HasKey("k"));
            Assert.AreEqual("d", PlayerSave.GetString("k", "d"));
        }

        [Test]
        public void DeleteAll_LocalOnly_ClearsEverything()
        {
            PlayerSave.SetString("k", "v");
            var result = PlayerSave.DeleteAllAsync(includeCloud: false).Result;
            Assert.IsTrue(result.Success);
            Assert.AreEqual(0, PlayerSave.Keys.Count);
            Assert.IsFalse(File.Exists(Path.Combine(_dir, "save.json")));
        }

        [Test]
        public void CloudCalls_WithoutSignIn_FailCleanly()
        {
            var result = PlayerSave.UploadNowAsync().Result;
            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.Error == PlayerError.NotAvailable || result.Error == PlayerError.NotSignedIn, result.ToString());
        }
    }

    public class SafeCallTests
    {
        [Test]
        public void Leaderboards_WithoutSignIn_FailCleanly()
        {
            var result = PlayerLeaderboards.GetTopScoresAsync("anything").Result;
            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.Error == PlayerError.NotAvailable || result.Error == PlayerError.NotSignedIn, result.ToString());
        }

        [Test]
        public void Leaderboards_EmptyKey_IsInvalidInput()
        {
            var result = PlayerLeaderboards.GetTopScoresAsync("").Result;
            Assert.AreEqual(PlayerError.InvalidInput, result.Error);
        }

        [Test]
        public void SetPlayerName_Empty_IsInvalidInput()
        {
            Task<PlayerResult<string>> task = PlayerAccount.SetPlayerNameAsync("   ");
            Assert.AreEqual(PlayerError.InvalidInput, task.Result.Error);
        }
    }
}
