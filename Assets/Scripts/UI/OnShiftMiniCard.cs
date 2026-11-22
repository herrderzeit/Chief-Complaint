using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
using ChiefComplaint.Cards.Data;
using ChiefComplaint.Cards.Interaction;

namespace ChiefComplaint.UI
{
    /// <summary>
    /// A small token in the On Shift row for one card played this shift. Built entirely from code (no prefab):
    /// a type-tinted card face sized through <see cref="SpriteRenderer.size"/> (never a Transform scale), a type
    /// colour strip with the type icon, a short name and, when the card is half of a ready Team Assessment, a
    /// pulsing glow. Pooled by <see cref="OnShiftRow"/>; receives hover and clicks through <see cref="BoardPointer"/>.
    /// </summary>
    public class OnShiftMiniCard : MonoBehaviour, IBoardPointerHandler
    {
        /// <summary>World size of a mini card: 35% of a full 3.2 x 4.2 card.</summary>
        public static readonly Vector2 Size = new Vector2(1.12f, 1.47f);

        private static readonly Vector2 StripSize = new Vector2(1.12f, 0.30f);
        private static readonly Vector2 GlowSize = new Vector2(1.36f, 1.71f);
        private static readonly Vector2 ArtSize = new Vector2(0.92f, 0.62f);
        private static readonly Color FaceShade = new Color(0.78f, 0.78f, 0.78f, 1f);
        private static readonly Color StripShade = new Color(0.1f, 0.12f, 0.18f, 0.92f);
        private static readonly Color NameColour = new Color(0.96f, 0.97f, 0.99f, 1f);

        // Inner orders inside the token's own SortingGroup.
        private const int GlowOrder = 0;
        private const int FaceOrder = 1;
        private const int ArtOrder = 2;
        private const int StripOrder = 3;
        private const int IconOrder = 4;
        private const int NameOrder = 5;

        private OnShiftRow owner;
        private SpriteRenderer glow, face, art, strip, icon;
        private TextMeshPro nameText;
        private SortingGroup sortingGroup;
        private BoxCollider2D box;
        private Color glowColour;

        /// <summary>The card this token stands for.</summary>
        public ActionCardSO Card { get; private set; }

        /// <summary><c>true</c> while this token is half of a ready Team Assessment pair.</summary>
        public bool Glowing { get; private set; }

        /// <summary>Builds the token's renderers once; the pool reuses them.</summary>
        public static OnShiftMiniCard Create(OnShiftRow owner, Transform parent, Material material, Sprite faceSprite,
            Sprite whiteSprite, TMP_FontAsset font, int sortingLayerId, int sortingOrder)
        {
            var go = new GameObject("OnShiftMini");
            go.transform.SetParent(parent, false);
            var mini = go.AddComponent<OnShiftMiniCard>();
            mini.owner = owner;

            mini.sortingGroup = go.AddComponent<SortingGroup>();
            mini.sortingGroup.sortingLayerID = sortingLayerId;
            mini.sortingGroup.sortingOrder = sortingOrder;

            mini.box = go.AddComponent<BoxCollider2D>();
            mini.box.size = Size;

            mini.glow = MakeSprite(go.transform, "Glow", whiteSprite, GlowSize, Vector3.zero, material, GlowOrder);
            mini.glow.gameObject.SetActive(false);
            mini.face = MakeSprite(go.transform, "Face", faceSprite != null ? faceSprite : whiteSprite, Size, Vector3.zero, material, FaceOrder);
            mini.art = MakeSprite(go.transform, "Art", whiteSprite, ArtSize, new Vector3(0f, -0.2f, -0.01f), material, ArtOrder);
            mini.art.gameObject.SetActive(false);
            mini.strip = MakeSprite(go.transform, "TypeStrip", whiteSprite, StripSize, new Vector3(0f, Size.y * 0.5f - StripSize.y * 0.5f, -0.01f), material, StripOrder);
            mini.icon = MakeSprite(go.transform, "TypeIcon", whiteSprite, new Vector2(0.22f, 0.22f), new Vector3(-Size.x * 0.5f + 0.17f, Size.y * 0.5f - StripSize.y * 0.5f, -0.02f), material, IconOrder);
            // One layer for every child, so the inner orders alone decide the stacking inside the group.
            foreach (var sr in go.GetComponentsInChildren<SpriteRenderer>(true)) sr.sortingLayerID = sortingLayerId;

            var textGO = new GameObject("Name", typeof(TextMeshPro));
            textGO.transform.SetParent(go.transform, false);
            textGO.transform.localPosition = new Vector3(0f, 0.12f, -0.02f);
            mini.nameText = textGO.GetComponent<TextMeshPro>();
            if (font != null) mini.nameText.font = font;
            mini.nameText.rectTransform.sizeDelta = new Vector2(Size.x - 0.12f, 0.62f);
            mini.nameText.fontSize = 1.35f;
            mini.nameText.fontStyle = FontStyles.Bold;
            mini.nameText.alignment = TextAlignmentOptions.Center;
            mini.nameText.textWrappingMode = TextWrappingModes.Normal;
            // Truncate, not Ellipsis: the card fonts may lack the "…" glyph.
            mini.nameText.overflowMode = TextOverflowModes.Truncate;
            mini.nameText.color = NameColour;
            mini.nameText.raycastTarget = false;
            var textRenderer = mini.nameText.GetComponent<MeshRenderer>();
            textRenderer.sortingLayerID = sortingLayerId;
            textRenderer.sortingOrder = NameOrder;

            go.SetActive(false);
            return mini;
        }

