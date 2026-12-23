using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Small helpers for building uGUI from code.
internal static class Ui
{
    internal static readonly Color PanelBg = new Color(0.05f, 0.07f, 0.08f, 0.94f);
    internal static readonly Color FieldBg = new Color(0.11f, 0.13f, 0.15f, 1f);
    internal static readonly Color RowBg = new Color(0.14f, 0.17f, 0.19f, 1f);
    internal static readonly Color RowAltBg = new Color(0.12f, 0.145f, 0.165f, 1f);
    internal static readonly Color BoxBg = new Color(0.24f, 0.31f, 0.34f, 1f);
    internal static readonly Color Accent = new Color(0.30f, 0.62f, 0.40f, 1f);
    internal static readonly Color Danger = new Color(0.62f, 0.22f, 0.20f, 1f);
    internal static readonly Color Warn = new Color(0.85f, 0.55f, 0.24f, 1f);
    internal static readonly Color Text = new Color(0.90f, 0.93f, 0.92f, 1f);
    internal static readonly Color Dim = new Color(0.60f, 0.66f, 0.66f, 1f);
    internal static readonly Color Off = new Color(0.46f, 0.47f, 0.49f, 1f); // units that cannot be added now

    internal static TMP_FontAsset Font;

    private static Sprite triangle;

