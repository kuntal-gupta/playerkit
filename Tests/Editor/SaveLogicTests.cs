using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace PlayerKit.Tests
{
    public class SaveCacheTests
    {
        [Test]
        public void Set_StoresValueAndMarksDirty()
        {
            var cache = new SaveCache();
            Assert.IsTrue(cache.Set("coins", "10", 1000));
            Assert.AreEqual("10", cache.Get("coins"));
            Assert.IsTrue(cache.HasDirty);
        }

        [Test]
        public void Set_SameValue_ReturnsFalse()
        {
            var cache = new SaveCache();
            cache.Set("coins", "10", 1000);
            Assert.IsFalse(cache.Set("coins", "10", 2000));
        }

        [Test]
        public void Set_TimeNeverGoesBackwards()
        {
            var cache = new SaveCache();
            cache.Set("k", "a", 5000);
            cache.Set("k", "b", 4000); // clock moved back
            Assert.Greater(cache.GetRecord("k").modified, 5000);
        }

        [Test]
        public void Delete_BeforeFirstSync_KeepsMarker()
        {
            var cache = new SaveCache();
            cache.Set("k", "a", 1);
            Assert.IsTrue(cache.Delete("k", 2));
            Assert.IsFalse(cache.Has("k"));
            Assert.IsTrue(cache.GetRecord("k").deleted);
        }

        [Test]
        public void Delete_NeverUploadedAfterSync_RemovesOutright()
        {
            var cache = new SaveCache { OwnerPlayerId = "p1" };
            cache.Set("k", "a", 1);
            cache.Delete("k", 2);
            Assert.IsNull(cache.GetRecord("k"));
        }

        [Test]
        public void MarkUploaded_ClearsDirty_UnlessChangedMeanwhile()
        {
            var cache = new SaveCache();
            cache.Set("a", "1", 10);
            cache.Set("b", "1", 10);
            var sent = cache.SnapshotDirty();
            cache.Set("b", "2", 20); // changed during upload
            cache.MarkUploaded(sent, new Dictionary<string, string> { { "a", "lockA" }, { "b", "lockB" } });

            Assert.IsFalse(cache.GetRecord("a").dirty);
            Assert.AreEqual(10, cache.GetRecord("a").syncedModified);
            Assert.AreEqual("lockA", cache.GetRecord("a").writeLock);
            Assert.IsTrue(cache.GetRecord("b").dirty);
            Assert.AreEqual(10, cache.GetRecord("b").syncedModified);
        }

        [Test]
        public void MarkUploaded_RemovesDeletedMarkers()
        {
            var cache = new SaveCache();
            cache.Set("a", "1", 10);
            cache.Delete("a", 11);
            cache.MarkUploaded(cache.SnapshotDirty());
            Assert.IsNull(cache.GetRecord("a"));
        }
    }

    public class SaveEnvelopeTests
    {
        [Test]
        public void WrapThenUnwrap_RoundTrips()
        {
            var v = SaveEnvelope.Unwrap(SaveEnvelope.Wrap("{\"a\":\"x:y\"}", 1234567890123), 0);
            Assert.AreEqual("{\"a\":\"x:y\"}", v.Value);
            Assert.AreEqual(1234567890123, v.Modified);
        }

        [Test]
        public void Unwrap_PlainValue_UsesFallbackTime()
        {
            var v = SaveEnvelope.Unwrap("hello", 77, "lock");
            Assert.AreEqual("hello", v.Value);
            Assert.AreEqual(77, v.Modified);
            Assert.AreEqual("lock", v.WriteLock);
        }

        [Test]
        public void Unwrap_BrokenPrefix_IsPlainValue()
        {
            Assert.AreEqual("pk1:abc:x", SaveEnvelope.Unwrap("pk1:abc:x", 5).Value);
        }
    }

    public class SaveKeysTests
    {
        [TestCase("coins", true)]
        [TestCase("level_2-best", true)]
        [TestCase("", false)]
        [TestCase(null, false)]
        [TestCase("has space", false)]
        [TestCase("dot.key", false)]
        public void IsValid(string key, bool expected) => Assert.AreEqual(expected, SaveKeys.IsValid(key));

        [Test]
        public void IsValid_RejectsTooLong() => Assert.IsFalse(SaveKeys.IsValid(new string('a', 256)));
    }

    public class SyncPlannerTests
    {
        private static Dictionary<string, CloudValue> Cloud(params (string key, string value, long time)[] items) =>
            items.ToDictionary(i => i.key, i => new CloudValue(i.value, i.time, "lock-" + i.key));

        private static SaveCache Synced(string owner, params (string key, string value, long time)[] items)
        {
            var cache = new SaveCache();
            cache.Load(items.Select(i => new SaveRecord(i.key, i.value, i.time) { syncedModified = i.time }), owner);
            return cache;
        }

        [Test]
        public void CloudOnlyKey_IsTaken()
        {
            var plan = SyncPlanner.Plan(new SaveCache(), Cloud(("coins", "5", 100)), "p1", ConflictRule.NewestWins);
            Assert.AreEqual(1, plan.TakeCloud.Count);
            CollectionAssert.AreEqual(new[] { "coins" }, plan.ChangedKeys);
        }

        [Test]
        public void LocalOnlyNewKey_IsUploaded()
        {
            var cache = new SaveCache();
            cache.Set("coins", "5", 100);
            var plan = SyncPlanner.Plan(cache, Cloud(), "p1", ConflictRule.NewestWins);
            Assert.AreEqual(1, plan.Upload.Count);
            Assert.IsEmpty(plan.ChangedKeys);
        }

        [Test]
        public void SyncedKeyMissingInCloud_WasDeletedElsewhere()
        {
            var cache = Synced("p1", ("coins", "5", 100));
            var plan = SyncPlanner.Plan(cache, Cloud(), "p1", ConflictRule.NewestWins);
            CollectionAssert.AreEqual(new[] { "coins" }, plan.RemoveLocal);
            CollectionAssert.AreEqual(new[] { "coins" }, plan.ChangedKeys);
        }

        [Test]
        public void UnchangedHere_ChangedInCloud_TakesCloud()
        {
            var cache = Synced("p1", ("coins", "5", 100));
            var plan = SyncPlanner.Plan(cache, Cloud(("coins", "9", 200)), "p1", ConflictRule.LocalWins);
            Assert.AreEqual("9", plan.TakeCloud.Single().value);
            Assert.AreEqual(0, plan.Conflicts);
        }

        [Test]
        public void ChangedHere_UnchangedInCloud_UploadsWithCloudLock()
        {
            var cache = Synced("p1", ("coins", "5", 100));
            cache.Set("coins", "6", 150);
            var plan = SyncPlanner.Plan(cache, Cloud(("coins", "5", 100)), "p1", ConflictRule.CloudWins);
            var up = plan.Upload.Single();
            Assert.AreEqual("6", up.value);
            Assert.AreEqual("lock-coins", up.writeLock);
            Assert.AreEqual(0, plan.Conflicts);
        }

        [TestCase(ConflictRule.NewestWins, 300, "cloud")]
        [TestCase(ConflictRule.NewestWins, 200, "local")]
        [TestCase(ConflictRule.CloudWins, 200, "cloud")]
        [TestCase(ConflictRule.LocalWins, 300, "local")]
        public void ChangedInBoth_FollowsRule(ConflictRule rule, long cloudTime, string winner)
        {
            var cache = Synced("p1", ("coins", "5", 100));
            cache.Set("coins", "local", 250);
            var plan = SyncPlanner.Plan(cache, Cloud(("coins", "cloud", cloudTime)), "p1", rule);
            Assert.AreEqual(1, plan.Conflicts);
            if (winner == "cloud") Assert.AreEqual("cloud", plan.TakeCloud.Single().value);
            else Assert.AreEqual("local", plan.Upload.Single().value);
        }

        [Test]
        public void NewestWins_TieGoesToCloud()
        {
            var cache = Synced("p1", ("k", "a", 100));
            cache.Set("k", "local", 250);
            var plan = SyncPlanner.Plan(cache, Cloud(("k", "cloud", 250)), "p1", ConflictRule.NewestWins);
            Assert.AreEqual(1, plan.TakeCloud.Count);
        }

        [Test]
        public void CustomResolver_MergedValueIsUploadedAndReported()
        {
            var cache = Synced("p1", ("coins", "5", 100));
            cache.Set("coins", "7", 250);
            SaveConflictResolver max = (key, local, cloud) => int.Parse(local) > int.Parse(cloud) ? local : cloud;
            SaveConflictResolver sum = (key, local, cloud) => (int.Parse(local) + int.Parse(cloud)).ToString();

            var keepLocal = SyncPlanner.Plan(cache, Cloud(("coins", "6", 300)), "p1", ConflictRule.Custom, max);
            Assert.AreEqual("7", keepLocal.Upload.Single().value);

            var merged = SyncPlanner.Plan(cache, Cloud(("coins", "6", 300)), "p1", ConflictRule.Custom, sum);
            var up = merged.Upload.Single();
            Assert.AreEqual("13", up.value);
            Assert.Greater(up.modified, 300);
            CollectionAssert.Contains(merged.ChangedKeys, "coins");
        }

        [Test]
        public void CustomResolver_ReturningCloud_TakesCloud()
        {
            var cache = Synced("p1", ("k", "a", 100));
            cache.Set("k", "local", 250);
            var plan = SyncPlanner.Plan(cache, Cloud(("k", "cloud", 200)), "p1", ConflictRule.Custom, (k, l, c) => c);
            Assert.AreEqual(1, plan.TakeCloud.Count);
        }

        [Test]
        public void SameValue_IsMarkedSynced()
        {
            var cache = new SaveCache();
            cache.Set("k", "same", 50);
            var plan = SyncPlanner.Plan(cache, Cloud(("k", "same", 80)), "p1", ConflictRule.NewestWins);
            Assert.AreEqual(1, plan.MarkSynced.Count);
            Assert.IsFalse(plan.HasUploads);
        }

        [Test]
        public void LocalDelete_UnchangedCloud_UploadsDelete()
        {
            var cache = Synced("p1", ("k", "a", 100));
            cache.Delete("k", 200);
            var plan = SyncPlanner.Plan(cache, Cloud(("k", "a", 100)), "p1", ConflictRule.NewestWins);
            Assert.IsTrue(plan.Upload.Single().deleted);
        }

        [Test]
        public void OtherAccountsData_IsReplacedByCloud()
        {
            var cache = Synced("old", ("coins", "999", 100), ("only_old", "x", 100));
            var plan = SyncPlanner.Plan(cache, Cloud(("coins", "5", 50)), "new", ConflictRule.LocalWins);
            CollectionAssert.AreEquivalent(new[] { "only_old" }, plan.RemoveLocal);
            Assert.AreEqual("5", plan.TakeCloud.Single().value);
            CollectionAssert.AreEquivalent(new[] { "only_old", "coins" }, plan.ChangedKeys);
            Assert.IsFalse(plan.HasUploads);
        }

        [Test]
        public void OtherAccountsData_EmptyCloud_IsAdopted()
        {
            var cache = Synced("old", ("coins", "999", 100));
            var plan = SyncPlanner.Plan(cache, Cloud(), "new", ConflictRule.NewestWins);
            Assert.AreEqual("999", plan.Upload.Single().value);
        }

        [Test]
        public void ApplyThenPlanAgain_IsStable()
        {
            var cache = new SaveCache();
            cache.Set("a", "1", 100);
            var cloud = Cloud(("b", "2", 50));
            var plan = SyncPlanner.Plan(cache, cloud, "p1", ConflictRule.NewestWins);
            cache.Apply(plan);
            cache.OwnerPlayerId = "p1";
            cache.MarkUploaded(cache.SnapshotDirty(), new Dictionary<string, string> { { "a", "lockA" } });
            Assert.IsFalse(cache.HasDirty);

            cloud["a"] = new CloudValue("1", 100, "lockA");
            var second = SyncPlanner.Plan(cache, cloud, "p1", ConflictRule.NewestWins);
            Assert.IsFalse(second.HasUploads);
            Assert.IsEmpty(second.ChangedKeys);
        }
    }

    public class SaveSchedulerTests
    {
        private static SaveScheduler Make() => new SaveScheduler { Delay = 3, MaxWait = 30, MinInterval = 10 };

        [Test]
        public void NothingPending_NotDue()
        {
            var s = Make();
            Assert.IsFalse(s.IsDue(100));
            Assert.AreEqual(double.PositiveInfinity, s.SecondsUntilDue(100));
        }

        [Test]
        public void DueAfterDelay()
        {
            var s = Make();
            s.NotifyChange(100);
            Assert.IsFalse(s.IsDue(102));
            Assert.IsTrue(s.IsDue(103));
        }

        [Test]
        public void ConstantChanges_FlushAtMaxWait()
        {
            var s = Make();
            for (var t = 100; t < 130; t++) { s.NotifyChange(t); Assert.IsFalse(s.IsDue(t)); }
            s.NotifyChange(130);
            Assert.IsTrue(s.IsDue(130));
        }

        [Test]
        public void MinInterval_SpacesUploads()
        {
            var s = Make();
            s.NotifyChange(100);
            s.FlushStarted(103);
            s.NotifyChange(104);
            Assert.IsFalse(s.IsDue(108));
            Assert.IsTrue(s.IsDue(113));
        }

        [Test]
        public void FlushFailed_BlocksForRetryAfter()
        {
            var s = Make();
            s.NotifyChange(100);
            s.FlushStarted(103);
            s.FlushFailed(104, 60);
            Assert.IsTrue(s.HasPending);
            Assert.IsFalse(s.IsDue(150));
            Assert.IsFalse(s.CanFlushNow(150));
            Assert.IsTrue(s.IsDue(164));
        }

        [Test]
        public void CanFlushNow_SkipsDelay()
        {
            var s = Make();
            s.NotifyChange(100);
            Assert.IsTrue(s.CanFlushNow(100.1));
        }

        [Test]
        public void Backoff_GrowsToCap()
        {
            Assert.AreEqual(5, RetryBackoff.Delay(0));
            Assert.AreEqual(10, RetryBackoff.Delay(1));
            Assert.AreEqual(80, RetryBackoff.Delay(4));
            Assert.AreEqual(120, RetryBackoff.Delay(5));
            Assert.AreEqual(120, RetryBackoff.Delay(50));
        }
    }
}
