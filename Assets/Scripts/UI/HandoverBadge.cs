using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;
using ChiefComplaint.Board;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// Shows what paramedic handover an emergency patient arrived with as a small label along the card's top
    /// edge, left of the cover badge and above the triage circle: green "Handover" for a full handover, amber
    /// "Rushed Handover" for a rushed one, nothing for none (always the case for Walk-Ins). Attached from
    /// outside the card; one label per pooled card, kept in step with <see cref="PatientCardView.Handover"/>.
    /// Builds itself at runtime and bootstraps on every scene load, so no scene or prefab edits are needed.
    /// </summary>
    // Statics are reset by ResetStatics; the white sprite is a lazily rebuilt cache.
    [NoAutoStaticsCleanup]
    public class HandoverBadge : MonoBehaviour
    {
        // Card space: the card spans x ±1.6, y ±2.1. The triage circle reaches y 1.85, the name box's top is
        // y 1.80 and the cover badge (IntakeCoverBadge) spans x 0.30..1.60, y 1.79..2.11. This band
        // (x -1.55..0.15, y 1.85..2.11) sits above both and shares the cover badge's top edge.
        private static readonly Vector3 BadgeLocalPosition = new Vector3(-0.70f, 1.98f, -0.06f);
        private static readonly Vector2 BadgeSize = new Vector2(1.7f, 0.26f);
        private static readonly Color BadgeBackground = new Color(0.1f, 0.12f, 0.18f, 0.92f);
        // Same palette as the cover badge: calm green for good news, amber for a partial result.
        private static readonly Color FullColour = new Color(0.4f, 0.92f, 0.5f, 1f);
        private static readonly Color RushedColour = new Color(1f, 0.72f, 0.2f, 1f);

        private const string FullLabel = "Handover";
        private const string RushedLabel = "Rushed Handover";
        private const string FallbackSortingLayer = "River Patients";
        // Triage_Text sits at order 2 inside the card's SortingGroup; the label draws above it.
        private const int BackgroundOrder = 3;
        private const int TextOrder = 4;

        private sealed class Badge
        {
            public GameObject root;
            public TextMeshPro label;
            public HandoverKind shown;
        }

        private static HandoverBadge instance;
        private static Sprite whiteSprite;

        private readonly Dictionary<PatientCardView, Badge> badges = new Dictionary<PatientCardView, Badge>();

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
            var go = new GameObject("HandoverBadges");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<HandoverBadge>();
        }

        // -------------------------------------------------------------------------
        // Lifecycle
        // -------------------------------------------------------------------------

        private void Awake()
        {
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        /// <summary>
        /// Reconciles each live patient's label with its handover. There is no "patient arrived" event (the shift
        /// events fire before the spawn), and a pooled card is re-initialised in place, so this cheap,
        /// allocation-free pass over the board registry catches new arrivals and reuse in the same frame.
        /// </summary>
        private void LateUpdate()
        {
            GameManager game = GameManager.Instance;
            BoardManager board = game != null ? game.boardManager : null;
            if (board == null) return;

            IReadOnlyList<PatientCardView> patients = board.ActivePatients;
            for (int i = 0; i < patients.Count; i++)
            {
                PatientCardView patient = patients[i];
                if (patient == null) continue;

                HandoverKind kind = patient.Handover;
                if (!badges.TryGetValue(patient, out Badge badge) || badge.root == null)
                {
                    // Only build a label once a card actually needs one; most cards never do.
                    if (kind == HandoverKind.None) continue;
                    badge = CreateBadge(patient);
                    badges[patient] = badge;
                }
                else if (badge.shown == kind)
                {
                    continue;
                }

                Apply(badge, kind);
            }
        }

        private static void Apply(Badge badge, HandoverKind kind)
        {
            badge.shown = kind;
            switch (kind)
            {
                case HandoverKind.Full:
                    badge.label.text = FullLabel;
                    badge.label.color = FullColour;
                    badge.root.SetActive(true);
                    break;
                case HandoverKind.Rushed:
                    badge.label.text = RushedLabel;
                    badge.label.color = RushedColour;
                    badge.root.SetActive(true);
                    break;
                default:
                    // Hide rather than destroy: the card is pooled and reuses this label next time.
                    badge.root.SetActive(false);
                    break;
            }
        }

        private static Badge CreateBadge(PatientCardView patient)
        {
            var root = new GameObject("HandoverBadge");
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
            label.fontSize = 1.4f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.sortingLayerID = layerId;
            label.sortingOrder = TextOrder;

            return new Badge { root = root, label = label, shown = HandoverKind.None };
        }

        /// <summary>A white sprite with a 1 px border, so it 9-slices to any badge size without scaling a Transform.</summary>
        private static Sprite WhiteSprite
        {
            get
            {
                if (whiteSprite == null)
                {
                    Texture2D tex = Texture2D.whiteTexture;
                    whiteSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                        tex.width, 0, SpriteMeshType.FullRect, Vector4.one);
                    whiteSprite.name = "HandoverBadgeWhite";
                }
                return whiteSprite;
            }
        }
    }
}