    // An upward-pointing triangle, drawn once. Rotate it to point down.
    internal static Sprite Triangle()
    {
        if (triangle != null) return triangle;
        const int size = 32;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < size; y++)
        {
            // Row y (bottom = 0) is filled across a width that shrinks to a point at the top.
            float half = (size - y) * 0.5f;
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Abs(x + 0.5f - size * 0.5f);
                float a = Mathf.Clamp01(half - d + 0.5f);
                tex.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        }
        tex.Apply();
        triangle = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        return triangle;
    }

    internal static RectTransform Make(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        return rt;
    }

    internal static void Stretch(RectTransform rt, float left, float right, float top, float bottom)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
    }

    internal static Image Background(RectTransform rt, Color color)
    {
        Image img = rt.gameObject.AddComponent<Image>();
        img.color = color;
        return img;
    }

    internal static LayoutElement Size(Component c, float width, float height, float flexWidth, float flexHeight)
    {
        LayoutElement le = c.gameObject.GetComponent<LayoutElement>();
        if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
        if (width >= 0) { le.preferredWidth = width; le.minWidth = width; }
        if (height >= 0) { le.preferredHeight = height; le.minHeight = height; }
        le.flexibleWidth = flexWidth;
        le.flexibleHeight = flexHeight;
        return le;
    }

    internal static TextMeshProUGUI Label(Transform parent, string text, float size, Color color, TextAlignmentOptions align)
    {
        RectTransform rt = Make("Text", parent);
        TextMeshProUGUI t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (Font != null) t.font = Font;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    private static Material plain;
    private static TMP_FontAsset plainFont;

    // The game's font material makes text more than twice as bright, with a green glow, so greys come out
    // light green. This draws the text in just the colour it was given.
    internal static TextMeshProUGUI Plain(TextMeshProUGUI t)
    {
        if (plain == null || plainFont != t.font)
        {
            if (plain != null) UnityEngine.Object.Destroy(plain);
            plain = new Material(t.font.material);
            plain.SetColor("_FaceColor", Color.white);
            plain.DisableKeyword("GLOW_ON");
            plainFont = t.font;
        }
        t.fontSharedMaterial = plain;
        return t;
    }

    internal static HorizontalLayoutGroup Row(RectTransform rt, float spacing, int padX)
    {
        HorizontalLayoutGroup h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
        h.spacing = spacing;
        h.padding = new RectOffset(padX, padX, 0, 0);
        h.childAlignment = TextAnchor.MiddleLeft;
        h.childControlWidth = true;
        h.childControlHeight = true;
        h.childForceExpandWidth = false;
        h.childForceExpandHeight = true;
        return h;
    }

    internal static VerticalLayoutGroup Column(RectTransform rt, float spacing, int pad)
    {
        VerticalLayoutGroup v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
        v.spacing = spacing;
        v.padding = new RectOffset(pad, pad, pad, pad);
        v.childControlWidth = true;
        v.childControlHeight = true;
        v.childForceExpandWidth = true;
        v.childForceExpandHeight = false;
        return v;
    }

    internal static Button Button(RectTransform rt, Color color, UnityAction onClick, bool interactable = true)
    {
        Image img = Background(rt, Color.white);
        Button b = rt.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        b.interactable = interactable;
        // A new button is white and fades to its colours. The panel rebuilds its rows on every change,
        // so that showed as a white flash. Set the colours with no fade first, then allow fades for hovering.
        Tint(b, color, 0f);
        Tint(b, color);
        b.onClick.AddListener(onClick);
        return b;
    }

    internal static void Tint(Button b, Color color, float fade = 0.06f)
    {
        ColorBlock cb = b.colors;
        cb.normalColor = color;
        cb.highlightedColor = Color.Lerp(color, Color.white, 0.18f);
        cb.selectedColor = color;
        cb.pressedColor = Color.Lerp(color, Color.white, 0.32f);
        cb.disabledColor = new Color(color.r, color.g, color.b, 0.35f);
        cb.colorMultiplier = 1f;
        cb.fadeDuration = fade;
        b.colors = cb;
    }

    internal static Button TextButton(Transform parent, string text, Color color, float width, UnityAction onClick, bool interactable = true)
    {
        RectTransform rt = Make("Button", parent);
        Button b = Button(rt, color, onClick, interactable);
        TextMeshProUGUI t = Label(rt, text, 13, Text, TextAlignmentOptions.Center);
        Stretch(t.rectTransform, 4, 4, 0, 0);
        Size(b, width, -1, width < 0 ? 1 : 0, 0);
        return b;
    }

    internal static TMP_InputField Input(Transform parent, string placeholder, UnityAction<string> onChanged)
    {
        RectTransform rt = Make("Search", parent);
        rt.gameObject.SetActive(false); // wire everything up before the field wakes
        Image bg = Background(rt, FieldBg);
        TMP_InputField field = rt.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = bg;

        RectTransform area = Make("Text Area", rt);
        Stretch(area, 8, 8, 2, 2);
        area.gameObject.AddComponent<RectMask2D>();

        TextMeshProUGUI ph = Label(area, placeholder, 14, Dim, TextAlignmentOptions.MidlineLeft);
        ph.fontStyle = FontStyles.Italic;
        Stretch(ph.rectTransform, 0, 0, 0, 0);
        TextMeshProUGUI text = Label(area, "", 14, Text, TextAlignmentOptions.MidlineLeft);
        Stretch(text.rectTransform, 0, 0, 0, 0);

        field.textViewport = area;
        field.textComponent = text;
        field.placeholder = ph;
        if (Font != null) field.fontAsset = Font;
        field.lineType = TMP_InputField.LineType.SingleLine;
        field.onValueChanged.AddListener(onChanged);
        rt.gameObject.SetActive(true);
        return field;
    }

    // A vertical list that scrolls. Rows go in the returned content.
    internal static RectTransform Scroll(Transform parent, out ScrollRect scroll)
    {
        RectTransform view = Make("Scroll", parent);
        Background(view, FieldBg);
        view.gameObject.AddComponent<RectMask2D>();
        scroll = view.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24f;

        RectTransform content = Make("Content", view);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1);
        content.offsetMin = Vector2.zero;
        content.offsetMax = Vector2.zero;
        Column(content, 1, 0);
        ContentSizeFitter fit = content.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = view;
        scroll.content = content;
        return content;
    }

    // How far, in world space, rt must move to be fully inside the canvas.
    internal static Vector3 Overflow(RectTransform rt)
    {
        Canvas canvas = rt.GetComponentInParent<Canvas>();
        if (canvas == null) return Vector3.zero;
        Vector3[] c = new Vector3[4], p = new Vector3[4];
        ((RectTransform)canvas.rootCanvas.transform).GetWorldCorners(c);
        rt.GetWorldCorners(p);
        Vector3 shift = Vector3.zero;
        if (p[2].x > c[2].x) shift.x = c[2].x - p[2].x;
        if (p[0].x + shift.x < c[0].x) shift.x = c[0].x - p[0].x;
        if (p[0].y < c[0].y) shift.y = c[0].y - p[0].y;
        if (p[2].y + shift.y > c[2].y) shift.y = c[2].y - p[2].y;
        return shift;
    }

    internal static void ClearChildren(Transform t)
    {
        for (int i = t.childCount - 1; i >= 0; i--)
        {
            GameObject child = t.GetChild(i).gameObject;
            child.SetActive(false);
            UnityEngine.Object.Destroy(child);
        }
    }
}

// Drag the panel by its title bar.
internal class DragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    internal RectTransform Target;
    internal Action OnDropped;

    public void OnBeginDrag(PointerEventData e) { }

    public void OnDrag(PointerEventData e)
    {
        RectTransform parent = Target.parent as RectTransform;
        if (parent == null) return;
        Vector2 from, to;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position - e.delta, e.pressEventCamera, out from)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, e.position, e.pressEventCamera, out to))
            Target.anchoredPosition += to - from;
    }

    public void OnEndDrag(PointerEventData e)
    {
        if (OnDropped != null) OnDropped();
    }
}
