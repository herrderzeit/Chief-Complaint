using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using ChiefComplaint.Core;
using ChiefComplaint.Utils;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// The always-visible Accreditation Inspection checklist: a slim strip under the HUD bar, over the Triage Area
    /// banner, showing the next inspection (number, title and the shift whose end holds it) and its five checks, each
    /// with the live value against the limit and an OK / FAIL marker. Refreshes on
    /// <see cref="GameManager.OnInspectionProgressChanged"/>, hides when the run has no Accreditation Rules, once every
    /// inspection has been held and on the game over screen, and fades while the camera zoom is held.
    /// Purely visual: no raycast targets and no GraphicRaycaster, so it never takes a click from the board.
    /// Builds itself at runtime and bootstraps on every scene load, so no scene edits are needed.
    /// </summary>
    // Statics are reset by ResetStatics.
    [NoAutoStaticsCleanup]
    public class AccreditationPanel : MonoBehaviour
    {
        // Above Main_Canvas (50) so the strip stays readable over the R&D panel's top margin (the Tier 2+ check is
        // what the player buys for there); it hides on GameOver, so the game over screen is never covered. Below
        // IntakeSlip (450), the shift report (470) and every modal prompt.
        private const int SortingOrder = 60;

        // 1920x1080 reference. The HUD bar is the top 50 px; the Triage Area frame spans x 405..1515 and its banner
        // sits at y 80..140 from the top, above the triage cards (from y 144), so the strip covers only the banner.
        private const float StripTop = 54f;
        private const float StripHeight = 86f;
        private const float HeaderWidth = 230f;
        private const float ChipWidth = 170f;
        private const float ChipGap = 4f;
        private const float Padding = 6f;
        private const float StripWidth = HeaderWidth + 5f * (ChipWidth + ChipGap) + Padding;

        private const float ZoomedAlpha = 0.15f;
        private const float FadeSpeed = 10f;

        private static readonly Color StripColour = new Color(0.06f, 0.08f, 0.12f, 1f); // opaque: the banner art behind is bright
        private static readonly Color HeadingColour = new Color(1f, 0.72f, 0.2f, 1f);
        private static readonly Color TextColour = new Color(0.95f, 0.96f, 0.98f, 1f);
        private static readonly Color MutedText = new Color(0.72f, 0.76f, 0.84f, 1f);
        private static readonly Color MetColour = new Color(0.45f, 0.92f, 0.55f, 1f);
        private static readonly Color UnmetColour = new Color(1f, 0.42f, 0.36f, 1f);
        private static readonly Color MetChip = new Color(0.25f, 0.75f, 0.35f, 0.16f);
        private static readonly Color UnmetChip = new Color(0.9f, 0.25f, 0.2f, 0.2f);

        private const string MetLabel = "OK";
        private const string UnmetLabel = "FAIL";
        private const string AtLeastFormat = "{0} / at least {1}";
        private const string AtMostFormat = "{0} / at most {1}";
        private const string HeaderFormat = "INSPECTION {0} OF {1}";

        private static AccreditationPanel instance;

        private sealed class Chip
        {
            public Image Background, Bar;
            public TextMeshProUGUI Label, Status, Value;
            // Last values shown, so the frequent progress events (every draw) only touch TMP when something changed.
            public int LastValue, LastLimit = -1;
            public bool Met, Shown;
        }

        private readonly Chip[] chips = new Chip[5];

        private GameManager subscribedManager;
        private CanvasGroup group;
        private GameObject strip;
        private TextMeshProUGUI headingText, titleText, whenText;
        private TMP_FontAsset font;

        private int shownNumber = -1;
        private int shownShift = -1;
        private bool shownThisShift;
        private bool visible;

        /// <summary><c>true</c> while the checklist strip is on screen (for tests and the tutorial).</summary>
        public static bool IsVisible => instance != null && instance.visible;

        // -------------------------------------------------------------------------
        // Bootstrap
        // -------------------------------------------------------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            // sceneLoaded covers both the first load and the restart after a game over (scene reload).
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (instance != null || GameManager.Instance == null) return;
            var go = new GameObject("AccreditationPanel");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<AccreditationPanel>();
        }

        // -------------------------------------------------------------------------
        // Lifecycle
        // -------------------------------------------------------------------------

        private void Awake()
        {
            instance = this;
            Build();
        }

        private void OnEnable()
        {
            subscribedManager = GameManager.Instance;
            if (subscribedManager == null) return;
            subscribedManager.OnInspectionProgressChanged += Refresh;
            subscribedManager.OnInspectionResolved += HandleInspectionResolved;
            subscribedManager.OnPhaseChanged += HandlePhaseChanged;
        }

        private void Start()
        {
            // Progress events may have fired before this existed, and without rules they never fire at all.
            Refresh();
        }

        private void OnDisable()
        {
            if (subscribedManager != null)
            {
                subscribedManager.OnInspectionProgressChanged -= Refresh;
                subscribedManager.OnInspectionResolved -= HandleInspectionResolved;
                subscribedManager.OnPhaseChanged -= HandlePhaseChanged;
            }
            subscribedManager = null;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private void Update()
        {
            if (!visible) return;
            // Holding Zoom looks closely at the board: fade the strip so it doesn't hide what's being inspected.
            float target = GameInput.Zoom.IsPressed() ? ZoomedAlpha : 1f;
            if (!Mathf.Approximately(group.alpha, target))
                group.alpha = Mathf.MoveTowards(group.alpha, target, FadeSpeed * Time.unscaledDeltaTime);
        }

        // -------------------------------------------------------------------------
        // Events
        // -------------------------------------------------------------------------

        private void HandleInspectionResolved(InspectionResult result) => Refresh();

        private void HandlePhaseChanged(GamePhase phase) => Refresh();

        /// <summary>Shows the next inspection and the live state of its checks, or hides the strip when there is none.</summary>
        private void Refresh()
        {
            GameManager game = subscribedManager != null ? subscribedManager : GameManager.Instance;
            AccreditationTracker tracker = game != null ? game.Accreditation : null;
            int number = tracker != null ? game.NextInspectionNumber : 0;
            InspectionCriteria criteria = number > 0 ? tracker.Rules.CriteriaFor(number) : null;

            bool show = criteria != null && game.CurrentPhase != GamePhase.GameOver;
            SetVisible(show);
            if (!show) return;

            AccreditationRulesSO rules = tracker.Rules;
            int shift = rules.ShiftOf(number);
            bool thisShift = shift == game.CurrentShift;
            if (number != shownNumber || shift != shownShift || thisShift != shownThisShift)
            {
                shownNumber = number;
                shownShift = shift;
                shownThisShift = thisShift;
                headingText.SetText(HeaderFormat, (float)number, (float)rules.InspectionCount);
                // Rare (once per shift at most), so plain concatenation is fine here.
                titleText.text = criteria.title;
                whenText.text = thisShift ? "<color=#FFB833>End of THIS shift</color>" : "End of Shift " + shift;
            }

            InspectionSnapshot snapshot = game.CurrentInspectionSnapshot();
            InspectionCheck[] checks = AccreditationTracker.AllChecks;
            for (int i = 0; i < chips.Length && i < checks.Length; i++)
                Apply(chips[i], checks[i], criteria, snapshot);
        }

        private static void Apply(Chip chip, InspectionCheck check, InspectionCriteria criteria, in InspectionSnapshot snapshot)
        {
            int value = snapshot.ValueOf(check);
            int limit = AccreditationTracker.LimitOf(check, criteria);
            bool met = AccreditationTracker.IsMet(check, criteria, snapshot);
            if (chip.Shown && chip.LastValue == value && chip.LastLimit == limit && chip.Met == met) return;

            chip.Shown = true;
            chip.LastValue = value;
            chip.LastLimit = limit;
            chip.Met = met;
            chip.Value.SetText(AccreditationTracker.IsMaximum(check) ? AtMostFormat : AtLeastFormat, (float)value, (float)limit);
            chip.Status.text = met ? MetLabel : UnmetLabel;
            chip.Status.color = met ? MetColour : UnmetColour;
            chip.Bar.color = met ? MetColour : UnmetColour;
            chip.Background.color = met ? MetChip : UnmetChip;
        }

        private void SetVisible(bool show)
        {
            if (visible == show) return;
            visible = show;
            strip.SetActive(show);
            if (show) group.alpha = 1f;
        }

        /// <summary>Short display name of a check (also used by the shift report and the game over screen).</summary>
        public static string CheckLabel(InspectionCheck check) => check switch
        {
            InspectionCheck.Reputation => "Reputation",
            InspectionCheck.CodeBlue => "Code Blue",
            InspectionCheck.UpgradedCards => "Tier 2+ Cards",
            InspectionCheck.Cures => "Cures",
            _ => "Deaths"
        };

        // -------------------------------------------------------------------------
        // Build
        // -------------------------------------------------------------------------

        private void Build()
        {
            // A plain overlay canvas with no GraphicRaycaster: nothing here can ever be clicked.
            var canvasGO = new GameObject("AccreditationCanvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0f; // as Main_Canvas, so the strip lines up with the HUD bar

            // Match the HUD's font (ShareTechMono) when the HUD is present; otherwise TMP's default.
            MainHUD hud = Object.FindAnyObjectByType<MainHUD>(FindObjectsInactive.Include);
            font = hud != null && hud.shiftText != null ? hud.shiftText.font : null;

            strip = new GameObject("InspectionStrip", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            strip.transform.SetParent(canvasGO.transform, false);
            var rt = (RectTransform)strip.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -StripTop);
            rt.sizeDelta = new Vector2(StripWidth, StripHeight);
            var background = strip.GetComponent<Image>();
            background.color = StripColour;
            background.raycastTarget = false;
            group = strip.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            float left = -StripWidth * 0.5f + Padding;
            float headerX = left + HeaderWidth * 0.5f - 2f; // labels are centre-anchored
            // Three lines: "INSPECTION 1 OF 4", the title, and when it is held.
            headingText = MakeLabel(rt, "Heading", 15, new Vector2(headerX, 24f), new Vector2(HeaderWidth - 12f, 24f),
                FontStyles.Bold, HeadingColour, TextAlignmentOptions.MidlineLeft);
            headingText.characterSpacing = 3f;
            titleText = MakeLabel(rt, "Title", 16, new Vector2(headerX, 0f), new Vector2(HeaderWidth - 12f, 24f),
                FontStyles.Bold, TextColour, TextAlignmentOptions.MidlineLeft);
            whenText = MakeLabel(rt, "When", 15, new Vector2(headerX, -24f), new Vector2(HeaderWidth - 12f, 24f),
                FontStyles.Normal, MutedText, TextAlignmentOptions.MidlineLeft);

            float x = left + HeaderWidth;
            InspectionCheck[] checks = AccreditationTracker.AllChecks;
            for (int i = 0; i < chips.Length; i++)
            {
                chips[i] = MakeChip(rt, checks[i], x);
                x += ChipWidth + ChipGap;
            }

            visible = true;
            SetVisible(false);
        }

        private Chip MakeChip(RectTransform parent, InspectionCheck check, float left)
        {
            const float height = StripHeight - 2f * Padding;
            var go = new GameObject("Check_" + check, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(left, 0f);
            rt.sizeDelta = new Vector2(ChipWidth, height);
            var background = go.GetComponent<Image>();
            background.raycastTarget = false;

            // A coloured edge as well as the word, so the state reads at a glance and without colour.
            var barGO = new GameObject("Marker", typeof(RectTransform), typeof(Image));
            barGO.transform.SetParent(rt, false);
            var bar = (RectTransform)barGO.transform;
            bar.anchorMin = new Vector2(0f, 0f);
            bar.anchorMax = new Vector2(0f, 1f);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.anchoredPosition = Vector2.zero;
            bar.sizeDelta = new Vector2(4f, 0f);
            var barImage = barGO.GetComponent<Image>();
            barImage.raycastTarget = false;

            const float inner = ChipWidth - 12f;
            // Child anchors are the chip's centre: shift the text block right of the 4 px marker.
            const float cx = 2f;
            var chip = new Chip
            {
                Background = background,
                Bar = barImage,
                Label = MakeLabel(rt, "Label", 14, new Vector2(0f, 16f), new Vector2(inner, 26f), FontStyles.Normal, MutedText, TextAlignmentOptions.MidlineLeft),
                Status = MakeLabel(rt, "Status", 14, new Vector2(0f, 16f), new Vector2(inner, 26f), FontStyles.Bold, MetColour, TextAlignmentOptions.MidlineRight),
                Value = MakeLabel(rt, "Value", 15, new Vector2(0f, -14f), new Vector2(inner, 28f), FontStyles.Bold, TextColour, TextAlignmentOptions.MidlineLeft),
            };
            foreach (TextMeshProUGUI t in new[] { chip.Label, chip.Status, chip.Value })
                t.rectTransform.anchoredPosition = new Vector2(cx, t.rectTransform.anchoredPosition.y);
            chip.Label.text = CheckLabel(check);
            return chip;
        }

        private TextMeshProUGUI MakeLabel(RectTransform parent, string name, float size, Vector2 pos, Vector2 dim,
            FontStyles style, Color colour, TextAlignmentOptions alignment)
        {
            var text = RuntimeUIBuilder.MakeText(parent, name, size, pos, dim, "", style, colour);
            if (font != null) text.font = font;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate;
            return text;
        }
    }
}
