#if PLAYERKIT_UGUI
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace PlayerKit.UI
{
    /// <summary>
    /// A simple leaderboard list for uGUI. Build the panel in the editor: a row template with a
    /// <see cref="LeaderboardRowView"/>, a parent for the rows (with a Vertical Layout Group), and optionally a
    /// status label and refresh button. Assign them here. Rows are copies of the template, reused on each refresh.
    /// </summary>
    public class LeaderboardView : MonoBehaviour
    {
        public enum ListMode
        {
            /// <summary>The best scores.</summary>
            Top = 0,
            /// <summary>The scores around the player.</summary>
            AroundPlayer = 1,
            /// <summary>The best scores plus the player's own row when it is not among them.</summary>
            TopAndPlayer = 2,
        }

        [Header("Leaderboard")]
        [Tooltip("A key from the Player Kit settings, or a leaderboard ID from the Unity Dashboard.")]
        [SerializeField] private string leaderboardKey = "";
        [SerializeField] private ListMode mode = ListMode.TopAndPlayer;
        [Tooltip("Rows for Top and TopAndPlayer; rows above and below the player for AroundPlayer.")]
        [Min(1)] [SerializeField] private int count = 10;
        [SerializeField] private bool refreshOnEnable = true;

        [Header("Parts")]
        [Tooltip("The row template. Keep it inactive under Row Parent, or use a prefab.")]
        [SerializeField] private LeaderboardRowView rowTemplate;
        [SerializeField] private RectTransform rowParent;
        [Tooltip("Shows Loading, empty and error messages. Optional.")]
        [SerializeField] private Graphic statusLabel;
        [Tooltip("Optional.")]
        [SerializeField] private Button refreshButton;

        [Header("Text")]
        [SerializeField] private string loadingText   = "Loading…";
        [SerializeField] private string emptyText     = "No scores yet. Be the first!";
        [SerializeField] private string notSignedInText = "Signing in…";
        [SerializeField] private string offlineText   = "Can't reach the leaderboard. Check your connection.";
        [SerializeField] private string errorText     = "The leaderboard isn't available right now.";
        [SerializeField] private string unnamedText   = "Player";

        private readonly List<LeaderboardRowView> _rows = new List<LeaderboardRowView>();
        private int _requestId;
        private bool _waitingForSignIn;

        /// <summary>The last page shown, or null.</summary>
        public LeaderboardPage CurrentPage { get; private set; }

        public string LeaderboardKey
        {
            get => leaderboardKey;
            set { leaderboardKey = value; if (isActiveAndEnabled) Refresh(); }
        }

        private void Awake()
        {
            if (rowTemplate == null) PlayerKitSettings.Error($"{name}: LeaderboardView.rowTemplate is not assigned.");
            if (rowParent == null)   PlayerKitSettings.Error($"{name}: LeaderboardView.rowParent is not assigned.");
            if (string.IsNullOrWhiteSpace(leaderboardKey)) PlayerKitSettings.Error($"{name}: LeaderboardView.leaderboardKey is empty.");
            if (rowTemplate != null && rowTemplate.transform.parent == rowParent) rowTemplate.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (refreshButton != null) refreshButton.onClick.AddListener(Refresh);
            PlayerAccount.SignedIn += OnSignedIn;
            if (refreshOnEnable) Refresh();
        }

        private void OnDisable()
        {
            if (refreshButton != null) refreshButton.onClick.RemoveListener(Refresh);
            PlayerAccount.SignedIn -= OnSignedIn;
            _requestId++; // ignore answers that arrive while hidden
        }

        private void OnSignedIn()
        {
            if (_waitingForSignIn) Refresh();
        }

        /// <summary>Loads the leaderboard again and redraws the rows.</summary>
        public void Refresh() => _ = RefreshAsync();

        public async Task RefreshAsync()
        {
            var id = ++_requestId;
            _waitingForSignIn = false;
            SetStatus(loadingText);
            if (refreshButton != null) refreshButton.interactable = false;

            PlayerResult<LeaderboardPage> result;
            switch (mode)
            {
                case ListMode.AroundPlayer:
                    result = await PlayerLeaderboards.GetScoresAroundPlayerAsync(leaderboardKey, count);
                    // No score yet: show the top instead.
                    if (!result.Success && result.Error == PlayerError.NotFound)
                        result = await PlayerLeaderboards.GetTopScoresAsync(leaderboardKey, count * 2 + 1);
                    break;
                case ListMode.TopAndPlayer:
                    result = await PlayerLeaderboards.GetTopWithPlayerAsync(leaderboardKey, count);
                    break;
                default:
                    result = await PlayerLeaderboards.GetTopScoresAsync(leaderboardKey, count);
                    break;
            }

            if (this == null || id != _requestId) return; // destroyed, hidden or a newer refresh started
            if (refreshButton != null) refreshButton.interactable = true;
            Show(result);
        }

        private void Show(PlayerResult<LeaderboardPage> result)
        {
            if (!result.Success)
            {
                HideRows(0);
                _waitingForSignIn = result.Error == PlayerError.NotSignedIn;
                SetStatus(result.Error == PlayerError.NotSignedIn ? notSignedInText
                    : result.Error == PlayerError.Offline ? offlineText : errorText);
                return;
            }

            CurrentPage = result.Value;
            var entries = CurrentPage.Entries;
            if (entries.Count == 0)
            {
                HideRows(0);
                SetStatus(emptyText);
                return;
            }

            SetStatus("");
            var format = PlayerKitSettings.Instance.GetLeaderboard(leaderboardKey)?.format ?? ScoreFormat.Integer;
            for (var i = 0; i < entries.Count; i++)
            {
                var row = GetRow(i);
                if (row == null) break;
                var gap = i > 0 && entries[i].Rank > entries[i - 1].Rank + 1;
                row.Bind(entries[i], ScoreFormatter.Format(entries[i].Score, format), unnamedText, gap);
            }
            HideRows(entries.Count);
        }

        private LeaderboardRowView GetRow(int index)
        {
            while (_rows.Count <= index)
            {
                if (rowTemplate == null || rowParent == null) return null;
                var row = Instantiate(rowTemplate, rowParent);
                row.name = rowTemplate.name + " " + (_rows.Count + 1);
                _rows.Add(row);
            }
            var view = _rows[index];
            view.gameObject.SetActive(true);
            return view;
        }

        private void HideRows(int from)
        {
            for (var i = from; i < _rows.Count; i++)
                if (_rows[i] != null) _rows[i].gameObject.SetActive(false);
        }

        private void SetStatus(string text)
        {
            if (statusLabel == null) return;
            KitText.Set(statusLabel, text);
            statusLabel.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }
    }
}
#endif
