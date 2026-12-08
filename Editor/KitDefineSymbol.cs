using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.PackageManager;

namespace PlayerKit.Editor
{
    /// <summary>
    /// Keeps the PLAYER_KIT scripting define in step with this package, so game code can wrap kit calls
    /// in <c>#if PLAYER_KIT</c>. The define is added for Android, iOS and Standalone whenever the kit loads,
    /// and removed just before the package is removed, while this code can still run.
    /// The kit's own code never uses it.
    /// </summary>
    [InitializeOnLoad]
    internal static class KitDefineSymbol
    {
        internal const string Symbol      = "PLAYER_KIT";
        internal const string PackageName = "com.puzzlecraftgames.playerkit";

        internal static readonly NamedBuildTarget[] Targets =
            { NamedBuildTarget.Android, NamedBuildTarget.iOS, NamedBuildTarget.Standalone };

        static KitDefineSymbol()
        {
            Events.registeringPackages -= OnRegisteringPackages;
            Events.registeringPackages += OnRegisteringPackages;
            EditorApplication.delayCall += () => Apply(true);
        }

        private static void OnRegisteringPackages(PackageRegistrationEventArgs args)
        {
            foreach (var package in args.removed)
            {
                if (package.name != PackageName) continue;
                Apply(false);
                return;
            }
        }

        /// <summary>Adds (true) or removes (false) the define on every target, writing only what changes.</summary>
        internal static void Apply(bool defined)
        {
            foreach (var target in Targets)
            {
                PlayerSettings.GetScriptingDefineSymbols(target, out var defines);
                var updated = WithSymbol(defines, Symbol, defined);
                if (SameList(defines, updated)) continue;
                PlayerSettings.SetScriptingDefineSymbols(target, updated);
            }
        }

        /// <summary>
        /// The define list with the symbol present (on) or absent (off): entries trimmed, empty ones and
        /// duplicates dropped, order kept. A symbol already in the list keeps its place, so two kits never
        /// keep rewriting the list after each other; a new one goes last.
        /// </summary>
        internal static string[] WithSymbol(string[] defines, string symbol, bool on)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (defines != null)
            {
                foreach (var raw in defines)
                {
                    var define = raw?.Trim();
                    if (string.IsNullOrEmpty(define) || !seen.Add(define)) continue;
                    if (define == symbol && !on) continue;
                    result.Add(define);
                }
            }
            if (on && !seen.Contains(symbol)) result.Add(symbol);
            return result.ToArray();
        }

        private static bool SameList(string[] a, string[] b)
        {
            if ((a?.Length ?? 0) != b.Length) return false;
            for (var i = 0; i < b.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}
