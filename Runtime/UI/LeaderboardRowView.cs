#if PLAYERKIT_UGUI
using UnityEngine;
using UnityEngine.UI;

namespace PlayerKit.UI
{
    /// <summary>
    /// One row of a <see cref="LeaderboardView"/>. Put it on the row template and assign its labels in the Inspector.
    /// Labels can be legacy Text or TextMeshPro.
    /// </summary>
    public class LeaderboardRowView : MonoBehaviour
    {
        [SerializeField] private Graphic positionLabel;
        [SerializeField] private Graphic nameLabel;
        [SerializeField] private Graphic scoreLabel;
        [Tooltip("Shown only on the signed-in player's own row. Optional.")]
        [SerializeField] private GameObject currentPlayerHighlight;
        [Tooltip("Shown on the player's row when it follows the top list with a gap. Optional.")]
        [SerializeField] private GameObject gapAbove;

        private void Awake()
        {
            if (positionLabel == null) PlayerKitSettings.Error($"{name}: LeaderboardRowView.positionLabel is not assigned.");
            if (nameLabel == null)     PlayerKitSettings.Error($"{name}: LeaderboardRowView.nameLabel is not assigned.");
            if (scoreLabel == null)    PlayerKitSettings.Error($"{name}: LeaderboardRowView.scoreLabel is not assigned.");
        }

        /// <summary>Fills the row. Override to show more (avatars, tiers).</summary>
        public virtual void Bind(LeaderboardEntryData entry, string scoreText, string unnamedText, bool gap)
        {
            KitText.Set(positionLabel, entry.Position.ToString());
            KitText.Set(nameLabel, string.IsNullOrEmpty(entry.DisplayName) ? unnamedText : entry.DisplayName);
            KitText.Set(scoreLabel, scoreText);
            if (currentPlayerHighlight != null) currentPlayerHighlight.SetActive(entry.IsCurrentPlayer);
            if (gapAbove != null) gapAbove.SetActive(gap);
        }
    }

    /// <summary>Sets text on a legacy Text or a TextMeshPro label, so views work with either.</summary>
    internal static class KitText
    {
        public static void Set(Graphic graphic, string text)
        {
            if (graphic == null) return;
            if (graphic is Text legacy) { legacy.text = text; return; }
#if PLAYERKIT_TMP
            if (graphic is TMPro.TMP_Text tmp) { tmp.text = text; return; }
#endif
        }
    }
}
#endif
