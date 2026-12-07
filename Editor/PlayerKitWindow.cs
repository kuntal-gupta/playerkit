using System.IO;
using UnityEditor;
using UnityEngine;

namespace PlayerKit.Editor
{
    /// <summary>Tools > Player Kit > Setup Window: packages, Unity Cloud link, settings and save tools.</summary>
    public class PlayerKitWindow : EditorWindow
    {
        internal const string SettingsFolder = "Assets/Resources/PlayerKit";
        internal const string SettingsPath   = SettingsFolder + "/PlayerKitSettings.asset";
        internal const string GuideUrl       = "https://github.com/kuntal-gupta/playerkit/blob/main/Documentation~/SetupGuide.md";
        private const string DashboardUrl    = "https://cloud.unity.com/";

        private PlayerKitSettings _settings;
        private SerializedObject _serialized;
        private Vector2 _scroll;

        [MenuItem("Tools/Player Kit/Setup Window", priority = 1)]
        public static void Open()
        {
            var window = GetWindow<PlayerKitWindow>("Player Kit");
            window.minSize = new Vector2(420, 520);
            window.Show();
        }

        [MenuItem("Tools/Player Kit/Select Settings", priority = 2)]
        public static void SelectSettings() => Selection.activeObject = LoadOrCreateSettings();

        [MenuItem("Tools/Player Kit/Delete Local Save (Editor)", priority = 20)]
        public static void DeleteLocalSave()
        {
            if (!EditorUtility.DisplayDialog("Player Kit",
                    "Delete the save file on this computer?\n\n" + LocalSaveFile.FilePath +
                    "\n\nThe cloud copy is not touched; it comes back at the next sign-in.", "Delete", "Cancel"))
                return;
            LocalSaveFile.Delete();
            Debug.Log("[PlayerKit] Deleted the local save at " + LocalSaveFile.FilePath);
        }

        private void OnEnable() => Bind(LoadSettings());

        private void OnFocus() => Bind(LoadSettings());

        private void OnInspectorUpdate()
        {
            if (KitPackageInstaller.IsBusy || Application.isPlaying) Repaint();
        }

        private void Bind(PlayerKitSettings settings)
        {
            _settings = settings;
            _serialized = settings != null ? new SerializedObject(settings) : null;
        }

        private void OnGUI()
        {
            DrawHeader();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            if (_settings == null)
            {
                EditorGUILayout.HelpBox("No Player Kit settings yet. Create them to start.", MessageType.Info);
                if (GUILayout.Button("Create Settings", GUILayout.Height(32))) Bind(LoadOrCreateSettings());
                KitPackageGUI.DrawPanel("Packages", KitPackages.All);
                EditorGUILayout.EndScrollView();
                return;
            }

            DrawCloudLink();
            GUILayout.Space(4);
            KitPackageGUI.DrawPanel("Packages", KitPackages.All);
            GUILayout.Space(4);
            DrawSettings();
            GUILayout.Space(4);
            DrawStatus();
            DrawTools();
            EditorGUILayout.EndScrollView();
        }

        private void DrawHeader()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("Player Kit — sign-in, cloud save, leaderboards", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Setup Guide", EditorStyles.toolbarButton)) Application.OpenURL(GuideUrl);
                if (GUILayout.Button("Unity Dashboard", EditorStyles.toolbarButton)) Application.OpenURL(DashboardUrl);
            }
        }

        // The project must be linked to a Unity Cloud project, or every call fails with a missing project ID.
        private static void DrawCloudLink()
        {
            var projectId = CloudProjectSettings.projectId;
            if (string.IsNullOrEmpty(projectId))
            {
                EditorGUILayout.HelpBox("This Unity project is not linked to a Unity Cloud project yet. " +
                                        "Link it in Project Settings > Services, then create leaderboards in the Unity Dashboard.",
                    MessageType.Warning);
                if (GUILayout.Button("Open Project Settings > Services")) SettingsService.OpenProjectSettings("Project/Services");
            }
            else
            {
                EditorGUILayout.HelpBox($"Linked to Unity Cloud project {CloudProjectSettings.projectName} ({projectId}).", MessageType.None);
            }
        }