        private static SpriteRenderer MakeSprite(Transform parent, string name, Sprite sprite, Vector2 size, Vector3 localPos,
            Material material, int order)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            child.transform.localPosition = localPos;
            var sr = child.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            if (material != null) sr.sharedMaterial = material;
            sr.drawMode = SpriteDrawMode.Sliced;
            sr.size = size;
            sr.sortingOrder = order;
            return sr;
        }

        /// <summary>Shows <paramref name="card"/> on this token.</summary>
        public void Bind(ActionCardSO card, CardTypeIconsSO typeIcons)
        {
            Card = card;
            Color typeColour = CardTypeIconsSO.GetTypeColor(card.cardType);
            face.color = typeColour * FaceShade;
            strip.color = StripShade;

            Sprite typeSprite = typeIcons != null ? typeIcons.GetIcon(card.cardType) : null;
            icon.gameObject.SetActive(typeSprite != null);
            if (typeSprite != null)
            {
                icon.sprite = typeSprite;
                icon.size = new Vector2(0.22f, 0.22f);
                icon.color = typeColour;
            }

            art.gameObject.SetActive(card.cardArt != null);
            if (card.cardArt != null)
            {
                art.sprite = card.cardArt;
                art.size = ArtSize;
            }

            nameText.text = card.cardName;
            nameText.rectTransform.localPosition = new Vector3(0f, card.cardArt != null ? 0.18f : -0.08f, -0.02f);
            SetGlow(false, Color.clear);
            SetInteractive(true);
        }

        /// <summary>Turns the Team Assessment glow on or off.</summary>
        public void SetGlow(bool on, Color colour)
        {
            Glowing = on;
            glowColour = colour;
            glow.gameObject.SetActive(on);
            if (on) glow.color = colour;
        }

        /// <summary>Pulses the glow; <paramref name="pulse"/> runs 0..1. Called by the row, so idle tokens cost nothing.</summary>
        public void Pulse(float pulse)
        {
            if (!Glowing) return;
            Color c = glowColour;
            c.a = Mathf.Lerp(0.35f, 0.95f, pulse);
            glow.color = c;
        }

        /// <summary>A flying (clocking-off) token takes no hover or clicks.</summary>
        public void SetInteractive(bool on) => box.enabled = on;

        /// <summary>Sorting order of the token's group (raised slightly while it flies to the discard pile).</summary>
        public void SetSortingOrder(int order) => sortingGroup.sortingOrder = order;

        /// <summary>World position of the token's top edge, centred.</summary>
        public Vector3 TopCentre => transform.position + new Vector3(0f, Size.y * 0.5f, 0f);

        // -------------------------------------------------------------------------
        // Pointer (IBoardPointerHandler, dispatched by BoardPointer)
        // -------------------------------------------------------------------------

        public void PointerEnter()
        {
            if (owner != null) owner.HandleMiniHovered(this);
        }

        public void PointerExit()
        {
            if (owner != null) owner.HandleMiniExited(this);
        }

        public void PointerUp()
        {
            // A click is press and release on the same token; BoardPointer sends PointerUp to the pressed object.
            if (owner != null) owner.HandleMiniClicked(this);
        }
    }
}
