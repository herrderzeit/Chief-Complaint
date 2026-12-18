using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using ChiefComplaint.Board;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.ResearchDevelopment;
using ChiefComplaint.UI;
using ChiefComplaint.Utils;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// Controls the Game Over full-screen overlay. Activated by <see cref="GameManager.TriggerGameOver"/>
    /// when the player's Reputation reaches zero or below (bankruptcy) or the hospital fails an Accreditation
    /// Inspection (the failed checks are listed under the title), and by <see cref="GameManager.TriggerVictory"/>.
    /// On activation: pauses the game via <c>Time.timeScale = 0</c> and fades the overlay in.
    /// The Restart button reloads the active scene for a fresh run.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    public class GameOverScreen : MonoBehaviour
    {
        [Header("Stats Display")]
        /// <summary>Text label used to display the total number of patients cured this run.</summary>
        public TextMeshProUGUI patientsCuredText;
        /// <summary>The large heading; set to a win or loss message when the screen is shown.</summary>
        public TextMeshProUGUI titleText;

        [Header("Buttons")]
        public Button restartButton;

        [Header("Fade Settings")]
        [Tooltip("Duration in seconds for the overlay to fade from transparent to fully opaque.")]
        public float fadeDuration = 1.2f;

        private CanvasGroup canvasGroup;

        // Titles longer than this many characters drop to the smaller size so they fit the 1400 px title box.
        private const int LongTitleLength = 14;
        private const float LongTitleSize = 96f;
        private const string FailedColour = "#FF8A80";
        private const string LimitColour = "#C9D3DE";

        // The run stats move down this far while the failure reason is shown, so the two never overlap.
        private const float ReasonStatsOffset = 60f;

        private float titleFontSize;
        private Vector2 statsPosition;
        private TextMeshProUGUI reasonText;
        private static readonly System.Text.StringBuilder reasonBuilder = new System.Text.StringBuilder(256);

        private void Awake()
        {
            canvasGroup = GetComponent<CanvasGroup>();
            if (titleText != null) titleFontSize = titleText.fontSize;
            if (patientsCuredText != null) statsPosition = patientsCuredText.rectTransform.anchoredPosition;

            // Ensure the overlay starts fully hidden and non-interactive.
            canvasGroup.alpha = 0f;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;

            if (restartButton != null)
                restartButton.onClick.AddListener(OnRestartClicked);
        }

        // -------------------------------------------------------------------------
        // Activation
        // -------------------------------------------------------------------------

        /// <summary>
        /// Displays the Game Over screen: populates stats, pauses the game, and
        /// fades the overlay in. Call this from <see cref="GameManager.TriggerGameOver"/>.
        /// </summary>
        public void Show(bool victory = false)
        {
            GameManager game = GameManager.Instance;
            AccreditationTracker accreditation = game != null ? game.Accreditation : null;
            // TriggerVictory doesn't set LastGameOverReason, so only read it for a loss.
            InspectionResult failed = !victory && game != null && game.LastGameOverReason == GameOverReason.FailedAccreditation
                ? accreditation?.LastResult : null;
            if (failed != null && failed.Passed) failed = null;

            string title = victory
                ? (accreditation != null ? "FULLY ACCREDITED" : "YOU SURVIVED!")
                : (failed != null ? "ACCREDITATION FAILED" : "GAME OVER");
            if (titleText != null)
            {
                if (titleFontSize <= 0f) titleFontSize = titleText.fontSize;
                titleText.fontSize = title.Length > LongTitleLength ? Mathf.Min(titleFontSize, LongTitleSize) : titleFontSize;
                titleText.text = title;
            }

            ShowReason(failed);

            // Populate the patients-cured stat from the PatientDeckManager.
            if (patientsCuredText != null && PatientDeckManager.Instance != null)
            {
                var pdm = PatientDeckManager.Instance;
                int total = pdm.patientsCured;
                string phase = pdm.GetEscalationPhase();

                patientsCuredText.text = $"Escalation Reached: <color=#ffaaaa>{phase}</color>\n\n" +
                                         $"Total Patients Cured: {total}\n" +
                                         $"  • Walk-Ins: {pdm.walkInsCured}\n" +
                                         $"  • Ambulances: {pdm.ambulancesCured}\n" +
                                         $"  • Trauma Flights: {pdm.traumaFlightsCured}";
            }

            // Freeze the game world.
            Time.timeScale = 0f;

            // Fade the overlay in using unscaled time so it works while paused.
            StartCoroutine(FadeIn());
        }

        /// <summary>
        /// Under the title, which inspection failed and each failed check with its value against the limit,
        /// e.g. "Reputation 5 (at least 8)". Hidden for every other ending.
        /// </summary>
        private void ShowReason(InspectionResult failed)
        {
            if (patientsCuredText != null)
                patientsCuredText.rectTransform.anchoredPosition = statsPosition - new Vector2(0f, failed != null ? ReasonStatsOffset : 0f);

            if (failed == null)
            {
                if (reasonText != null) reasonText.gameObject.SetActive(false);
                return;
            }

            if (reasonText == null) BuildReasonText();

            reasonBuilder.Clear();
            reasonBuilder.Append("Inspection ").Append(failed.Number).Append(" (").Append(failed.Criteria.title)
                .Append(", end of Shift ").Append(failed.Shift).Append(") failed on:\n");
            var checks = failed.FailedChecks;
            for (int i = 0; i < checks.Count; i++)
            {
                InspectionCheck check = checks[i];
                if (i > 0) reasonBuilder.Append("     ");
                reasonBuilder.Append("<color=").Append(FailedColour).Append("><b>").Append(AccreditationPanel.CheckLabel(check))
                    .Append(' ').Append(failed.Snapshot.ValueOf(check)).Append("</b></color><color=").Append(LimitColour).Append("> (")
                    .Append(AccreditationTracker.IsMaximum(check) ? "at most " : "at least ")
                    .Append(AccreditationTracker.LimitOf(check, failed.Criteria)).Append(")</color>");
            }
            reasonText.text = reasonBuilder.ToString();
            reasonText.gameObject.SetActive(true);
        }

        private void BuildReasonText()
        {
            // Runtime-built so the scene needn't change: a band between the title and the run stats.
            reasonText = RuntimeUIBuilder.MakeText(transform, "AccreditationReason", 28, Vector2.zero, new Vector2(1400f, 90f));
            reasonText.textWrappingMode = TextWrappingModes.Normal;
            reasonText.lineSpacing = 8f;
            if (patientsCuredText != null) reasonText.font = patientsCuredText.font;
            RectTransform rt = reasonText.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -360f);
        }

        // -------------------------------------------------------------------------
        // Animation
        // -------------------------------------------------------------------------

        /// <summary>
        /// Coroutine that smoothly fades the overlay's <see cref="CanvasGroup"/> alpha
        /// from 0 to 1 over <see cref="fadeDuration"/> seconds using unscaled delta time.
        /// Enables button interaction once fully opaque.
        /// </summary>
        private IEnumerator FadeIn()
        {
            float elapsed = 0f;
            canvasGroup.blocksRaycasts = true;

            while (elapsed < fadeDuration)
            {
                // Use unscaledDeltaTime so the fade works even while Time.timeScale == 0.
                elapsed += Time.unscaledDeltaTime;
                canvasGroup.alpha = Mathf.Clamp01(elapsed / fadeDuration);
                yield return null;
            }

            canvasGroup.alpha = 1f;
            canvasGroup.interactable = true;
        }

        // -------------------------------------------------------------------------
        // Actions
        // -------------------------------------------------------------------------

        /// <summary>
        /// Restores normal time scale and reloads the active scene to begin a fresh run.
        /// </summary>
        private void OnRestartClicked()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

}
