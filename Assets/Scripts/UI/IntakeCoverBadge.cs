using System.Collections.Generic;
using UnityEngine;
using TMPro;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.Intake;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// Puts a small health cover badge on every admitted patient's card (top-right, above the name, clear of
    /// stability and symptoms): green "Cover OK" when a cure would be paid Funding, amber "Cover expired" or red
    /// "No cover" when the claim would be rejected. Attached from outside the card; one badge per pooled card,
    /// hidden when the patient leaves the board and refreshed each shift as cover runs out.
    /// Added alongside <see cref="IntakeSlip"/> by its bootstrap.
    /// </summary>
    // The only static is a lazily rebuilt white sprite cache.
    [NoAutoStaticsCleanup]
    public class IntakeCoverBadge : MonoBehaviour
    {
        private static readonly Vector3 BadgeLocalPosition = new Vector3(0.95f, 1.95f, -0.06f);
        private static readonly Vector2 BadgeSize = new Vector2(1.3f, 0.32f);
        private static readonly Color BadgeBackground = new Color(0.1f, 0.12f, 0.18f, 0.92f);
        private static readonly Color PaysColour = new Color(0.4f, 0.92f, 0.5f, 1f);
        private static readonly Color ExpiredColour = new Color(1f, 0.72f, 0.2f, 1f);
        private static readonly Color NoCoverColour = new Color(1f, 0.42f, 0.36f, 1f);

        private const string PaysLabel = "Cover OK";
        private const string ExpiredLabel = "Cover expired";
        private const string NoCoverLabel = "No cover";
        private const string FallbackSortingLayer = "River Patients";
        // Triage_Text sits at order 2 inside the card's SortingGroup; the badge draws above it.
        private const int BackgroundOrder = 3;
        private const int TextOrder = 4;

        private sealed class Badge
        {
            public GameObject root;
            public SpriteRenderer background;
            public TextMeshPro label;
        }

        private static Sprite whiteSprite;

        private readonly Dictionary<PatientCardView, Badge> badges = new Dictionary<PatientCardView, Badge>();
        private IntakeManager subscribedIntake;
        private GameManager subscribedGame;

        private void OnEnable()
        {
            subscribedIntake = IntakeManager.Instance;
            if (subscribedIntake != null) subscribedIntake.OnIntakeStamped += HandleStamped;
            subscribedGame = GameManager.Instance;
            if (subscribedGame != null) subscribedGame.OnShiftChanged += HandleShiftChanged;
        }

        private void OnDisable()
        {
            if (subscribedIntake != null) subscribedIntake.OnIntakeStamped -= HandleStamped;
            if (subscribedGame != null) subscribedGame.OnShiftChanged -= HandleShiftChanged;
            subscribedIntake = null;
            subscribedGame = null;

            foreach (var pair in badges)
            {
                if (pair.Key != null) pair.Key.OnRemoved -= HandleRemoved;
            }
        }

        private void HandleStamped(PatientCardView patient, IntakeForm form, bool admitted)
        {
            // Referred patients leave the board straight away; only admitted ones carry a badge.
            if (!admitted || patient == null || form == null) return;

            if (!badges.TryGetValue(patient, out Badge badge) || badge.root == null)
            {
                badge = CreateBadge(patient);
                badges[patient] = badge;
            }

            patient.OnRemoved -= HandleRemoved;
            patient.OnRemoved += HandleRemoved;
            badge.root.SetActive(true);
            Refresh(badge, form, CurrentShift);
        }

        private void HandleRemoved(PatientCardView patient)
        {
            patient.OnRemoved -= HandleRemoved;
            // Hide rather than destroy or reparent: the card is pooled and reuses this badge next time.
            if (badges.TryGetValue(patient, out Badge badge) && badge.root != null) badge.root.SetActive(false);
        }

        private void HandleShiftChanged(int shift)
        {
            foreach (var pair in badges)
            {
                Badge badge = pair.Value;
                if (pair.Key == null || badge.root == null || !badge.root.activeSelf || pair.Key.intakeForm == null) continue;
                Refresh(badge, pair.Key.intakeForm, shift);
            }
        }

        private static int CurrentShift => GameManager.Instance != null ? GameManager.Instance.CurrentShift : 1;

        private static void Refresh(Badge badge, IntakeForm form, int shift)
        {
            if (form.CoverPays(shift))
            {
                badge.label.text = PaysLabel;
                badge.label.color = PaysColour;
            }
            else if (form.cover == HealthCover.None)
            {
                badge.label.text = NoCoverLabel;
                badge.label.color = NoCoverColour;
            }
            else
            {
                badge.label.text = ExpiredLabel;
                badge.label.color = ExpiredColour;
            }
        }

        private static Badge CreateBadge(PatientCardView patient)
        {
            var root = new GameObject("IntakeCoverBadge");
            root.transform.SetParent(patient.transform, false);
            root.transform.localPosition = BadgeLocalPosition;
            root.transform.localRotation = Quaternion.identity;

            int layerId = patient.nameText != null ? patient.nameText.sortingLayerID : SortingLayer.NameToID(FallbackSortingLayer);

            var background = root.AddComponent<SpriteRenderer>();
            background.sprite = WhiteSprite;
            background.drawMode = SpriteDrawMode.Sliced;
            background.size = BadgeSize;
            background.color = BadgeBackground;
            background.sortingLayerID = layerId;
            background.sortingOrder = BackgroundOrder;

            var textGO = new GameObject("Label", typeof(TextMeshPro));
            textGO.transform.SetParent(root.transform, false);
            textGO.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            var label = textGO.GetComponent<TextMeshPro>();
            if (patient.nameText != null && patient.nameText.font != null) label.font = patient.nameText.font;
            label.rectTransform.sizeDelta = BadgeSize;
            label.fontSize = 1.5f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.sortingLayerID = layerId;
            label.sortingOrder = TextOrder;

            return new Badge { root = root, background = background, label = label };
        }

        /// <summary>A 4x4 white sprite with a 1 px border, so it 9-slices to any badge size without scaling a Transform.</summary>
        private static Sprite WhiteSprite
        {
            get
            {
                if (whiteSprite == null)
                {
                    Texture2D tex = Texture2D.whiteTexture;
                    whiteSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                        tex.width, 0, SpriteMeshType.FullRect, Vector4.one);
                    whiteSprite.name = "IntakeBadgeWhite";
                }
                return whiteSprite;
            }
        }
    }
}
