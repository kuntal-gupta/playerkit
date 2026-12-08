using NUnit.Framework;
using PlayerKit.Editor;

namespace PlayerKit.Tests
{
    public class KitDefineSymbolTests
    {
        [Test]
        public void Symbol_IsPlayerKit() => Assert.AreEqual("PLAYER_KIT", KitDefineSymbol.Symbol);

        [Test]
        public void On_AddsOnce_AtTheEnd()
        {
            var result = KitDefineSymbol.WithSymbol(new[] { "A", "B" }, "PLAYER_KIT", true);
            CollectionAssert.AreEqual(new[] { "A", "B", "PLAYER_KIT" }, result);

            var again = KitDefineSymbol.WithSymbol(result, "PLAYER_KIT", true);
            CollectionAssert.AreEqual(result, again);
        }

        [Test]
        public void Off_Removes_AndLeavesOthersAlone()
        {
            var result = KitDefineSymbol.WithSymbol(new[] { "A", "PLAYER_KIT", "B" }, "PLAYER_KIT", false);
            CollectionAssert.AreEqual(new[] { "A", "B" }, result);
        }

        [Test]
        public void Cleans_Trims_DropsEmptyAndDuplicates()
        {
            var result = KitDefineSymbol.WithSymbol(new[] { " A ", "", null, "A", " PLAYER_KIT", "B" }, "PLAYER_KIT", true);
            CollectionAssert.AreEqual(new[] { "A", "PLAYER_KIT", "B" }, result);
        }

        // Moving the symbol to the end made Unity recompile forever beside another kit doing the same.
        [Test]
        public void On_KeepsTheSymbolWhereItAlreadyIs()
        {
            var list = new[] { "A", "PLAYER_KIT", "OTHER_KIT" };
            CollectionAssert.AreEqual(list, KitDefineSymbol.WithSymbol(list, "PLAYER_KIT", true));
        }

        [Test]
        public void Null_List()
        {
            CollectionAssert.AreEqual(new[] { "PLAYER_KIT" }, KitDefineSymbol.WithSymbol(null, "PLAYER_KIT", true));
            CollectionAssert.IsEmpty(KitDefineSymbol.WithSymbol(null, "PLAYER_KIT", false));
        }

        [Test]
        public void PackageName_MatchesPackageJson()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(KitDefineSymbol).Assembly);
            if (info == null) Assert.Inconclusive("The kit is not installed as a package here.");
            Assert.AreEqual(info.name, KitDefineSymbol.PackageName);
        }
    }
}
