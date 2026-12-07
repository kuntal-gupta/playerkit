using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditorInternal;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace PlayerKit.Editor
{
    /// <summary>A Unity Gaming Services package the setup window can install.</summary>
    internal sealed class KitPackage
    {
        public readonly string Id;
        public readonly string DisplayName;
        public readonly string DocsUrl;
        public readonly string Note;

        public KitPackage(string id, string displayName, string docsUrl, string note)
        {
            Id          = id;
            DisplayName = displayName;
            DocsUrl     = docsUrl;
            Note        = note;
        }
    }

    /// <summary>The packages Player Kit uses. All come from the Unity registry.</summary>
    internal static class KitPackages
    {
        public static readonly KitPackage Authentication = new KitPackage(
            "com.unity.services.authentication", "Authentication",
            "https://docs.unity.com/ugs/en-us/manual/authentication/manual/overview",
            "Needed for everything. Brings Services Core with it. Version 3.0 or newer.");

        public static readonly KitPackage CloudSave = new KitPackage(
            "com.unity.services.cloudsave", "Cloud Save",
            "https://docs.unity.com/ugs/en-us/manual/cloud-save/manual",
            "For PlayerSave cloud sync. Version 3.1 or newer.");

        public static readonly KitPackage Leaderboards = new KitPackage(
            "com.unity.services.leaderboards", "Leaderboards",
            "https://docs.unity.com/ugs/en-us/manual/leaderboards/manual/leaderboards",
            "For PlayerLeaderboards. Version 2.0 or newer (2.4 needs Unity 6).");

        public static readonly KitPackage[] All = { Authentication, CloudSave, Leaderboards };

        /// <summary>The packages the current settings use.</summary>
        public static List<KitPackage> Required(PlayerKitSettings settings)
        {
            var list = new List<KitPackage> { Authentication };
            if (settings == null) return list;
            if (settings.cloudSaveEnabled) list.Add(CloudSave);
            if (settings.leaderboards != null && settings.leaderboards.Count > 0) list.Add(Leaderboards);
            return list;
        }
    }

    /// <summary>Installs packages with the Package Manager and tracks the request.</summary>
    [InitializeOnLoad]
    internal static class KitPackageInstaller
    {
        private static Dictionary<string, string> _installed;
        private static Request _request;
        private static string _busyLabel;

        public static bool IsBusy => _request != null;
        public static string BusyLabel => _busyLabel;

        static KitPackageInstaller()
        {
            Events.registeredPackages += _ => _installed = null;
        }

        /// <summary>Installed version, or null.</summary>
        public static string InstalledVersion(string packageId)
        {
            if (_installed == null)
            {
                _installed = new Dictionary<string, string>();
                foreach (var info in PackageInfo.GetAllRegisteredPackages())
                    _installed[info.name] = info.version;
            }
            return _installed.TryGetValue(packageId, out var version) ? version : null;
        }

        public static bool IsInstalled(string packageId) => InstalledVersion(packageId) != null;

        public static void Install(IList<KitPackage> packages)
        {
            if (IsBusy || packages.Count == 0) return;
            _busyLabel = "Installing " + string.Join(", ", packages.Select(p => p.DisplayName)) + "…";
            _request = Client.AddAndRemove(packages.Select(p => p.Id).ToArray());
            EditorApplication.update += Poll;
            Debug.Log("[PlayerKit] " + _busyLabel);
        }

        private static void Poll()
        {
            if (_request == null || !_request.IsCompleted) return;
            EditorApplication.update -= Poll;
            var label = _busyLabel.TrimEnd('…');
            if (_request.Status == StatusCode.Failure)
            {
                var message = _request.Error?.message ?? "Unknown error";
                Debug.LogError($"[PlayerKit] {label} failed: {message}");
                EditorUtility.DisplayDialog("Player Kit", $"{label} failed.\n\n{message}", "OK");
            }
            else
            {
                Debug.Log($"[PlayerKit] {label} done.");
            }
            _request = null;
            _busyLabel = null;
            _installed = null;
            InternalEditorUtility.RepaintAllViews();
        }
    }

    /// <summary>The package rows of the setup window.</summary>
    internal static class KitPackageGUI
    {
        private static readonly Color Green = new Color(0.30f, 0.80f, 0.45f);
        private static GUIStyle _wrapMini;
        private static GUIStyle WrapMini => _wrapMini ??= new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };

        public static void DrawPanel(string title, IList<KitPackage> packages)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label(title, EditorStyles.boldLabel);
                foreach (var package in packages) DrawRow(package);
                var missing = packages.Where(p => !KitPackageInstaller.IsInstalled(p.Id)).ToList();
                if (missing.Count > 1)
                {
                    using (new EditorGUI.DisabledScope(KitPackageInstaller.IsBusy))
                        if (GUILayout.Button($"Install All Missing ({missing.Count})", GUILayout.Height(24)))
                            KitPackageInstaller.Install(missing);
                }
                if (KitPackageInstaller.IsBusy)
                    EditorGUILayout.HelpBox(KitPackageInstaller.BusyLabel + " Unity recompiles when it finishes.", MessageType.None);
            }
        }

        private static void DrawRow(KitPackage package)
        {
            var version = KitPackageInstaller.InstalledVersion(package.Id);
            using (new EditorGUILayout.HorizontalScope())
            {
                var previous = GUI.contentColor;
                GUI.contentColor = version != null ? Green : Color.gray;
                GUILayout.Label(version != null ? "✓" : "○", EditorStyles.boldLabel, GUILayout.Width(16));
                GUI.contentColor = previous;
                GUILayout.Label(package.DisplayName);
                GUILayout.FlexibleSpace();
                if (version == null)
                {
                    using (new EditorGUI.DisabledScope(KitPackageInstaller.IsBusy))
                        if (GUILayout.Button("Install", GUILayout.Width(70)))
                            KitPackageInstaller.Install(new[] { package });
                }
                else
                {
                    GUILayout.Label("v" + version, EditorStyles.miniLabel, GUILayout.Width(70));
                }
                if (GUILayout.Button("Docs", EditorStyles.miniButton, GUILayout.Width(42)))
                    Application.OpenURL(package.DocsUrl);
            }
            GUILayout.Label(package.Id + "  ·  " + package.Note, WrapMini);
        }
    }
}
