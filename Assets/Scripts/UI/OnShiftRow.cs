using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using TMPro;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;
using ChiefComplaint.Cards.Views;
using ChiefComplaint.Core;
using ChiefComplaint.Utils;
using Unity.Scripting.LifecycleManagement;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// The On Shift row: a strip of small tokens (<see cref="OnShiftMiniCard"/>) under the Ward row, one per card played
    /// this shift (<see cref="DeckManager.OnShiftPile"/>). Hovering a token shows a full-size, non-playable preview of the
    /// card; the Doctor and Nurse of a ready Team Assessment glow and are joined by a line, and clicking either starts
    /// the assessment. At End Shift the tokens fly to the discard counter (<see cref="ClockOffSeconds"/> tells the shift
    /// report how long to wait). Builds itself at runtime and bootstraps on every scene load, so no scene edits are needed.
    /// </summary>
    // Statics are reset by ResetStatics; the white sprite is a lazily rebuilt cache.
    [NoAutoStaticsCleanup]
    public class OnShiftRow : MonoBehaviour
    {
        // World layout (camera ortho size 8 at the origin). The Ward backdrop ends at y -4.17 and the resting hand's
        // top is about -6.9, so the strip sits between them. Tokens are at z -1: in front of the board (0), behind the
        // hand (-2), so hand cards still win the pointer raycast wherever they overlap.
        private const float RowY = -4.95f;
        private const float RowZ = -1f;
        private const float RowHalfWidth = 8.3f;
        private const float Spacing = 1.2f;

        // Below the hand's SortingGroup (order 0, 100 while hovered) on the same layer, so a lifted hand covers the row.
        private const string RowSortingLayer = "Player Hand";
        private const int BaseSortingOrder = -60;
        private const int FlyingSortingOrder = -11;
        private const int LineSortingOrder = -61;
        private const string PreviewSortingLayer = "Dragging";
        private const int PreviewSortingOrder = 50;

        // Clock-off: one token after another, each easing in towards the discard counter.
        private const float FlyStagger = 0.08f;
        private const float FlyDuration = 0.35f;

        private const float PulseSpeed = 4f;
        private const float LineWidth = 0.07f;
        private const float LineArcHeight = 0.3f;
        private const int LineSegments = 16;

        private const string BackAtEndShift = "Back at End Shift";
        private const string TipPrefsKey = "ChiefComplaint.Tip.TeamAssessment";
        private const string TeamTip = "Doctor and Nurse on shift: click the glowing pair for a Team Assessment.";

        private static readonly Color TeamColour = new Color(0.45f, 1f, 0.55f, 1f); // GameFeedback.CareColour
        private static readonly Color TagBackground = new Color(0.17f, 0.21f, 0.3f, 0.96f);
        private static readonly Color TagText = new Color(0.85f, 0.88f, 0.94f, 1f);
        private static readonly Vector2 TagSize = new Vector2(3.0f, 0.36f);
        private static readonly Vector2 TagSizeTeam = new Vector2(3.0f, 0.66f);
        private const float CardHalfWidth = 1.6f;
        private const float CardHalfHeight = 2.1f;
        private const float ScreenMargin = 0.1f;

        private static OnShiftRow instance;
        private static float clockOffEndTime;
        private static Sprite whiteSprite;

        /// <summary>
        /// Seconds left of the End Shift clock-off animation (0 when nothing is flying). Read by
        /// <see cref="ShiftReportDialog"/> so the report fades in after the cards reach the discard pile.
        /// </summary>
        public static float ClockOffSeconds => instance == null ? 0f : Mathf.Max(0f, clockOffEndTime - Time.unscaledTime);

        private readonly List<OnShiftMiniCard> active = new List<OnShiftMiniCard>(16);
        private readonly List<OnShiftMiniCard> flying = new List<OnShiftMiniCard>(16);
        private readonly List<Vector3> flyFrom = new List<Vector3>(16);
        private readonly Vector3[] linePoints = new Vector3[LineSegments + 1];
        private readonly Vector3[] cornerBuffer = new Vector3[4];

        private ObjectPool<OnShiftMiniCard> pool;
        private DeckManager deck;
        private StaffSynergyManager synergy;
        private MainHUD hud;

        private Material spriteMaterial;
        private Sprite faceSprite;
        private TMP_FontAsset font;
        private CardTypeIconsSO typeIcons;
        private int rowLayerId;

        private OnShiftMiniCard hovered;
        private OnShiftMiniCard linkA, linkB;
        private LineRenderer teamLine;
        private float flyStartTime;
        private Vector3 flyTarget;

        private GameObject previewRoot;
        private ActionCardView previewCard;
        private SpriteRenderer previewTagBackground;
        private TextMeshPro previewTagText;

        // -------------------------------------------------------------------------
        // Bootstrap
        // -------------------------------------------------------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            clockOffEndTime = 0f;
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
            var go = new GameObject("OnShiftRow");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<OnShiftRow>();
        }

        // -------------------------------------------------------------------------
        // Lifecycle
        // -------------------------------------------------------------------------

        private void Awake()
        {
            instance = this;
            clockOffEndTime = 0f;
            rowLayerId = SortingLayer.NameToID(RowSortingLayer);
            pool = new ObjectPool<OnShiftMiniCard>(CreateMini, OnGetMini, OnReleaseMini, OnDestroyMini, false, 12, 40);
        }

        // Start, not Awake: StaffSynergyManager bootstraps in AfterSceneLoad, which runs after sceneLoaded.
        private void Start()
        {
            ReadCardLook();
            hud = FindAnyObjectByType<MainHUD>(FindObjectsInactive.Include);

            deck = DeckManager.Instance;
            if (deck != null)
            {
                deck.OnOnShiftChanged += HandleOnShiftChanged;
                deck.OnStaffClockingOff += HandleClockingOff;
            }

            synergy = StaffSynergyManager.Instance;
            if (synergy != null)
            {
                synergy.OnTeamReady += HandleTeamReady;
                synergy.OnTeamSpent += HandleTeamSpent;
            }

            DraggableCard.OnCardDragStarted += HandleDragStarted;

            BuildTeamLine();
            if (deck != null) Rebuild(deck.OnShiftPile);
        }

        private void OnDestroy()
        {
            if (deck != null)
            {
                deck.OnOnShiftChanged -= HandleOnShiftChanged;
                deck.OnStaffClockingOff -= HandleClockingOff;
            }
            if (synergy != null)
            {
                synergy.OnTeamReady -= HandleTeamReady;
                synergy.OnTeamSpent -= HandleTeamSpent;
            }
            DraggableCard.OnCardDragStarted -= HandleDragStarted;

            if (instance == this)
            {
                instance = null;
                clockOffEndTime = 0f;
            }
        }

        private void Update()
        {
            if (linkA != null)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * PulseSpeed);
                linkA.Pulse(pulse);
                if (linkB != null) linkB.Pulse(pulse);
                Color c = TeamColour;
                c.a = Mathf.Lerp(0.45f, 1f, pulse);
                teamLine.startColor = c;
                teamLine.endColor = c;
            }

            if (flying.Count > 0) UpdateFlight();
        }

        /// <summary>Borrows the hand card's sprite, material, font and type icons, so the tokens match the full cards.</summary>
        private void ReadCardLook()
        {
            GameObject prefab = HandView.Instance != null ? HandView.Instance.actionCardPrefab : null;
            if (prefab == null) return;

            Transform front = prefab.transform.Find("Card_Front");
            var frontRenderer = front != null ? front.GetComponent<SpriteRenderer>() : null;
            if (frontRenderer != null)
            {
                faceSprite = frontRenderer.sprite;
                spriteMaterial = frontRenderer.sharedMaterial;
            }

            var view = prefab.GetComponent<ActionCardView>();
            if (view != null)
            {
                typeIcons = view.typeIcons;
                if (view.nameText != null) font = view.nameText.font;
            }
        }

        // -------------------------------------------------------------------------
        // Pool
        // -------------------------------------------------------------------------

        private OnShiftMiniCard CreateMini() =>
            OnShiftMiniCard.Create(this, transform, spriteMaterial, faceSprite, WhiteSprite, font, rowLayerId, BaseSortingOrder);

        private static void OnGetMini(OnShiftMiniCard mini) => mini.gameObject.SetActive(true);

        private void OnReleaseMini(OnShiftMiniCard mini)
        {
            if (hovered == mini) ClearHover();
            mini.gameObject.SetActive(false);
        }

        private static void OnDestroyMini(OnShiftMiniCard mini)
        {
            if (mini != null) Destroy(mini.gameObject);
        }

        // -------------------------------------------------------------------------
        // Row
        // -------------------------------------------------------------------------

        private void HandleOnShiftChanged(IReadOnlyList<ActionCardSO> pile) => Rebuild(pile);

        /// <summary>Shows one token per card in <paramref name="pile"/>, in play order, reusing the tokens already out.</summary>
        private void Rebuild(IReadOnlyList<ActionCardSO> pile)
        {
            int count = pile != null ? pile.Count : 0;
            while (active.Count > count)
            {
                int last = active.Count - 1;
                OnShiftMiniCard mini = active[last];
                active.RemoveAt(last);
                pool.Release(mini);
            }
            while (active.Count < count) active.Add(pool.Get());

            for (int i = 0; i < count; i++) active[i].Bind(pile[i], typeIcons);
            Layout();

            // A token under the pointer may now show another card.
            if (hovered != null) ShowPreview(hovered);
            ApplyTeamLink();
        }

        /// <summary>
        /// Fills outward from the centre in play order, alternating West and East (first card just left of centre,
        /// second just right, and so on), and compresses the spacing when the row would pass x ±8.3.
        /// </summary>
        private void Layout()
        {
            int count = active.Count;
            if (count == 0) return;

            int outermost = (count - 1) / 2; // pairs out from the centre
            float maxSpacing = (RowHalfWidth - OnShiftMiniCard.Size.x * 0.5f) / (outermost + 0.5f);
            float spacing = Mathf.Min(Spacing, maxSpacing);

            for (int i = 0; i < count; i++)
            {
                int pair = i / 2;
                float side = (i & 1) == 0 ? -1f : 1f;
                float x = side * (spacing * 0.5f + pair * spacing);
                OnShiftMiniCard mini = active[i];
                mini.transform.localPosition = new Vector3(x, RowY, RowZ);
                // Outer tokens draw over inner ones when the spacing is compressed.
                mini.SetSortingOrder(BaseSortingOrder + Mathf.Min(i, 40));
                mini.SetInteractive(true);
            }
        }

        /// <summary>
        /// <c>true</c> while the pointer is over the row's band of tokens. <see cref="HandView"/> uses it to keep the
        /// hand down there; otherwise its lift (triggered across the bottom of the screen) would cover the row.
        /// </summary>
        public static bool ContainsPointer(Vector3 pointerWorld)
        {
            if (instance == null || instance.active.Count == 0) return false;
            List<OnShiftMiniCard> tokens = instance.active;
            float halfH = OnShiftMiniCard.Size.y * 0.5f + 0.1f;
            if (pointerWorld.y < RowY - halfH || pointerWorld.y > RowY + halfH) return false;

            float minX = float.MaxValue, maxX = float.MinValue;
            for (int i = 0; i < tokens.Count; i++)
            {
                float x = tokens[i].transform.position.x;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
            }
            float halfW = OnShiftMiniCard.Size.x * 0.5f + 0.1f;
            return pointerWorld.x >= minX - halfW && pointerWorld.x <= maxX + halfW;
        }

        // -------------------------------------------------------------------------
        // Hover preview
        // -------------------------------------------------------------------------

        internal void HandleMiniHovered(OnShiftMiniCard mini)
        {
            hovered = mini;
            ShowPreview(mini);
        }

        internal void HandleMiniExited(OnShiftMiniCard mini)
        {
            if (hovered != mini) return;
            ClearHover();
        }

        internal void HandleMiniClicked(OnShiftMiniCard mini)
        {
            // Released somewhere else, or the token isn't half of a ready team: nothing to do.
            if (hovered != mini || !mini.Glowing || synergy == null) return;
            if (synergy.TryBeginTeamAssessment(mini.transform.position)) HidePreview();
        }

        private void HandleDragStarted(ActionCardSO card) => HidePreview();

        private void ClearHover()
        {
            hovered = null;
            HidePreview();
        }

        private void HidePreview()
        {
            if (previewRoot != null && previewRoot.activeSelf) previewRoot.SetActive(false);
        }

        private void ShowPreview(OnShiftMiniCard mini)
        {
            if (mini == null || mini.Card == null) return;
            if (HandView.Instance != null && HandView.Instance.isDraggingCard) return;
            if (!EnsurePreview()) return;

            previewCard.InitialiseCard(mini.Card);

            bool team = mini.Glowing && synergy != null && synergy.TeamReady;
            Vector2 tagSize = team ? TagSizeTeam : TagSize;
            previewTagText.text = team
                ? BackAtEndShift + "\n<color=#73FF8C>Team ready: click to assess (Tier " + synergy.ReadyTier + ")</color>"
                : BackAtEndShift;
            previewTagBackground.size = tagSize;
            previewTagText.rectTransform.sizeDelta = tagSize;

            // Tag just above the token, the card just above the tag.
            float tagY = OnShiftMiniCard.Size.y * 0.5f + 0.08f + tagSize.y * 0.5f;
            float cardY = tagY + tagSize.y * 0.5f + 0.06f + CardHalfHeight;
            previewTagBackground.transform.localPosition = new Vector3(0f, tagY - cardY, 0f);
            previewTagText.transform.localPosition = new Vector3(0f, tagY - cardY, -0.01f);

            Vector3 centre = mini.transform.position + new Vector3(0f, cardY, 0f);
            Camera cam = CameraUtil.Main;
            if (cam != null && cam.orthographic)
            {
                Vector3 camPos = cam.transform.position;
                float halfH = cam.orthographicSize;
                float halfW = halfH * cam.aspect;
                centre.x = Mathf.Clamp(centre.x, camPos.x - halfW + CardHalfWidth + ScreenMargin, camPos.x + halfW - CardHalfWidth - ScreenMargin);
                centre.y = Mathf.Min(centre.y, camPos.y + halfH - CardHalfHeight - ScreenMargin);
            }
            centre.z = -4f;
            previewRoot.transform.position = centre;
            if (!previewRoot.activeSelf) previewRoot.SetActive(true);
        }

        /// <summary>Builds the single full-size preview card the first time it is needed.</summary>
        private bool EnsurePreview()
        {
            if (previewCard != null) return true;
            GameObject prefab = HandView.Instance != null ? HandView.Instance.actionCardPrefab : null;
            if (prefab == null) return false;

            previewRoot = new GameObject("OnShiftPreview");
            previewRoot.transform.SetParent(transform, false);
            previewRoot.SetActive(false);

            GameObject card = Instantiate(prefab, previewRoot.transform);
            card.name = "PreviewCard";
            card.transform.localPosition = Vector3.zero;
            card.transform.localScale = Vector3.one;
            previewCard = card.GetComponent<ActionCardView>();

            // Look only: never draggable, never a pointer or drop target (UpdateDragTarget overlaps every collider).
            foreach (var drag in card.GetComponentsInChildren<DraggableCard>(true)) drag.enabled = false;
            foreach (var col in card.GetComponentsInChildren<Collider2D>(true)) col.enabled = false;
            foreach (var tip in card.GetComponentsInChildren<CardTypeTooltip>(true)) tip.enabled = false;
            if (previewCard.highlightOutline != null) previewCard.highlightOutline.SetActive(false);

            var group = card.GetComponent<SortingGroup>();
            if (group == null) group = card.AddComponent<SortingGroup>();
            group.sortingLayerName = PreviewSortingLayer;
            group.sortingOrder = PreviewSortingOrder;

            var tagGO = new GameObject("BackAtEndShiftTag");
            tagGO.transform.SetParent(previewRoot.transform, false);
            var tagGroup = tagGO.AddComponent<SortingGroup>();
            tagGroup.sortingLayerName = PreviewSortingLayer;
            tagGroup.sortingOrder = PreviewSortingOrder;
            previewTagBackground = tagGO.AddComponent<SpriteRenderer>();
            previewTagBackground.sprite = WhiteSprite;
            if (spriteMaterial != null) previewTagBackground.sharedMaterial = spriteMaterial;
            previewTagBackground.drawMode = SpriteDrawMode.Sliced;
            previewTagBackground.size = TagSize;
            previewTagBackground.color = TagBackground;
            previewTagBackground.sortingOrder = 0;

            var textGO = new GameObject("Label", typeof(TextMeshPro));
            textGO.transform.SetParent(previewRoot.transform, false);
            var textGroup = textGO.AddComponent<SortingGroup>();
            textGroup.sortingLayerName = PreviewSortingLayer;
            textGroup.sortingOrder = PreviewSortingOrder + 1;
            previewTagText = textGO.GetComponent<TextMeshPro>();
            if (font != null) previewTagText.font = font;
            previewTagText.fontSize = 1.5f;
            previewTagText.fontStyle = FontStyles.Bold;
            previewTagText.alignment = TextAlignmentOptions.Center;
            previewTagText.textWrappingMode = TextWrappingModes.NoWrap;
            previewTagText.color = TagText;
            previewTagText.raycastTarget = false;
            return true;
        }

        // -------------------------------------------------------------------------
        // Team Assessment link
        // -------------------------------------------------------------------------

        // The link is re-read on this event and after every rebuild, so it works whichever of OnTeamReady and OnOnShiftChanged comes first.
        private void HandleTeamReady(ActionCardSO doctor, ActionCardSO nurse) => ApplyTeamLink();

        private void HandleTeamSpent() => ClearTeamLink();

        /// <summary>Glows the latest-played token of the ready Doctor and Nurse and joins them with a line.</summary>
        private void ApplyTeamLink()
        {
            ClearTeamLink();
            if (synergy == null || !synergy.TeamReady || flying.Count > 0) return;

            OnShiftMiniCard doctor = FindLatest(synergy.ReadyDoctor);
            OnShiftMiniCard nurse = FindLatest(synergy.ReadyNurse);
            if (doctor == null || nurse == null) return;

            linkA = doctor;
            linkA.SetGlow(true, TeamColour);
            if (nurse != doctor)
            {
                linkB = nurse;
                linkB.SetGlow(true, TeamColour);
                DrawLine(linkA.TopCentre, linkB.TopCentre);
            }

            if (hovered == linkA || hovered == linkB) ShowPreview(hovered);
            ShowTipOnce((linkA.transform.position + (linkB != null ? linkB.transform.position : linkA.transform.position)) * 0.5f);
        }

        private void ClearTeamLink()
        {
            if (linkA != null) linkA.SetGlow(false, Color.clear);
            if (linkB != null) linkB.SetGlow(false, Color.clear);
            bool wasHovered = hovered != null && (hovered == linkA || hovered == linkB);
            linkA = linkB = null;
            if (teamLine != null) teamLine.enabled = false;
            if (wasHovered) ShowPreview(hovered);
        }

        private OnShiftMiniCard FindLatest(ActionCardSO card)
        {
            if (card == null) return null;
            for (int i = active.Count - 1; i >= 0; i--)
                if (active[i].Card == card) return active[i];
            return null;
        }

        private void BuildTeamLine()
        {
            var go = new GameObject("TeamLink");
            go.transform.SetParent(transform, false);
            teamLine = go.AddComponent<LineRenderer>();
            teamLine.useWorldSpace = true;
            teamLine.positionCount = LineSegments + 1;
            teamLine.widthMultiplier = LineWidth;
            teamLine.numCapVertices = 4;
            teamLine.numCornerVertices = 2;
            teamLine.alignment = LineAlignment.View;
            teamLine.textureMode = LineTextureMode.Stretch;
            if (spriteMaterial != null) teamLine.sharedMaterial = spriteMaterial;
            teamLine.shadowCastingMode = ShadowCastingMode.Off;
            teamLine.receiveShadows = false;
            teamLine.sortingLayerID = rowLayerId;
            teamLine.sortingOrder = LineSortingOrder;
            teamLine.startColor = teamLine.endColor = TeamColour;
            teamLine.enabled = false;
        }

        /// <summary>A shallow arc from token top to token top, so it reads as a link rather than an underline.</summary>
        private void DrawLine(Vector3 from, Vector3 to)
        {
            from.z = to.z = RowZ;
            for (int i = 0; i <= LineSegments; i++)
            {
                float t = i / (float)LineSegments;
                Vector3 p = Vector3.Lerp(from, to, t);
                p.y += Mathf.Sin(t * Mathf.PI) * LineArcHeight;
                linePoints[i] = p;
            }
            teamLine.SetPositions(linePoints);
            teamLine.enabled = true;
        }

        private static void ShowTipOnce(Vector3 worldPosition)
        {
            if (PlayerPrefs.GetInt(TipPrefsKey, 0) != 0) return;
            PlayerPrefs.SetInt(TipPrefsKey, 1);
            PlayerPrefs.Save();
            GameFeedback.ShowAt(TeamTip, worldPosition + Vector3.up * 1.4f, GameFeedback.CareColour);
        }

        // -------------------------------------------------------------------------
        // Clock-off
        // -------------------------------------------------------------------------

        /// <summary>End Shift: the tokens leave the row and fly, one after another, to the discard counter.</summary>
        private void HandleClockingOff(IReadOnlyList<ActionCardSO> pile)
        {
            ClearHover();
            ClearTeamLink();
            FinishFlight(); // never expected, but a second clock-off mid-flight must not strand tokens

            for (int i = 0; i < active.Count; i++)
            {
                OnShiftMiniCard mini = active[i];
                mini.SetInteractive(false);
                mini.SetSortingOrder(FlyingSortingOrder);
                flying.Add(mini);
                flyFrom.Add(mini.transform.position);
            }
            // Detached: the empty OnOnShiftChanged that follows finds nothing left to release.
            active.Clear();

            if (flying.Count == 0)
            {
                clockOffEndTime = 0f;
                return;
            }

            flyTarget = DiscardCounterWorldPosition();
            flyStartTime = Time.unscaledTime;
            clockOffEndTime = flyStartTime + (flying.Count - 1) * FlyStagger + FlyDuration;
        }

        private void UpdateFlight()
        {
            float elapsed = Time.unscaledTime - flyStartTime;
            bool allLanded = true;
            for (int i = 0; i < flying.Count; i++)
            {
                float t = Mathf.Clamp01((elapsed - i * FlyStagger) / FlyDuration);
                if (t < 1f) allLanded = false;
                float eased = t * t * t; // ease-in: leave gently, land fast
                OnShiftMiniCard mini = flying[i];
                if (mini.gameObject.activeSelf) mini.transform.position = Vector3.Lerp(flyFrom[i], flyTarget, eased);
                if (t >= 1f && mini.gameObject.activeSelf) mini.gameObject.SetActive(false); // landed: hide until released
            }
            if (allLanded) FinishFlight();
        }

        private void FinishFlight()
        {
            for (int i = 0; i < flying.Count; i++) pool.Release(flying[i]);
            flying.Clear();
            flyFrom.Clear();
        }

        /// <summary>The HUD discard counter (bottom left) in world space at the row's depth; a bottom-left fallback without it.</summary>
        private Vector3 DiscardCounterWorldPosition()
        {
            Camera cam = CameraUtil.Main;
            if (cam == null) return new Vector3(-RowHalfWidth, -7f, RowZ);

            Vector3 screen;
            TextMeshProUGUI counter = hud != null ? hud.discardCountText : null;
            if (counter != null && counter.isActiveAndEnabled)
            {
                // Main_Canvas is Screen Space Overlay, so its world corners are screen pixels.
                counter.rectTransform.GetWorldCorners(cornerBuffer);
                screen = (cornerBuffer[0] + cornerBuffer[2]) * 0.5f;
            }
            else
            {
                screen = new Vector3(Screen.width * 0.1f, Screen.height * 0.08f, 0f);
            }
            screen.z = RowZ - cam.transform.position.z;
            Vector3 world = cam.ScreenToWorldPoint(screen);
            world.z = RowZ;
            return world;
        }

        /// <summary>A white sprite with a 1 px border, so it 9-slices to any size without scaling a Transform.</summary>
        private static Sprite WhiteSprite
        {
            get
            {
                if (whiteSprite == null)
                {
                    Texture2D tex = Texture2D.whiteTexture;
                    whiteSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                        tex.width, 0, SpriteMeshType.FullRect, Vector4.one);
                    whiteSprite.name = "OnShiftRowWhite";
                }
                return whiteSprite;
            }
        }
    }
}
