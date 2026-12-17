using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Intake;
using ChiefComplaint.Utils;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// The compact intake slip that appears beside a Walk-In's Ward bed. The player compares the CHART with
    /// the DOCUMENTS and clicks ADMIT or REFER OUT. The slip never highlights a faulty row:
    /// spotting it is the game. Builds itself at runtime and bootstraps on every scene load, so no scene edits
    /// are needed.
    /// </summary>
    // Statics are reset by ResetStatics.
    [NoAutoStaticsCleanup]
    public class IntakeSlip : MonoBehaviour
    {
        // Card world size (see .claude/rules/ui-asset-standards.md), used to keep the slip off the card.
        private const float CardHalfWidth = 1.6f;
        private const float CardHalfHeight = 2.1f;
        private const float ScreenGap = 16f;
        private const float ScreenMargin = 12f;
        private const float StampDuration = 0.22f;

        private static readonly Vector2 PanelSize = new Vector2(470, 330);
        // The whole slip (panel, text and stamps) is drawn at this size; placement uses the scaled size.
        private const float SlipScale = 1.5f;
        private static readonly Color PanelColour = new Color(0.93f, 0.91f, 0.84f, 1f);
        private static readonly Color InkColour = new Color(0.12f, 0.12f, 0.16f, 1f);
        private static readonly Color MutedInk = new Color(0.38f, 0.38f, 0.42f, 1f);
        private static readonly Color RowTint = new Color(0f, 0f, 0f, 0.06f);
        private static readonly Color WarnColour = new Color(0.78f, 0.36f, 0.04f, 1f);
        private static readonly Color AdmitColour = new Color(0.18f, 0.6f, 0.3f, 1f);
        private static readonly Color ReferColour = new Color(0.78f, 0.2f, 0.18f, 1f);

        private const string ConsentOnFile = "On file";
        private const string NotSigned = "(not signed)";
        private const string CoverFooter = "Cover never decides admission. Without valid cover the claim is rejected (no Funding).";

        private static IntakeSlip instance;

        /// <summary><c>true</c> while the slip is waiting for a stamp. The board lock itself comes from <see cref="IntakeManager.IsAwaitingStamp"/>.</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Raised as a stamp lands (<c>true</c> = ADMIT), so audio can sync to the feedback.</summary>
        public static event System.Action<bool> OnStampAnimationStarted;

        private IntakeManager subscribedManager;
        private PatientCardView patient;
        private Coroutine stampRoutine;

        private RectTransform canvasRect;
        private RectTransform panel;
        private CanvasGroup panelGroup;
        private TextMeshProUGUI chartName, chartAge, chartComplaint, chartConsent;
        private TextMeshProUGUI docName, docAge, docComplaint, docConsent;
        private TextMeshProUGUI coverText, footerText, stampText;
        private Button admitButton, referButton;

        // -------------------------------------------------------------------------
        // Bootstrap
        // -------------------------------------------------------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            IsOpen = false;
            OnStampAnimationStarted = null;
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
            if (instance != null || IntakeManager.Instance == null) return;
            var go = new GameObject("IntakeSlip");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<IntakeSlip>();
            go.AddComponent<IntakeCoverBadge>();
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
            subscribedManager = IntakeManager.Instance;
            if (subscribedManager != null) subscribedManager.OnIntakeOpened += Open;
        }

        private void OnDisable()
        {
            if (subscribedManager != null) subscribedManager.OnIntakeOpened -= Open;
            subscribedManager = null;
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            IsOpen = false;
        }

        private void Update()
        {
            if (!IsOpen) return;

            // The manager can drop the pending patient without telling us (e.g. game over).
            if (subscribedManager == null || subscribedManager.Pending != patient || patient == null)
            {
                Hide();
                return;
            }
        }

        private void LateUpdate()
        {
            // The card may still be snapping into its bed, and Zoom can move the camera, so follow it while open.
            if (IsOpen && patient != null) PositionBeside(patient.transform);
        }

        // -------------------------------------------------------------------------
        // Open / stamp
        // -------------------------------------------------------------------------

        private void Open(PatientCardView pendingPatient, IntakeForm form)
        {
            if (pendingPatient == null || form == null || pendingPatient.patientData == null) return;
            CancelStampAnimation();

            patient = pendingPatient;
            var chart = pendingPatient.patientData;

            chartName.text = chart.patientName;
            chartAge.text = chart.age.ToString();
            chartComplaint.text = chart.chiefComplaint;
            chartConsent.text = ConsentOnFile;

            docName.text = form.name;
            docAge.text = form.statedAge.ToString();
            docComplaint.text = form.statedComplaint;
            docConsent.text = form.signed && !string.IsNullOrEmpty(form.signature) ? form.signature : NotSigned;

            int shift = Core.GameManager.Instance != null ? Core.GameManager.Instance.CurrentShift : 1;
            bool pays = form.CoverPays(shift);
            string cover = form.cover switch
            {
                HealthCover.Valid when pays => $"Valid to Shift {form.coverValidUntilShift}",
                HealthCover.None => "None",
                _ => "Expired"
            };
            coverText.text = "Health cover:  " + cover;
            coverText.color = pays ? InkColour : WarnColour;
            footerText.gameObject.SetActive(!pays);

            panel.localScale = Vector3.one * SlipScale;
            panelGroup.alpha = 1f;
            panelGroup.interactable = true;
            panelGroup.blocksRaycasts = true;
            panel.gameObject.SetActive(true);
            PositionBeside(patient.transform);
            IsOpen = true;

            // Enter is UI Submit: never leave a button (ours or End Shift) selected, or a key press would click it.
            ClearSelection();
        }

        private void Stamp(bool admit)
        {
            if (!IsOpen) return;
            IsOpen = false;
            patient = null;
            ClearSelection();

            // Logic first: the feedback below never delays or gates the stamp.
            var manager = IntakeManager.Instance;
            if (manager != null)
            {
                if (admit) manager.Admit();
                else manager.Refer();
            }

            OnStampAnimationStarted?.Invoke(admit);
            stampRoutine = StartCoroutine(StampFeedback(admit));
        }

        private IEnumerator StampFeedback(bool admit)
        {
            panelGroup.interactable = false;
            panelGroup.blocksRaycasts = false;
            stampText.text = admit ? "ADMITTED" : "REFERRED OUT";
            stampText.color = admit ? AdmitColour : ReferColour;
            stampText.gameObject.SetActive(true);

            var stampRect = stampText.rectTransform;
            for (float t = 0f; t < StampDuration; t += Time.unscaledDeltaTime)
            {
                float k = t / StampDuration;
                panel.localScale = Vector3.one * (SlipScale * (1f + 0.06f * Mathf.Sin(k * Mathf.PI)));
                stampRect.localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, Mathf.Min(1f, k * 2.5f));
                panelGroup.alpha = k < 0.7f ? 1f : Mathf.Lerp(1f, 0f, (k - 0.7f) / 0.3f);
                yield return null;
            }

            stampRoutine = null;
            Hide();
        }

        private void CancelStampAnimation()
        {
            if (stampRoutine != null) StopCoroutine(stampRoutine);
            stampRoutine = null;
            stampText.gameObject.SetActive(false);
            stampText.rectTransform.localScale = Vector3.one;
        }

        private void Hide()
        {
            CancelStampAnimation();
            IsOpen = false;
            patient = null;
            panel.localScale = Vector3.one * SlipScale;
            panel.gameObject.SetActive(false);
        }

        private static void ClearSelection()
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        // -------------------------------------------------------------------------
        // Positioning
        // -------------------------------------------------------------------------

        /// <summary>Places the slip beside the card (right of it, or left when there is no room), clamped vertically on screen.</summary>
        private void PositionBeside(Transform card)
        {
            Camera cam = CameraUtil.Main;
            if (cam == null) return;

            Vector3 centre = card.position;
            Vector2 left = ToCanvas(cam, centre + new Vector3(-CardHalfWidth, 0f, 0f));
            Vector2 right = ToCanvas(cam, centre + new Vector3(CardHalfWidth, 0f, 0f));
            Vector2 mid = ToCanvas(cam, centre);

            Rect area = canvasRect.rect;
            float width = PanelSize.x * SlipScale;
            bool roomRight = right.x + ScreenGap + width <= area.xMax - ScreenMargin;
            bool roomLeft = left.x - ScreenGap - width >= area.xMin + ScreenMargin;
            // Prefer the side facing the centre of the screen (East ward beds open to the left).
            bool placeRight = mid.x < area.center.x ? roomRight || !roomLeft : !roomLeft && roomRight;

            panel.pivot = new Vector2(placeRight ? 0f : 1f, 0.5f);
            float x = placeRight ? right.x + ScreenGap : left.x - ScreenGap;
            float halfH = PanelSize.y * SlipScale * 0.5f;
            float y = Mathf.Clamp(mid.y, area.yMin + ScreenMargin + halfH, area.yMax - ScreenMargin - halfH);
            panel.anchoredPosition = new Vector2(x, y);
        }

        private Vector2 ToCanvas(Camera cam, Vector3 world)
        {
            Vector2 screen = cam.WorldToScreenPoint(world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screen, null, out Vector2 local);
            return local;
        }

        // -------------------------------------------------------------------------
        // Build
        // -------------------------------------------------------------------------

        private void Build()
        {
            // Below ChoicePrompt (500) so a choice can never hide behind the slip.
            var canvasGO = RuntimeUIBuilder.CreateOverlayCanvas(transform, "IntakeSlipCanvas", 450);
            canvasRect = (RectTransform)canvasGO.transform;

            var panelGO = new GameObject("IntakeSlip_Panel", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            panelGO.transform.SetParent(canvasGO.transform, false);
            panel = (RectTransform)panelGO.transform;
            panel.sizeDelta = PanelSize;
            panelGO.GetComponent<Image>().color = PanelColour;
            panelGroup = panelGO.GetComponent<CanvasGroup>();

            // Layout (panel centre is the origin): label column, CHART column, DOCUMENTS column.
            const float labelX = -170f, chartX = -32f, docX = 137f;
            const float labelW = 100f, valueW = 160f, rowH = 38f;

            RuntimeUIBuilder.MakeText(panel, "Title", 26, new Vector2(0, 140), new Vector2(430, 34), "INTAKE", FontStyles.Bold, InkColour)
                .characterSpacing = 12f;

            MakeHeader("ChartHeader", "CHART", chartX, valueW);
            MakeHeader("DocumentsHeader", "DOCUMENTS", docX, valueW);

            string[] labels = { "Name", "Age", "Complaint", "Consent" };
            var chartCells = new TextMeshProUGUI[4];
            var docCells = new TextMeshProUGUI[4];
            for (int i = 0; i < labels.Length; i++)
            {
                float y = 76f - i * rowH;
                if (i % 2 == 0) MakeRowTint(y, rowH);
                MakeCell("Label_" + labels[i], labels[i], labelX, y, labelW, rowH, MutedInk);
                chartCells[i] = MakeCell("Chart_" + labels[i], "", chartX, y, valueW, rowH, InkColour);
                docCells[i] = MakeCell("Documents_" + labels[i], "", docX, y, valueW, rowH, InkColour);
            }
            chartName = chartCells[0]; chartAge = chartCells[1]; chartComplaint = chartCells[2]; chartConsent = chartCells[3];
            docName = docCells[0]; docAge = docCells[1]; docComplaint = docCells[2]; docConsent = docCells[3];

            coverText = RuntimeUIBuilder.MakeText(panel, "Cover", 16, new Vector2(0, -78), new Vector2(440, 24), "", FontStyles.Bold, InkColour);
            coverText.alignment = TextAlignmentOptions.Left;

            footerText = RuntimeUIBuilder.MakeText(panel, "CoverFooter", 12, new Vector2(0, -103), new Vector2(440, 30), CoverFooter, FontStyles.Italic, WarnColour);
            footerText.alignment = TextAlignmentOptions.TopLeft;
            footerText.textWrappingMode = TextWrappingModes.Normal;

            var buttonSize = new Vector2(205, 46);
            admitButton = MakeStampButton("AdmitButton", "ADMIT", new Vector2(-110, -137), buttonSize, AdmitColour);
            referButton = MakeStampButton("ReferButton", "REFER OUT", new Vector2(110, -137), buttonSize, ReferColour);
            admitButton.onClick.AddListener(() => Stamp(true));
            referButton.onClick.AddListener(() => Stamp(false));

            stampText = RuntimeUIBuilder.MakeText(panel, "StampMark", 48, Vector2.zero, new Vector2(440, 70), "", FontStyles.Bold, AdmitColour);
            stampText.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 12f);
            stampText.textWrappingMode = TextWrappingModes.NoWrap;
            stampText.gameObject.SetActive(false);

            panelGO.SetActive(false);
        }

        private void MakeHeader(string name, string text, float x, float width)
        {
            var header = RuntimeUIBuilder.MakeText(panel, name, 14, new Vector2(x, 108), new Vector2(width, 22), text, FontStyles.Bold, MutedInk);
            header.alignment = TextAlignmentOptions.Left;
            header.characterSpacing = 6f;
        }

        private void MakeRowTint(float y, float height)
        {
            var tint = new GameObject("RowTint", typeof(RectTransform), typeof(Image));
            tint.transform.SetParent(panel, false);
            var rt = (RectTransform)tint.transform;
            rt.anchoredPosition = new Vector2(0, y);
            rt.sizeDelta = new Vector2(450, height);
            var image = tint.GetComponent<Image>();
            image.color = RowTint;
            image.raycastTarget = false;
        }

        /// <summary>One cell per value. Both columns share font, size and colour, with no auto-size or ellipsis, so nothing hints at the fault.</summary>
        private TextMeshProUGUI MakeCell(string name, string text, float x, float y, float width, float height, Color colour)
        {
            var cell = RuntimeUIBuilder.MakeText(panel, name, 15, new Vector2(x, y), new Vector2(width, height - 4f), text, FontStyles.Normal, colour);
            cell.alignment = TextAlignmentOptions.MidlineLeft;
            cell.textWrappingMode = TextWrappingModes.Normal;
            cell.overflowMode = TextOverflowModes.Overflow;
            cell.lineSpacing = -10f;
            return cell;
        }

        private Button MakeStampButton(string name, string text, Vector2 pos, Vector2 size, Color colour)
        {
            var button = RuntimeUIBuilder.MakeButton(panel, name, pos, size, 19, out TextMeshProUGUI label);
            button.GetComponent<Image>().color = colour;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            label.text = text;
            label.color = Color.white;
            label.lineSpacing = -18f;
            return button;
        }
    }
}