        private void DrawSettings()
        {
            _serialized.Update();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("Sign-in", EditorStyles.boldLabel);
                Field("signInOnStart");
                Field("retrySignIn");
                Field("environmentName");
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("Cloud Save", EditorStyles.boldLabel);
                Field("cloudSaveEnabled");
                using (new EditorGUI.DisabledScope(!_settings.cloudSaveEnabled))
                {
                    Field("conflictRule");
                    if (_settings.conflictRule == ConflictRule.Custom)
                        EditorGUILayout.HelpBox("Set PlayerSave.ConflictResolver in code. Without it, Newest Wins is used.", MessageType.None);
                    Field("syncOnSignIn");
                    Field("uploadDelay");
                    Field("maxUploadWait");
                    Field("minSecondsBetweenUploads");
                    Field("uploadOnPause");
                }
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("Leaderboards", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("Create each leaderboard in the Unity Dashboard first, then add its ID here with a key for your code. " +
                                        "Set the order to match the dashboard.", MessageType.None);
                Field("leaderboards");
                Field("defaultTopCount");
                Field("defaultRange");
            }
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("Debug", EditorStyles.boldLabel);
                Field("verboseLogs");
            }
            if (_serialized.ApplyModifiedProperties())
            {
                EditorUtility.SetDirty(_settings);
                AssetDatabase.SaveAssetIfDirty(_settings);
            }

            foreach (var problem in _settings.Validate())
                EditorGUILayout.HelpBox(problem, MessageType.Warning);
        }

        private void Field(string name)
        {
            var property = _serialized.FindProperty(name);
            if (property != null) EditorGUILayout.PropertyField(property, true);
        }

        private static void DrawStatus()
        {
            if (!Application.isPlaying) return;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                GUILayout.Label("Play Mode", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Sign-in", PlayerAccount.State.ToString());
                EditorGUILayout.LabelField("Player ID", PlayerAccount.PlayerId ?? "—");
                EditorGUILayout.LabelField("Player name", PlayerAccount.PlayerName ?? "—");
                if (PlayerAccount.LastError != null) EditorGUILayout.HelpBox(PlayerAccount.LastError.ToString(), MessageType.Warning);
                EditorGUILayout.LabelField("Unsynced save changes", PlayerSave.HasUnsyncedChanges ? "Yes" : "No");
                EditorGUILayout.LabelField("Last cloud sync", PlayerSave.LastSyncTime?.ToLocalTime().ToString("T") ?? "—");
                EditorGUILayout.LabelField("Scores waiting", PlayerLeaderboards.PendingCount.ToString());
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Sign In")) PlayerAccount.SignIn();
                    if (GUILayout.Button("Sync Save")) PlayerSave.Sync();
                }
            }
        }

        private static void DrawTools()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Show Save File"))
                {
                    var path = LocalSaveFile.FilePath;
                    EditorUtility.RevealInFinder(File.Exists(path) ? path : Path.GetDirectoryName(path));
                }
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                    if (GUILayout.Button("Delete Local Save")) DeleteLocalSave();
            }
        }

        // ── Settings asset ─────────────────────────────────────────────────────
        private static PlayerKitSettings LoadSettings() =>
            AssetDatabase.LoadAssetAtPath<PlayerKitSettings>(SettingsPath) ??
            Resources.Load<PlayerKitSettings>(PlayerKitSettings.ResourcePath);

        internal static PlayerKitSettings LoadOrCreateSettings()
        {
            var existing = LoadSettings();
            if (existing != null) return existing;

            Directory.CreateDirectory(SettingsFolder);
            AssetDatabase.Refresh();
            var settings = CreateInstance<PlayerKitSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[PlayerKit] Created settings at " + SettingsPath);
            return settings;
        }
    }
}
