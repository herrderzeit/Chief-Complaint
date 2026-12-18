using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Core;
using ChiefComplaint.Utils;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// The End Shift report: a centred modal over R&amp;D listing each patient discharged that shift, what
    /// they paid, the totals and the intake audit. Opens from <see cref="GameManager.OnShiftReportReady"/> and closes
    /// with Continue to R&amp;D, which then opens R&amp;D panel (it waits behind the report). Builds itself at runtime and bootstraps on every
    /// scene load, so no scene edits are needed.
    /// </summary>
    // Statics are reset by ResetStatics; the audit StringBuilder is cleared before each use.
    [NoAutoStaticsCleanup]
    public class ShiftReportDialog : MonoBehaviour
    {
        // Above Main_Canvas (50, which holds R&D) and IntakeSlip (450), below PatientPicker (480),
        // ChoicePrompt (500, including the Escape quit prompt) and TutorialDialog (510).
        private const int SortingOrder = 470;

        private const float BoxWidth = 780f;
        private const float RowWidth = 720f;
        private const float RowHeight = 66f;
        private const float RowGap = 6f;
        private const int MaxVisibleRows = 5;

        private const float TopPadding = 24f;
        private const float TitleHeight = 46f;
        private const float SectionGap = 14f;
        private const float TotalsHeight = 34f;
        private const float AuditHeight = 28f;
        private const float ButtonHeight = 54f;
        private const float BottomPadding = 24f;

        // Dark board palette (RuntimeUIBuilder.BoxColour behind), light text for contrast.
        private static readonly Color TextColour = new Color(0.95f, 0.96f, 0.98f, 1f);
        private static readonly Color MutedText = new Color(0.72f, 0.76f, 0.84f, 1f);
        private static readonly Color RowColour = new Color(1f, 1f, 1f, 0.06f);
        private static readonly Color GoodColour = new Color(0.5f, 0.88f, 0.56f, 1f);
        private static readonly Color WarnColour = new Color(1f, 0.62f, 0.25f, 1f);
        private static readonly Color DividerColour = new Color(1f, 1f, 1f, 0.15f);

        /// <summary>Seconds the report takes to fade in once the clock-off animation has finished.</summary>
        private const float FadeInSeconds = 0.2f;

        private const string NoDischarges = "No patients were discharged this shift.";
        private const string FastNote = "Fast stabilisation +1";
        private const string BarelyNote = "Barely stable -1"; // ASCII hyphen: the default TMP font may lack U+2212.
        private const string RejectedNote = "Claim rejected: no valid health cover";

        private static ShiftReportDialog instance;

        /// <summary><c>true</c> while the report is on screen.</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Raised when the dialog appears, so audio can sync to it.</summary>
        public static event System.Action OnShown;

        /// <summary>Raised when the player dismisses the dialog.</summary>
        public static event System.Action OnClosed;

        private sealed class Row
        {
            public GameObject Root;
            public TextMeshProUGUI Name, Complaint, Arrival, Rewards, Note;
        }

        private readonly List<Row> rows = new List<Row>(8);

        private GameManager subscribedManager;

        private GameObject backdrop;
        private CanvasGroup backdropGroup;
        // While the On Shift cards fly to the discard pile the report is open (R&D waits) but not yet visible.
        private float revealAt;
        private bool revealing;
        private RectTransform box, viewport, content, divider;
        private ScrollRect scrollRect;
        private TextMeshProUGUI titleText, emptyText, totalsText, auditText, inspectionText;
        private Button continueButton;

        // -------------------------------------------------------------------------
        // Bootstrap
        // -------------------------------------------------------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            IsOpen = false;
            OnShown = null;
            OnClosed = null;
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
            Create(scene);
        }

        private static void Create(Scene scene)
        {
            var go = new GameObject("ShiftReportDialog");
            if (scene.IsValid()) SceneManager.MoveGameObjectToScene(go, scene);
            var dialog = go.AddComponent<ShiftReportDialog>();
            // Outside play mode Awake doesn't run on AddComponent, so build here (tests and editor scripts).
            if (instance == null) dialog.Awake();
        }

        /// <summary>
        /// Shows <paramref name="report"/> (copied immediately; the instance may be reused). Builds the dialog if it
        /// doesn't exist yet, so tests and editor scripts can call it directly. Does nothing when the report is empty.
        /// </summary>
        public static void Show(ShiftReport report)
        {
            if (report == null || !report.HasContent) return;
            if (instance == null) Create(SceneManager.GetActiveScene());
            instance.Open(report);
        }

        /// <summary>Closes the dialog if it is open and lets the waiting R&amp;D panel open (as Continue to R&amp;D does).</summary>
        public static void Hide()
        {
            // Same as Continue: R&D waits behind the report, so closing it must never leave the player stuck.
            if (instance != null && IsOpen) instance.ContinueToResearchDevelopment();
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
            subscribedManager.OnShiftReportReady += HandleReportReady;
            subscribedManager.OnPhaseChanged += HandlePhaseChanged;
        }

        private void OnDisable()
        {
            if (subscribedManager != null)
            {
                subscribedManager.OnShiftReportReady -= HandleReportReady;
                subscribedManager.OnPhaseChanged -= HandlePhaseChanged;
            }
            subscribedManager = null;
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            IsOpen = false;
        }

        // -------------------------------------------------------------------------
        // Events
        // -------------------------------------------------------------------------

        private void HandleReportReady(ShiftReport report)
        {
            if (subscribedManager != null && subscribedManager.CurrentPhase != GamePhase.ResearchDevelopment) return;
            if (report == null || !report.HasContent) return;
            Open(report);
        }

        private void HandlePhaseChanged(GamePhase phase)
        {
            // e.g. a game over or the next shift starting while the report is still up.
            if (phase != GamePhase.ResearchDevelopment) Close();
        }

        // -------------------------------------------------------------------------
        // Open / close
        // -------------------------------------------------------------------------

        private void Open(ShiftReport report)
        {
            titleText.text = "Shift " + report.Shift + " Report";

            var discharges = report.Discharges;
            int count = discharges.Count;
            for (int i = 0; i < count; i++) Fill(GetRow(i), discharges[i]);
            for (int i = count; i < rows.Count; i++) rows[i].Root.SetActive(false);
            emptyText.gameObject.SetActive(count == 0);

            // Net Reputation for the shift: cures minus genuine patients turned away.
            int netReputation = report.TotalReputation - report.ReferralReputationLost;
            totalsText.text = "Total:  " + Signed(netReputation) + " Rep   " + Signed(report.TotalFunding) + " Funding";

            bool audit = report.AuditRedTape > 0 || report.Referrals.Count > 0;
            auditText.gameObject.SetActive(audit);
            if (audit) auditText.text = IntakeText(report);

            InspectionResult inspection = report.Inspection;
            inspectionText.gameObject.SetActive(inspection != null);
            if (inspection != null) inspectionText.text = InspectionText(inspection);

            Layout(count, audit, inspection != null);
            scrollRect.verticalNormalizedPosition = 1f;

            backdrop.SetActive(true);
            IsOpen = true;

            // Enter is UI Submit: never leave a button (ours or R&D's) selected, or a key press would click it.
            ClearSelection();

            // Open at once (so GameManager holds R&D back) but appear only after the On Shift cards have clocked off.
            // EditMode has no frames to wait for, so it appears straight away there.
            float delay = Application.isPlaying ? OnShiftRow.ClockOffSeconds : 0f;
            if (delay > 0f)
            {
                SetVisible(0f, false);
                revealAt = Time.unscaledTime + delay;
                revealing = true;
            }
            else
            {
                Reveal(Application.isPlaying);
            }
        }

        private void Update()
        {
            if (!revealing || !IsOpen) return;
            float t = (Time.unscaledTime - revealAt) / FadeInSeconds;
            if (t < 0f) return;
            // First visible frame after the clock-off wait: the audio hook.
            if (backdropGroup.alpha == 0f) OnShown?.Invoke();
            if (t >= 1f)
            {
                revealing = false;
                SetVisible(1f, true);
                return;
            }
            // Fading: visible, but Continue only works once it is fully shown.
            SetVisible(Mathf.Max(t, 0.01f), false);
        }

        /// <summary>Starts showing the report: a short fade in play mode, at once otherwise.</summary>
        private void Reveal(bool fade)
        {
            OnShown?.Invoke(); // the moment it starts to appear, so audio can sync to it
            if (fade)
            {
                SetVisible(0.01f, false);
                revealAt = Time.unscaledTime;
                revealing = true;
            }
            else
            {
                revealing = false;
                SetVisible(1f, true);
            }
        }

        /// <summary>Alpha and clickability of the whole report. It always blocks raycasts while open, even when hidden.</summary>
        private void SetVisible(float alpha, bool interactable)
        {
            backdropGroup.alpha = alpha;
            backdropGroup.interactable = interactable;
            backdropGroup.blocksRaycasts = true;
        }

        /// <summary>The Continue to R&amp;D button: closes the report, then R&amp;D (R&amp;D) panel opens.</summary>
        private void ContinueToResearchDevelopment()
        {
            Close();
            if (GameManager.Instance != null) GameManager.Instance.ContinueToResearchDevelopment();
        }

        private void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            revealing = false;
            backdrop.SetActive(false);
            SetVisible(1f, true);
            ClearSelection();
            OnClosed?.Invoke();
        }

        private static void ClearSelection()
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private static string Signed(int value) => value >= 0 ? "+" + value : value.ToString();

        private static string ArrivalLabel(EscalationType arrival) => arrival switch
        {
            EscalationType.Ambulance => "Ambulance",
            EscalationType.TraumaFlight => "Trauma Flight",
            _ => "Walk-In"
        };

        private void Fill(Row row, in DischargeRecord record)
        {
            row.Name.text = record.PatientName;
            row.Complaint.text = record.ChiefComplaint;
            row.Arrival.text = ArrivalLabel(record.Arrival);
            row.Rewards.text = Signed(record.ReputationGained) + " Rep   " + Signed(record.FundingGained) + " Funding";

            // A rejected claim matters most (it cost the Funding), so it wins over the stability note.
            string note = null;
            Color noteColour = MutedText;
            if (record.ClaimRejected) { note = RejectedNote; noteColour = WarnColour; }
            else if (record.Rating == DischargeRating.FastStabilisation) { note = FastNote; noteColour = GoodColour; }
            else if (record.Rating == DischargeRating.BarelyStable) { note = BarelyNote; noteColour = WarnColour; }

            row.Note.gameObject.SetActive(note != null);
            if (note != null)
            {
                row.Note.text = note;
                row.Note.color = noteColour;
            }
            row.Root.SetActive(true);
        }

        /// <summary>Sizes the list to its rows (scrolling past <see cref="MaxVisibleRows"/>) and stacks the sections below it.</summary>
        private void Layout(int rowCount, bool audit, bool inspection = false)
        {
            int shown = Mathf.Max(1, rowCount);
            float contentHeight = shown * RowHeight + (shown - 1) * RowGap;
            int visible = Mathf.Min(shown, MaxVisibleRows);
            // Show half of the next row when scrolling, so it is obvious there is more.
            float listHeight = visible * RowHeight + (visible - 1) * RowGap + (rowCount > MaxVisibleRows ? RowHeight * 0.5f : 0f);

            content.sizeDelta = new Vector2(0f, contentHeight);
            scrollRect.vertical = rowCount > MaxVisibleRows;

            float y = TopPadding + TitleHeight + SectionGap;

            if (inspection)
            {
                // The passed inspection leads the report: its heading plus one line per check.
                float inspectionHeight = inspectionText.GetPreferredValues(inspectionText.text, RowWidth, 0f).y + 8f;
                inspectionText.rectTransform.sizeDelta = new Vector2(RowWidth, inspectionHeight);
                inspectionText.rectTransform.anchoredPosition = new Vector2(0f, -y);
                y += inspectionHeight + SectionGap;
            }

            viewport.anchoredPosition = new Vector2(0f, -y);
            viewport.sizeDelta = new Vector2(RowWidth, listHeight);
            y += listHeight + SectionGap;

            divider.anchoredPosition = new Vector2(0f, -y);
            y += 2f + SectionGap * 0.5f;

            totalsText.rectTransform.anchoredPosition = new Vector2(0f, -y);
            y += TotalsHeight;

            if (audit)
            {
                // The audit lists one line per faulty admission, so its height follows the text.
                float auditHeight = Mathf.Max(AuditHeight, auditText.GetPreferredValues(auditText.text, RowWidth, 0f).y + 6f);
                auditText.rectTransform.sizeDelta = new Vector2(RowWidth, auditHeight);
                auditText.rectTransform.anchoredPosition = new Vector2(0f, -y);
                y += auditHeight;
            }

            y += SectionGap;
            continueButton.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -y);
            y += ButtonHeight + BottomPadding;

            box.sizeDelta = new Vector2(BoxWidth, y);
        }

        // -------------------------------------------------------------------------
        // Build
        // -------------------------------------------------------------------------

        private void Build()
        {
            var canvasGO = RuntimeUIBuilder.CreateOverlayCanvas(transform, "ShiftReportCanvas", SortingOrder);

            // Full-screen dim backdrop: its Image is a raycast target, so it swallows clicks meant for R&D.
            backdrop = RuntimeUIBuilder.CreateBackdrop(canvasGO.transform, 0.65f);
            backdropGroup = backdrop.AddComponent<CanvasGroup>();
            box = RuntimeUIBuilder.CreateBox(backdrop.transform, new Vector2(BoxWidth, 400f));

            titleText = RuntimeUIBuilder.MakeText(box, "Title", 32, Vector2.zero, new Vector2(BoxWidth - 40f, TitleHeight), "", FontStyles.Bold, TextColour);
            PinTop(titleText.rectTransform, TopPadding);

            inspectionText = RuntimeUIBuilder.MakeText(box, "Inspection", 18, Vector2.zero, new Vector2(RowWidth, 40f), "", FontStyles.Normal, TextColour);
            inspectionText.lineSpacing = 6f;
            PinTop(inspectionText.rectTransform, 0f);
            inspectionText.gameObject.SetActive(false);

            BuildList();

            emptyText = RuntimeUIBuilder.MakeText(content, "Empty", 18, Vector2.zero, new Vector2(RowWidth, RowHeight), NoDischarges, FontStyles.Italic, MutedText);
            PinTop(emptyText.rectTransform, 0f);

            var dividerGO = new GameObject("Divider", typeof(RectTransform), typeof(Image));
            dividerGO.transform.SetParent(box, false);
            divider = (RectTransform)dividerGO.transform;
            divider.sizeDelta = new Vector2(RowWidth, 2f);
            PinTop(divider, 0f);
            var dividerImage = dividerGO.GetComponent<Image>();
            dividerImage.color = DividerColour;
            dividerImage.raycastTarget = false;

            totalsText = RuntimeUIBuilder.MakeText(box, "Totals", 22, Vector2.zero, new Vector2(RowWidth, TotalsHeight), "", FontStyles.Bold, TextColour);
            PinTop(totalsText.rectTransform, 0f);

            auditText = RuntimeUIBuilder.MakeText(box, "Audit", 18, Vector2.zero, new Vector2(RowWidth, AuditHeight), "", FontStyles.Normal, WarnColour);
            auditText.lineSpacing = 14f; // the audit lists one finding per line; give them room to read
            auditText.margin = new Vector4(0f, 6f, 0f, 0f);
            PinTop(auditText.rectTransform, 0f);

            continueButton = RuntimeUIBuilder.MakeButton(box, "ContinueButton", Vector2.zero, new Vector2(280f, ButtonHeight), 22, out TextMeshProUGUI label);
            label.text = "Continue to R&D";
            continueButton.navigation = new Navigation { mode = Navigation.Mode.None };
            continueButton.onClick.AddListener(ContinueToResearchDevelopment);
            PinTop((RectTransform)continueButton.transform, 0f);

            backdrop.SetActive(false);
        }

        private void BuildList()
        {
            var scrollGO = new GameObject("RowsViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            scrollGO.transform.SetParent(box, false);
            viewport = (RectTransform)scrollGO.transform;
            PinTop(viewport, 0f);
            // Transparent but raycastable, so the mouse wheel and drags reach the ScrollRect.
            scrollGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);

            var contentGO = new GameObject("Content", typeof(RectTransform));
            contentGO.transform.SetParent(viewport, false);
            content = (RectTransform)contentGO.transform;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            scrollRect = scrollGO.GetComponent<ScrollRect>();
            scrollRect.viewport = viewport;
            scrollRect.content = content;
            scrollRect.horizontal = false;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 30f;
        }

        /// <summary>Returns pooled row <paramref name="index"/>, creating it the first time it is needed.</summary>
        private Row GetRow(int index)
        {
            while (rows.Count <= index) rows.Add(CreateRow(rows.Count));
            return rows[index];
        }

        private Row CreateRow(int index)
        {
            var go = new GameObject("Row_" + index, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(content, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(RowWidth, RowHeight);
            PinTop(rt, index * (RowHeight + RowGap));
            var image = go.GetComponent<Image>();
            image.color = RowColour;
            image.raycastTarget = false;

            // Left half: who and why. Right half: how they arrived and what they paid.
            const float leftX = -RowWidth * 0.25f + 6f, rightX = RowWidth * 0.25f - 6f;
            const float halfW = RowWidth * 0.5f - 24f;
            var row = new Row
            {
                Root = go,
                Name = MakeRowText(rt, "Name", 19, leftX, 15f, halfW, FontStyles.Bold, TextColour, TextAlignmentOptions.MidlineLeft),
                Complaint = MakeRowText(rt, "Complaint", 15, leftX, -14f, halfW, FontStyles.Normal, MutedText, TextAlignmentOptions.MidlineLeft),
                Arrival = MakeRowText(rt, "Arrival", 13, -70f, 15f, 120f, FontStyles.Bold, MutedText, TextAlignmentOptions.MidlineRight),
                Rewards = MakeRowText(rt, "Rewards", 18, rightX, 15f, halfW, FontStyles.Bold, TextColour, TextAlignmentOptions.MidlineRight),
                Note = MakeRowText(rt, "Note", 14, rightX, -14f, halfW, FontStyles.Italic, MutedText, TextAlignmentOptions.MidlineRight),
            };
            // The name shares its line with the arrival tag, so leave the tag room.
            row.Name.rectTransform.sizeDelta = new Vector2(204f, 26f);
            row.Name.rectTransform.anchoredPosition = new Vector2(-239f, 15f);
            row.Arrival.characterSpacing = 4f;
            return row;
        }

        private static TextMeshProUGUI MakeRowText(Transform parent, string name, float size, float x, float y, float width,
            FontStyles style, Color colour, TextAlignmentOptions alignment)
        {
            var text = RuntimeUIBuilder.MakeText(parent, name, size, new Vector2(x, y), new Vector2(width, 26f), "", style, colour);
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            // Truncate, not Ellipsis: LiberationSans SDF has no "…" glyph, so Ellipsis logs a warning and truncates anyway.
            text.overflowMode = TextOverflowModes.Truncate;
            return text;
        }

        private static readonly System.Text.StringBuilder auditBuilder = new System.Text.StringBuilder(256);

        private const string HeadingColour = "#C9D3DE";
        private const string CaughtColour = "#5BD17A";

        /// <summary>
        /// The intake section: the Walk-Ins referred out (fault caught, or a genuine patient turned away), then
        /// "Intake Audit: N Red Tape added to your discard pile" and one line per patient admitted with faulty documents.
        /// </summary>
        private static string IntakeText(ShiftReport report)
        {
            auditBuilder.Clear();

            var referrals = report.Referrals;
            if (referrals.Count > 0)
            {
                auditBuilder.Append("<color=").Append(HeadingColour).Append(">Referred Out:</color>");
                for (int i = 0; i < referrals.Count; i++)
                {
                    var r = referrals[i];
                    auditBuilder.Append("\n<size=95%>");
                    if (r.FaultCaught)
                    {
                        auditBuilder.Append("<color=").Append(CaughtColour).Append("><b>").Append(r.PatientName)
                            .Append("</b>: incorrect documents caught (no penalty)</color>")
                            .Append("\n<size=85%><color=").Append(HeadingColour).Append(">").Append(r.Reason).Append("</color></size>");
                    }
                    else
                    {
                        auditBuilder.Append("<b>").Append(r.PatientName).Append("</b>: genuine patient turned away (-")
                            .Append(r.ReputationLost).Append(" Rep)");
                    }
                    auditBuilder.Append("</size>");
                }
            }

            if (report.AuditRedTape <= 0) return auditBuilder.ToString();
            if (auditBuilder.Length > 0) auditBuilder.Append('\n');
            auditBuilder.Append("Intake Audit: ").Append(report.AuditRedTape).Append(" Red Tape added to your discard pile");
            var findings = report.AuditFindings;
            if (findings.Count > 0) auditBuilder.Append("\n<size=95%><color=#C9D3DE>You admitted incorrect paperwork:</color></size>");
            for (int i = 0; i < findings.Count; i++)
            {
                auditBuilder.Append("\n<size=95%><b>").Append(findings[i].PatientName).Append("</b>: ")
                    .Append(findings[i].Reason).Append(" (+").Append(findings[i].RedTape).Append(" Red Tape)</size>");
            }
            return auditBuilder.ToString();
        }

        private const string PassColour = "#7FE08F";

        /// <summary>
        /// The passed inspection: "Accreditation Inspection N passed: title" then each check as
        /// "Reputation 9 (at least 8)". Only passes reach the report; a fail or the final pass ends the run first.
        /// </summary>
        private static string InspectionText(InspectionResult inspection)
        {
            auditBuilder.Clear();
            auditBuilder.Append("<b><size=120%><color=").Append(PassColour).Append(">Accreditation Inspection ")
                .Append(inspection.Number).Append(" passed: ").Append(inspection.Criteria.title).Append("</color></size></b>");

            InspectionCheck[] checks = AccreditationTracker.AllChecks;
            InspectionSnapshot snapshot = inspection.Snapshot;
            for (int i = 0; i < checks.Length; i++)
            {
                InspectionCheck check = checks[i];
                bool met = AccreditationTracker.IsMet(check, inspection.Criteria, snapshot);
                // Two rows: three checks, then two, so it stays readable at the report's width.
                auditBuilder.Append(i == 0 || i == 3 ? "\n" : "   ").Append("<color=").Append(met ? PassColour : "#FF6B5C").Append('>')
                    .Append(AccreditationPanel.CheckLabel(check)).Append(' ').Append(snapshot.ValueOf(check))
                    .Append("</color><color=").Append(HeadingColour).Append("> (")
                    .Append(AccreditationTracker.IsMaximum(check) ? "at most " : "at least ")
                    .Append(AccreditationTracker.LimitOf(check, inspection.Criteria)).Append(")</color>");
            }
            return auditBuilder.ToString();
        }

        /// <summary>Anchors <paramref name="rt"/> to the top centre of its parent, <paramref name="offsetFromTop"/> pixels down.</summary>
        private static void PinTop(RectTransform rt, float offsetFromTop)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -offsetFromTop);
        }
    }
}
