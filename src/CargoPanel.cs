using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The replacement cargo menu. It lives on the game's own cargo menu object, so the
// game shows, hides and destroys it along with that menu. Units are added and
// removed through the same calls the stock buttons use: nothing here is networked.
internal class CargoPanel : MonoBehaviour
{
    private static readonly Field<UnitCargo> CargoRef = new Field<UnitCargo>("unitCargo");
    private static readonly Field<Airbase> AirbaseRef = new Field<Airbase>("airbase");
    private static readonly Field<Dictionary<VehicleDefinition, int>> RequestedRef = new Field<Dictionary<VehicleDefinition, int>>("requestedVehicles");
    private static readonly Field<TMP_Text> AddTextRef = new Field<TMP_Text>("addText");

    // Reads one of the game menu's private fields.
    private sealed class Field<T>
    {
        private readonly System.Reflection.FieldInfo info;
        internal Field(string name) { info = AccessTools.Field(typeof(CargoManagerUI), name); }
        internal T this[CargoManagerUI owner] { get { return (T)info.GetValue(owner); } }
    }

    private const float Width = 460f;
    private const float EndWidth = 14f; // room for TAIL and NOSE beside the hold layout
    private const float HoldLength = Width - 16f - 2f * EndWidth, HoldWidth = 142f; // the most room the hold layout may take
    private const float KeyRow = 15f, KeyHeight = 4f * KeyRow + 12f;
    private const float MassCol = 70f, InfoCol = 74f, ActCol = 26f, CountCol = 34f;
    private const string AirdropMark = "<color=#7fcf9f>^</color> ";

    // Filters stay as they were when the menu is opened again.
    private static string search = "";
    private static Category category = Category.All;
    private static SortKey sortKey = SortKey.Name;
    private static bool descending;
    private static bool airdropOnly;
    private static bool roomOnly;

    private static readonly System.Reflection.FieldInfo PackerField = AccessTools.Field(typeof(UnitCargo), "rectPacker");

    // The game's own rule for what can be loaded: kind of unit, size, weight, vehicle depot and stock.
    private static readonly System.Reflection.MethodInfo FitMethod = AccessTools.Method(typeof(CargoManagerUI), "GetUnitsThatFit");

    private enum InfoMode { None, Stock, Price }

    private CargoManagerUI cui;
    private RectTransform root;
    private TextMeshProUGUI massLabel, loadedLabel, hintLabel, emptyLabel;
    private RectTransform chips, header, list, hold, manifest, key;
    private Button airdropButton, roomButton, clearButton;
    private TMP_InputField searchField;
    private readonly TypingGuard typing = new TypingGuard();
    private bool dirty = true, placed;
    private Canvas front; // only while the panel is in front of the chat and kill feed
    private ChatBox chat;
    private bool chatOpen;
    private InfoCard card;
    private UnitDefinition infoUnit, infoShown; // under the pointer, and on the card
    private bool infoLeaving, infoSettle;
    private float infoAt;
    private InfoMode infoMode;
    private bool noDepot; // without a vehicle depot the base can load supplies but no vehicles
    private string hint = "";

    // The boxes in the hold, and the one being dragged with the layouts it can lead to.
    private RectTransform floor;
    private readonly List<HoldBox> boxes = new List<HoldBox>();
    private HoldBox dragged;
    private HoldLayouts layouts;
    private HoldLayout landing;
    private List<UnitDefinition> dragTypes; // the units layouts writes as 'A', 'B' and so on
    private RectTransform ghost;
    private Vector2 grab;
    private string choices; // which drops the dragged unit can have, if not all

    internal static CargoPanel Attach(CargoManagerUI cui)
    {
        CargoPanel panel = cui.GetComponent<CargoPanel>();
        if (panel == null)
        {
            panel = cui.gameObject.AddComponent<CargoPanel>();
            panel.cui = cui;
            panel.Build();
        }
        return panel;
    }

    internal void MarkAllDirty()
    {
        dirty = true;
    }

    internal void SetHint(string text)
    {
        hint = text ?? "";
        if (hintLabel == null) return;
        // The hint takes the place of the key while there is one.
        hintLabel.text = hint;
        key.gameObject.SetActive(hint.Length == 0);
    }

    private void OnEnable()
    {
        placed = false;
        dirty = true;
    }

    private void OnDisable()
    {
        if (card != null) HideCard();
        StopDrag();
        typing.Release(); // the menu can close with the search box still in use
    }

    private void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
    }

    private void LateUpdate()
    {
        if (root == null) return;
        typing.Update(searchField.isFocused);
        // Boxes are rebuilt on a refresh, so it waits while one is being dragged.
        if (dirty && dragged == null)
        {
            dirty = false;
            try { Refresh(); }
            catch (System.Exception e) { CargoManagerPlusPlugin.Log.LogError(e); }
        }
        if (!placed)
        {
            placed = true;
            Lower(); // each time the menu opens it starts behind the messages, so they can be read
            Place();
        }
        UpdateFront();
        UpdateInfo();
    }

    // ---------- layout ----------

    private void Build()
    {
        if (Ui.Font == null)
        {
            TMP_Text addText = AddTextRef[cui];
            if (addText != null) Ui.Font = addText.font;
        }

        HideStockWindow();
        root = Ui.Make("CargoManagerPlus", cui.transform);
        root.anchorMin = root.anchorMax = new Vector2(1, 1);
        root.pivot = new Vector2(0, 1);
        root.sizeDelta = new Vector2(Width, CargoManagerPlusPlugin.PanelHeight.Value + HoldWidth + KeyHeight - 30);
        LayoutElement ignore = root.gameObject.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;
        Ui.Background(root, Ui.PanelBg);
        Ui.Column(root, 6, 8);

        // Title bar, also the drag handle.
        RectTransform title = Ui.Make("Title", root);
        Ui.Background(title, new Color(1, 1, 1, 0.04f));
        Ui.Row(title, 6, 6);
        Ui.Size(title, -1, 26, 1, 0);
        TextMeshProUGUI titleText = Ui.Label(title, "CARGO", 15, Ui.Text, TextAlignmentOptions.MidlineLeft);
        titleText.fontStyle = FontStyles.Bold;
        Ui.Size(titleText, -1, -1, 1, 0);
        massLabel = Ui.Label(title, "", 13, Ui.Dim, TextAlignmentOptions.MidlineRight);
        Ui.Size(massLabel, 160, -1, 0, 0);
        DragHandle drag = title.gameObject.AddComponent<DragHandle>();
        drag.Target = root;
        drag.OnDropped = SavePosition;

        // Search and airdrop filter.
        RectTransform searchRow = Ui.Make("SearchRow", root);
        Ui.Row(searchRow, 6, 0);
        Ui.Size(searchRow, -1, 28, 1, 0);
        searchField = Ui.Input(searchRow, "Search units...", OnSearch);
        searchField.text = search;
        Ui.Size(searchField, -1, -1, 1, 0);
        Ui.TextButton(searchRow, "x", Ui.RowBg, 28, ClearSearch);
        airdropButton = Ui.TextButton(searchRow, "Airdrop only", Ui.RowBg, 92, ToggleAirdrop);
        roomButton = Ui.TextButton(searchRow, "Fits now", Ui.RowBg, 72, ToggleRoom);

        // Category chips.
        chips = Ui.Make("Categories", root);
        GridLayoutGroup grid = chips.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2((Width - 16 - 3 * 4) / 4f, 22);
        grid.spacing = new Vector2(4, 4);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 4;

        // Column headers sort the list.
        header = Ui.Make("Header", root);
        Ui.Row(header, 2, 6);
        Ui.Size(header, -1, 20, 1, 0);

        ScrollRect scroll;
        list = Ui.Scroll(root, out scroll);
        Ui.Size(scroll, -1, 120, 1, 1.6f);

        // Loaded cargo.
        RectTransform loadedRow = Ui.Make("LoadedRow", root);
        Ui.Row(loadedRow, 6, 0);
        Ui.Size(loadedRow, -1, 24, 1, 0);
        loadedLabel = Ui.Label(loadedRow, "LOADED", 14, Ui.Text, TextAlignmentOptions.MidlineLeft);
        loadedLabel.fontStyle = FontStyles.Bold;
        Ui.Size(loadedLabel, -1, -1, 1, 0);
        clearButton = Ui.TextButton(loadedRow, "Clear all", Ui.Danger, 84, ClearAll);

        hold = Ui.Make("Hold", root);
        Ui.Size(hold, -1, HoldWidth, 1, 0);

        manifest = Ui.Scroll(root, out scroll);
        Ui.Size(scroll, -1, 80, 1, 1f);

        RectTransform foot = Ui.Make("Foot", root);
        Ui.Background(foot, Ui.FieldBg).raycastTarget = false;
        Ui.Size(foot, -1, KeyHeight, 1, 0);
        BuildKey(foot);
        hintLabel = Ui.Label(foot, "", 12, Ui.Dim, TextAlignmentOptions.MidlineLeft);
        Ui.Stretch(hintLabel.rectTransform, 8, 8, 4, 4);
        hintLabel.textWrappingMode = TextWrappingModes.Normal;
        hintLabel.enableAutoSizing = true;
        hintLabel.fontSizeMin = 8;
        hintLabel.fontSizeMax = 12;

        card = new InfoCard(root, root); // inside the panel, so it comes to the front with it
    }

    // What the mouse does on the left, what the marks and colours mean on the right.
    private void BuildKey(RectTransform foot)
    {
        key = Ui.Make("Key", foot);
        Ui.Stretch(key, 8, 8, 6, 6);
        KeyLine(0, false, "Click unit", Ui.Text, "Add it");
        KeyLine(1, false, "Click box", Ui.Text, "Remove it");
        KeyLine(2, false, "Drag box", Ui.Text, "Change drop order");
        KeyLine(3, false, "Hover unit", Ui.Text, "See its stats");
        KeyLine(0, true, "<color=#ffd27f>1 2 3</color>", Ui.Text, "Drop order, 1 drops first");
        KeyLine(1, true, AirdropMark, Ui.Text, "Can be airdropped");
        // These two are drawn the way the list draws them.
        Ui.Plain(KeyLine(2, true, "Grey", Ui.Off, "Can't be added right now"));
        Ui.Plain(KeyLine(3, true, "Orange", Ui.Warn, "Reason (no orange = no room)"));
    }

    private TextMeshProUGUI KeyLine(int row, bool right, string mark, Color color, string meaning)
    {
        const float RightHalf = 188f;
        float left = right ? RightHalf : 0f, gap = right ? 48f : 70f, end = right ? Width - 32f : RightHalf;
        TextMeshProUGUI label = Ui.Label(key, mark, 12, color, TextAlignmentOptions.MidlineLeft);
        KeyPlace(label, row, left, gap);
        KeyPlace(Ui.Plain(Ui.Label(key, meaning, 12, Ui.Dim, TextAlignmentOptions.MidlineLeft)), row, left + gap, end - left - gap);
        return label;
    }

    private static void KeyPlace(TextMeshProUGUI label, int row, float left, float width)
    {
        RectTransform rt = label.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(left, -row * KeyRow);
        rt.sizeDelta = new Vector2(width, KeyRow);
    }

    // ---------- in front of the messages ----------

    // Chat and the kill feed are on a canvas of their own that covers this menu and takes its clicks.
    // A click anywhere on the panel, even on a message over it, brings the panel in front of them.
    // This runs in LateUpdate, after the event system, so that click still reaches the button it was on.
    private void UpdateFront()
    {
        bool wasOpen = chatOpen;
        chatOpen = chat != null && chat.isActiveAndEnabled;
        // Opening the chat puts the panel back, or it would cover what is being typed.
        if (front != null && chatOpen && !wasOpen) Lower();
        else if (front == null && Input.GetMouseButtonDown(0)
            && RectTransformUtility.RectangleContainsScreenPoint(root, Input.mousePosition, null)) Raise();
    }

    private void Raise()
    {
        GameplayUI ui = SceneSingleton<GameplayUI>.i;
        Canvas below = root.GetComponentInParent<Canvas>();
        if (ui == null || ui.chatCanvas == null || below == null) return;
        if (chat == null) chat = ui.chatCanvas.GetComponentInChildren<ChatBox>(true);
        chatOpen = chat != null && chat.isActiveAndEnabled;
        front = root.gameObject.AddComponent<Canvas>();
        front.additionalShaderChannels = below.rootCanvas.additionalShaderChannels;
        front.overrideSorting = true;
        // Just above the messages. The map and the pause menu are higher and stay on top.
        front.sortingOrder = Mathf.Max(ui.chatCanvas.sortingOrder, below.rootCanvas.sortingOrder) + 1;
        root.gameObject.AddComponent<GraphicRaycaster>();
    }

    private void Lower()
    {
        if (front == null) return;
        StopDrag();
        // Switched off and on, so everything on the panel finds its way back to the game's canvas.
        root.gameObject.SetActive(false);
        DestroyImmediate(root.GetComponent<GraphicRaycaster>()); // needs the canvas, so it goes first
        DestroyImmediate(front);
        front = null;
        root.gameObject.SetActive(true);
    }

    // Saved offsets are measured from here: just right of the game's hidden window.
    private static readonly Vector2 Origin = new Vector2(8, 0);

    // Where the game's window would be, with the same bottom edge, unless it has been dragged.
    private void Place()
    {
        Vector2 offset = new Vector2(CargoManagerPlusPlugin.OffsetX.Value, CargoManagerPlusPlugin.OffsetY.Value);
        Rect stock = ((RectTransform)cui.transform).rect;
        root.anchoredPosition = offset != Vector2.zero ? Origin + offset
            : new Vector2(-stock.width, root.rect.height - stock.height);
        KeepClear();
    }

    private void SavePosition()
    {
        KeepClear();
        Vector2 offset = root.anchoredPosition - Origin;
        CargoManagerPlusPlugin.OffsetX.Value = offset.x;
        CargoManagerPlusPlugin.OffsetY.Value = offset.y;
    }

    // Keep the panel on screen, and off the loadout row: its Manage Cargo button closes this menu.
    private void KeepClear()
    {
        if (GameManager.gameState != GameState.Editor)
        {
            Vector3[] stock = new Vector3[4], mine = new Vector3[4];
            ((RectTransform)cui.transform).GetWorldCorners(stock);
            root.GetWorldCorners(mine);
            if (mine[0].y < stock[0].y) root.position += new Vector3(0, stock[0].y - mine[0].y, 0);
        }
        root.position += Ui.Overflow(root);
    }

    // ---------- contents ----------

    private void Refresh()
    {
        UnitCargo cargo = CargoRef[cui];
        if (cargo == null) return;

        Airbase airbase = AirbaseRef[cui];
        FactionHQ hq = airbase != null ? airbase.CurrentHQ : null;
        bool editor = GameManager.gameState == GameState.Editor;
        infoMode = editor || hq == null ? InfoMode.None
            : CargoManagerPlusPlugin.ShowsPrice(hq) ? InfoMode.Price
            : InfoMode.Stock;
        noDepot = !editor && airbase != null && !airbase.HasVehicleDepot();

        massLabel.text = UnitConverter.WeightReading(cargo.currentMass) + " / " + UnitConverter.WeightReading(cargo.CargoLimits.massLimit);
        Ui.Tint(airdropButton, airdropOnly ? Ui.Accent : Ui.RowBg);
        Ui.Tint(roomButton, roomOnly ? Ui.Accent : Ui.RowBg);
        SetHint(hint);

        // Everything this hold could take when empty is listed, even with none in stock or no vehicle depot.
        // What cannot be added right now is dimmed.
        List<UnitDefinition> all = Listed(cargo);
        HashSet<UnitDefinition> addable = Addable(cargo);
        Dictionary<Category, int> counts = new Dictionary<Category, int>();
        List<UnitDefinition> shown = new List<UnitDefinition>();
        foreach (UnitDefinition def in all)
        {
            if (def == null || (airdropOnly && !def.IsAirdroppable) || !Catalog.Matches(def, search)) continue;
            if (roomOnly && !addable.Contains(def)) continue;
            // A unit can be in more than one category, but All counts it once.
            foreach (Category c in Catalog.Order)
            {
                if (!Catalog.IsIn(def, c)) continue;
                int n;
                counts.TryGetValue(c, out n);
                counts[c] = n + 1;
            }
            if (Catalog.IsIn(def, category)) shown.Add(def);
        }

        shown.Sort((a, b) => Catalog.Compare(a, b, sortKey, descending, SortValue));

        BuildChips(counts);
        BuildHeader();
        BuildList(cargo, shown, addable);
        BuildHold(cargo);
        BuildManifest(cargo, addable);
        if (card.Visible && infoUnit != null) FillCard();
    }

    // ---------- info card ----------

    internal void ShowInfo(UnitDefinition def)
    {
        // Wait a moment before opening, but switch at once if the card is already up.
        if (def != infoUnit) infoAt = Time.unscaledTime + (card.Visible ? 0f : 1f);
        infoUnit = def;
        infoLeaving = false;
    }

    internal void HideInfo(UnitDefinition def)
    {
        if (def != infoUnit || infoLeaving) return;
        // A short grace, so the card stays up while moving to the next row or when rows are rebuilt.
        infoLeaving = true;
        infoAt = Time.unscaledTime + 0.15f;
    }

    private void UpdateInfo()
    {
        if (infoUnit == null || dragged != null) return;
        if (infoLeaving)
        {
            if (Time.unscaledTime < infoAt) return;
            card.Hide();
            infoUnit = infoShown = null;
        }
        else if (infoShown != infoUnit && Time.unscaledTime >= infoAt)
        {
            FillCard();
        }
        else if (infoSettle)
        {
            // Text sizes are only certain a frame after the text is made.
            infoSettle = false;
            card.Place();
        }
    }

    private void HideCard()
    {
        card.Hide();
        infoUnit = infoShown = null;
        infoLeaving = false;
    }

    private void FillCard()
    {
        infoShown = infoUnit; // set first, so an error is logged once and not every frame
        infoSettle = true;
        try
        {
            card.Show(infoUnit, infoMode == InfoMode.Price ? UnitConverter.ValueReading(CargoManagerPlusPlugin.Price(infoUnit)) : null);
        }
        catch (System.Exception e) { CargoManagerPlusPlugin.Log.LogError(e); }
    }

    // The game's own window stays switched on, because the game talks to it and this panel sits
    // on it, but nothing of it is shown.
    private void HideStockWindow()
    {
        Image background = cui.GetComponent<Image>();
        if (background != null) background.enabled = false;
        foreach (Transform child in cui.transform) child.gameObject.SetActive(false);
    }

    private void BuildChips(Dictionary<Category, int> counts)
    {
        Ui.ClearChildren(chips);
        int shownChips = 0;
        foreach (Category c in Catalog.Order)
        {
            int n;
            counts.TryGetValue(c, out n);
            if (n == 0 && c != Category.All && c != category) continue;
            Category captured = c;
            Button b = Ui.TextButton(chips, Catalog.Label(c) + " <color=#9aa>" + n + "</color>",
                c == category ? Ui.Accent : Ui.RowBg, -1, () => { category = captured; dirty = true; });
            b.GetComponentInChildren<TextMeshProUGUI>().fontSize = 12;
            shownChips++;
        }
        int rows = (shownChips + 3) / 4;
        Ui.Size(chips, -1, rows * 22 + (rows - 1) * 4, 1, 0);
    }

    private void BuildHeader()
    {
        Ui.ClearChildren(header);
        HeaderButton("Unit", SortKey.Name, -1, TextAlignmentOptions.MidlineLeft);
        HeaderButton("Mass", SortKey.Mass, MassCol, TextAlignmentOptions.MidlineRight);
        string info = infoMode == InfoMode.Price ? "Price" : infoMode == InfoMode.Stock ? "Stock" : "Value";
        HeaderButton(info, SortKey.Info, InfoCol, TextAlignmentOptions.MidlineRight);
        RectTransform pad = Ui.Make("Pad", header);
        Ui.Size(pad, ActCol, -1, 0, 0);
    }

    private void HeaderButton(string text, SortKey key, float width, TextAlignmentOptions align)
    {
        RectTransform rt = Ui.Make(text, header);
        Ui.Button(rt, new Color(0, 0, 0, 0), () =>
        {
            if (sortKey == key) descending = !descending;
            else { sortKey = key; descending = false; }
            dirty = true;
        });
        bool active = sortKey == key;
        TextMeshProUGUI t = Ui.Label(rt, text, 12, active ? Ui.Text : Ui.Dim, align);
        // Leave room on the right for the arrow, so active and inactive headers line up.
        Ui.Stretch(t.rectTransform, 2, 14, 0, 0);
        if (active)
        {
            // Up: smallest (or A) at the top. Down: largest (or Z) at the top.
            RectTransform arrow = Ui.Make("Arrow", rt);
            Image img = arrow.gameObject.AddComponent<Image>();
            img.sprite = Ui.Triangle();
            img.color = Ui.Accent;
            img.raycastTarget = false;
            // Turned about its centre, so it stays put when it flips.
            arrow.pivot = new Vector2(0.5f, 0.5f);
            arrow.sizeDelta = new Vector2(9, 8);
            // Always just after the text: "Unit" is on the left of a wide column.
            bool leftAligned = align == TextAlignmentOptions.MidlineLeft;
            arrow.anchorMin = arrow.anchorMax = new Vector2(leftAligned ? 0 : 1, 0.5f);
            arrow.anchoredPosition = new Vector2(leftAligned ? 2 + t.preferredWidth + 8 : -6.5f, 0);
            arrow.localEulerAngles = new Vector3(0, 0, descending ? 180 : 0);
        }
        Ui.Size(rt, width, -1, width < 0 ? 1 : 0, 0);
    }

    private void BuildList(UnitCargo cargo, List<UnitDefinition> shown, HashSet<UnitDefinition> addable)
    {
        Ui.ClearChildren(list);
        float weightLeft = cargo.CargoLimits.massLimit - cargo.currentMass;
        if (shown.Count == 0)
        {
            emptyLabel = Ui.Label(list, roomOnly && addable.Count == 0 ? "Nothing else fits. " + UnitConverter.WeightReading(weightLeft) + " of weight left."
                : "No units match.",
                13, Ui.Dim, TextAlignmentOptions.Center);
            Ui.Size(emptyLabel, -1, 40, 1, 0);
            return;
        }
        for (int i = 0; i < shown.Count; i++)
        {
            UnitDefinition def = shown[i];
            RectTransform row = Ui.Make(def.unitName, list);
            HoverInfo.Hook(row, this, def);
            bool room = addable.Contains(def);
            Ui.Button(row, i % 2 == 0 ? Ui.RowBg : Ui.RowAltBg, () => Add(def), room);
            Ui.Row(row, 2, 6);
            Ui.Size(row, -1, 24, 1, 0);
            // A unit that cannot be added now is dimmed rather than hidden, unless "Fits now" is on.
            // What stops it is in orange: its mass, no stock or no depot.
            Color quiet = room ? Ui.Dim : Ui.Off;
            TextMeshProUGUI name = Ui.Label(row, (!def.IsAirdroppable ? "" : room ? AirdropMark : "^ ") + def.unitName, 13,
                room ? Ui.Text : Ui.Off, TextAlignmentOptions.MidlineLeft);
            Ui.Size(name, -1, -1, 1, 0);
            TextMeshProUGUI mass = Ui.Label(row, UnitConverter.WeightReading(def.mass), 12,
                def.mass > weightLeft ? Ui.Warn : quiet, TextAlignmentOptions.MidlineRight);
            Ui.Size(mass, MassCol, -1, 0, 0);
            TextMeshProUGUI info = Ui.Label(row, InfoText(def), 12,
                NeedsDepot(def) || OutOfStock(def) ? Ui.Warn : quiet, TextAlignmentOptions.MidlineRight);
            Ui.Size(info, InfoCol, -1, 0, 0);
            if (!room)
            {
                Ui.Plain(name);
                Ui.Plain(mass);
                Ui.Plain(info);
            }
            Ui.Size(Ui.Label(row, room ? "+" : "", 16, Ui.Accent, TextAlignmentOptions.Center), ActCol, -1, 0, 0);
        }
    }

    // The hold floor seen from above, to scale, lying on its side with the nose to the right.
    private void BuildHold(UnitCargo cargo)
    {
        Ui.ClearChildren(hold);
        boxes.Clear();
        Vector3 size = cargo.CargoLimits.dimensions;
        if (size.x <= 0 || size.z <= 0) return;
        float scale = Scale(size);

        RectTransform border = Ui.Make("Border", hold);
        Middle(border, Vector2.zero, new Vector2(size.z, size.x) * scale);
        Ui.Background(border, Ui.Dim).raycastTarget = false;
        RectTransform inside = Ui.Make("Floor", border);
        Ui.Stretch(inside, 1, 1, 1, 1);
        Ui.Background(inside, Ui.FieldBg).raycastTarget = false;
        floor = border;
        EndLabel("TAIL", 0f);
        EndLabel("NOSE", 1f);

        IReadOnlyList<UnitDefinition> units;
        IReadOnlyList<Rect> rects;
        if (!cargo.TryGetCargoRects(out units, out rects)) return;
        int[] drops = HoldLayouts.Drops(rects, size.z);
        for (int i = 0; i < units.Count && i < rects.Count; i++)
        {
            UnitDefinition def = units[i];
            int index = i;
            RectTransform box = Ui.Make(def.unitName, border);
            HoverInfo.Hook(box, this, def);
            HoldBox hint = box.gameObject.AddComponent<HoldBox>();
            hint.Panel = this;
            hint.UnitName = def.unitName;
            Button b = Ui.Button(box, Ui.BoxBg, () => RemoveAt(index));

            TextMeshProUGUI label = Ui.Label(box, "", 12, Ui.Text, TextAlignmentOptions.Center);
            hint.Button = b;
            hint.Label = label;
            hint.Turn = System.Array.IndexOf(drops, i);
            hint.Index = i;
            hint.Put(Spot(rects[i].center + cargo.centeringOffset, size), BoxSize(rects[i], size));
            boxes.Add(hint);
            Ui.Stretch(label.rectTransform, 1, 1, 0, 0);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.lineSpacing = -10;
            hint.ShortName = NameFits(label, (hint.Turn + 1) + " " + def.unitName, box.sizeDelta - new Vector2(2, 0))
                ? def.unitName : Initials(def.unitName);
            // Small boxes: squeeze the letters together first, and only then make them smaller.
            label.enableAutoSizing = true;
            label.characterWidthAdjustment = Squeeze;
            label.fontSizeMin = SmallestName;
            label.fontSizeMax = 13;
            hint.Paint(Ui.BoxBg, hint.Turn);
        }
    }

    private const float SmallestName = 8f, Squeeze = 20f; // points, and percent

    // Whether the text fits in the box at the smallest size, without breaking a word.
    // Only right before the label sizes itself.
    private static bool NameFits(TextMeshProUGUI label, string text, Vector2 box)
    {
        label.fontSize = SmallestName;
        float width = box.x / (1f - Squeeze / 100f);
        foreach (string word in text.Split(' '))
            if (label.GetPreferredValues(word).x > width) return false;
        return label.GetPreferredValues(text, width, 0f).y <= box.y;
    }

    // "Small Munitions Pallet" is SMP. A single word is cut short instead.
    private static string Initials(string name)
    {
        string[] words = name.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return name.Substring(0, Mathf.Min(3, name.Length));
        string initials = "";
        foreach (string word in words) initials += word[0];
        return initials;
    }

    private static float Scale(Vector3 size)
    {
        return Mathf.Min(HoldLength / size.z, HoldWidth / size.x);
    }

    // The game measures x to the right and y to the nose, from the hold's rear left corner.
    // The picture measures from its centre, with the nose to the right.
    private static Vector2 Spot(Vector2 metres, Vector3 size)
    {
        return new Vector2(metres.y - size.z * 0.5f, size.x * 0.5f - metres.x) * Scale(size);
    }

    private static Vector2 Metres(Vector2 spot, Vector3 size)
    {
        spot /= Scale(size);
        return new Vector2(size.x * 0.5f - spot.y, spot.x + size.z * 0.5f);
    }

    private static Vector2 BoxSize(Rect place, Vector3 size)
    {
        return new Vector2(place.height, place.width) * Scale(size) - new Vector2(2, 2);
    }

    private static void Middle(RectTransform rt, Vector2 position, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }

    // On its side, at the left (0) or right (1) edge.
    private void EndLabel(string text, float side)
    {
        RectTransform rt = Ui.Label(hold, text, 10, Ui.Dim, TextAlignmentOptions.Center).rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(side, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(60, EndWidth);
        rt.anchoredPosition = new Vector2((0.5f - side) * EndWidth, 0);
        rt.localEulerAngles = new Vector3(0, 0, 90);
    }

    private void BuildManifest(UnitCargo cargo, HashSet<UnitDefinition> addable)
    {
        Ui.ClearChildren(manifest);
        List<UnitDefinition> loaded = cargo.GetCargoDefinitions();
        loadedLabel.text = "LOADED  <color=#9aa>" + loaded.Count + "</color>";
        clearButton.interactable = loaded.Count > 0;

        // One line per unit type, in the order they were loaded.
        List<UnitDefinition> order = new List<UnitDefinition>();
        Dictionary<UnitDefinition, List<int>> slots = new Dictionary<UnitDefinition, List<int>>();
        for (int i = 0; i < loaded.Count; i++)
        {
            List<int> idx;
            if (!slots.TryGetValue(loaded[i], out idx))
            {
                idx = new List<int>();
                slots[loaded[i]] = idx;
                order.Add(loaded[i]);
            }
            idx.Add(i);
        }

        if (order.Count == 0)
        {
            Ui.Size(Ui.Label(manifest, "The hold is empty.", 13, Ui.Dim, TextAlignmentOptions.Center), -1, 36, 1, 0);
            return;
        }
        for (int i = 0; i < order.Count; i++)
        {
            UnitDefinition def = order[i];
            List<int> idx = slots[def];
            RectTransform row = Ui.Make(def.unitName, manifest);
            HoverInfo.Hook(row, this, def);
            Ui.Background(row, i % 2 == 0 ? Ui.RowBg : Ui.RowAltBg);
            Ui.Row(row, 2, 6);
            Ui.Size(row, -1, 24, 1, 0);
            Ui.Size(Ui.Label(row, (def.IsAirdroppable ? AirdropMark : "") + def.unitName, 13, Ui.Text, TextAlignmentOptions.MidlineLeft), -1, -1, 1, 0);
            Ui.Size(Ui.Label(row, "x" + idx.Count, 13, Ui.Text, TextAlignmentOptions.MidlineRight), CountCol, -1, 0, 0);
            Ui.Size(Ui.Label(row, UnitConverter.WeightReading(def.mass * idx.Count), 12, Ui.Dim, TextAlignmentOptions.MidlineRight), MassCol, -1, 0, 0);
            int last = idx[idx.Count - 1];
            Ui.TextButton(row, "-", Ui.Danger, ActCol, () => RemoveAt(last));
            Ui.TextButton(row, "+", Ui.Accent, ActCol, () => Add(def), addable.Contains(def));
        }
    }

    // ---------- dragging a box ----------

    // The game packs the hold itself, so a box can only end up where some loading order puts it.
    // While one is dragged the others move to the layout that letting go would give.

    private static readonly Color HeldBg = new Color(0.20f, 0.42f, 0.27f, 0.85f);
    private static readonly Color GhostBg = new Color(1f, 0.82f, 0.5f, 0.45f);

    // How far the mouse must go before a press on a box is a drag and not a click. The event
    // system's own limit is so short that a quick click often passes it.
    private const float DragStart = 15f;

    internal bool IsDrag(PointerEventData e)
    {
        Vector2 from, to;
        return Pointer(e, e.pressPosition, out from) && Pointer(e, e.position, out to) && (to - from).magnitude >= DragStart;
    }

    internal bool Dragging { get { return dragged != null; } }

    internal void HoverBox(HoldBox box)
    {
        if (dragged != null) return;
        SetHint(box.UnitName + ": drop " + (box.Turn + 1) + " of " + boxes.Count + ". "
            + (boxes.Count > 1 ? "Drag to move it, toward the tail to drop it sooner. " : "") + "Click to remove it.");
    }

    internal void StartDrag(HoldBox box, PointerEventData e)
    {
        UnitCargo cargo = CargoRef[cui];
        if (dragged != null || dirty || cargo == null || !boxes.Contains(box)) return;
        IReadOnlyList<UnitDefinition> units;
        IReadOnlyList<Rect> rects;
        Vector2 pointer;
        if (!cargo.TryGetCargoRects(out units, out rects) || units.Count != boxes.Count) return;
        if (!Pointer(e, e.pressPosition, out pointer)) return;

        layouts = FindLayouts(units, cargo.CargoLimits.dimensions);
        landing = layouts.Now;
        foreach (HoldBox each in boxes) each.Slot = landing.Slots[each.Index];
        choices = Choices(layouts, box.Slot);
        dragged = box;
        HideCard();
        grab = ((RectTransform)box.transform).anchoredPosition - pointer;
        ghost = Ui.Make("Landing", floor);
        Ui.Background(ghost, GhostBg).raycastTarget = false;
        ghost.SetSiblingIndex(1); // just above the floor
        box.transform.SetAsLastSibling();
        Drag(e);
    }

    internal void Drag(PointerEventData e)
    {
        UnitCargo cargo = CargoRef[cui];
        Vector2 pointer;
        if (dragged == null || cargo == null || !Pointer(e, e.position, out pointer)) return;
        Vector3 size = cargo.CargoLimits.dimensions;
        // Half of the box may stick out, so it can be pulled past the end of a full hold.
        Vector2 half = new Vector2(size.z, size.x) * Scale(size) * 0.5f;
        Vector2 spot = Vector2.Max(-half, Vector2.Min(half, pointer + grab));
        RectTransform held = (RectTransform)dragged.transform;
        dragged.Put(spot, held.sizeDelta);

        int at;
        Vector2 wanted = Metres(spot, size);
        landing = layouts.Nearest(dragged.Slot, wanted, out at);
        foreach (HoldBox box in boxes)
        {
            int slot = HoldLayouts.NewSlot(box.Slot, dragged.Slot, at);
            box.Paint(box == dragged ? HeldBg : Ui.BoxBg, landing.Turns[slot]);
            Vector2 to = Spot(landing.Places[slot].center, size);
            if (box == dragged) Middle(ghost, to, held.sizeDelta);
            else box.Slide(to);
        }

        int turn = landing.Turns[at], end = layouts.PastEnd(dragged.Slot, wanted);
        string text = dragged.UnitName + " will be drop " + (turn + 1) + " of " + boxes.Count + ".";
        if (end < 0 && turn > 0) text += " It can't go sooner: the game won't pack this load that way.";
        else if (end > 0 && turn < boxes.Count - 1) text += " It can't go later: the game won't pack this load that way.";
        else if (choices.Length == 0) text += " It lands on the yellow spot. Pull it past the tail to drop it as soon as possible.";
        SetHint(text + choices);
    }

    // " With this load it can only be drop 2 or 6."
    private static string Choices(HoldLayouts layouts, int slot)
    {
        List<int> turns = layouts.TurnsFor(slot);
        if (!layouts.Complete || turns.Count == layouts.Now.Turns.Length) return "";
        string text = "";
        for (int i = 0; i < turns.Count; i++)
            text += (i == 0 ? "" : i == turns.Count - 1 ? " or " : ", ") + (turns[i] + 1);
        return " With this load it can only be drop " + text + ".";
    }

    internal void EndDrag()
    {
        if (dragged == null) return;
        string load = landing.Load;
        bool changed = load != layouts.Now.Load;
        if (changed) Reload(layouts.Now.Load, load);
        StopDrag();
    }

    internal void StopDrag()
    {
        if (dragged == null) return;
        dragged = null;
        layouts = null;
        landing = null;
        if (ghost != null) Destroy(ghost.gameObject);
        ghost = null;
        HideCard();
        SetHint("");
        dirty = true; // puts every box where the game has it
    }

    private bool Pointer(PointerEventData e, Vector2 screen, out Vector2 spot)
    {
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(floor, screen, e.pressEventCamera, out spot);
    }

    private HoldLayouts FindLayouts(IReadOnlyList<UnitDefinition> units, Vector3 size)
    {
        dragTypes = new List<UnitDefinition>();
        List<Vector2> sizes = new List<Vector2>();
        char[] load = new char[units.Count];
        for (int i = 0; i < load.Length; i++)
        {
            int type = dragTypes.IndexOf(units[i]);
            if (type < 0)
            {
                type = dragTypes.Count;
                dragTypes.Add(units[i]);
                sizes.Add(new Vector2(units[i].width, units[i].length));
            }
            load[i] = (char)('A' + type);
        }
        return new HoldLayouts(sizes.ToArray(), size.x, size.z, new string(load));
    }

    private string InfoText(UnitDefinition def)
    {
        if (NeedsDepot(def)) return "no depot";
        switch (infoMode)
        {
            case InfoMode.Price: return UnitConverter.ValueReading(CargoManagerPlusPlugin.Price(def));
            case InfoMode.Stock:
                VehicleDefinition v = def as VehicleDefinition;
                return v == null || Unlimited() ? "no limit" : StockLeft(v) + " left";
            default: return UnitConverter.ValueReading(def.value);
        }
    }

    private float SortValue(UnitDefinition def)
    {
        if (NeedsDepot(def)) return -1f; // kept together, below everything that has a number
        switch (infoMode)
        {
            case InfoMode.Price: return CargoManagerPlusPlugin.Price(def);
            case InfoMode.Stock:
                VehicleDefinition v = def as VehicleDefinition;
                return v == null || Unlimited() ? float.MaxValue : StockLeft(v);
            default: return def.value;
        }
    }

    private bool NeedsDepot(UnitDefinition def)
    {
        return noDepot && def is VehicleDefinition;
    }

    // Only when the panel shows stock: Cargo Purchase sells units whatever the stock is.
    private bool OutOfStock(UnitDefinition def)
    {
        VehicleDefinition v = def as VehicleDefinition;
        return infoMode == InfoMode.Stock && v != null && !Unlimited() && StockLeft(v) <= 0;
    }

    // Supplies are never limited, and a mission can lift the limit on vehicles too.
    private bool Unlimited()
    {
        Airbase airbase = AirbaseRef[cui];
        return airbase == null || airbase.CurrentHQ == null || airbase.CurrentHQ.ignoreCargoSupply;
    }

    private int StockLeft(VehicleDefinition v)
    {
        Airbase airbase = AirbaseRef[cui];
        if (airbase == null || airbase.CurrentHQ == null) return 0;
        int requested;
        RequestedRef[cui].TryGetValue(v, out requested);
        return airbase.CurrentHQ.GetVehicleSupplyRemaining(v) - requested;
    }

    // ---------- actions ----------

    private void OnSearch(string text)
    {
        search = text ?? "";
        dirty = true;
    }

    private void ClearSearch()
    {
        searchField.text = "";
    }

    private void ToggleRoom()
    {
        roomOnly = !roomOnly;
        dirty = true;
    }

    // The game only checks a unit against the whole hold. This checks the floor space
    // still free: the game's packer keeps a list of free rectangles and never rotates
    // a unit, so it fits if one of them is at least as wide and as long.
    private static bool HasRoom(UnitCargo cargo, UnitDefinition def)
    {
        RectPacker packer = PackerField != null ? PackerField.GetValue(cargo) as RectPacker : null;
        if (packer == null || packer.FreeRectangles == null) return true;
        foreach (Rect free in packer.FreeRectangles)
            if (free.width >= def.width - 0.001f && free.height >= def.length - 0.001f) return true;
        return false;
    }

    // What the empty hold could take, by kind of unit, size and weight alone. FitMethod starts from the
    // same check, but then leaves out vehicles that are out of stock or have no depot.
    private static List<UnitDefinition> Listed(UnitCargo cargo)
    {
        List<UnitDefinition> units = new List<UnitDefinition>();
        foreach (UnitDefinition def in Encyclopedia.Lookup.Values)
            if (CargoManagerUI.AllowedAndFits(cargo.CargoLimits, 0f, def)) units.Add(def);
        return units;
    }

    // What can be added right now: from a base with a depot for vehicles, and within the weight, stock
    // and floor space that are left.
    private HashSet<UnitDefinition> Addable(UnitCargo cargo)
    {
        List<UnitDefinition> fit = new List<UnitDefinition>();
        FitMethod.Invoke(null, new object[] { cargo.CargoLimits, cargo.currentMass, AirbaseRef[cui], RequestedRef[cui], fit });
        HashSet<UnitDefinition> units = new HashSet<UnitDefinition>();
        foreach (UnitDefinition def in fit)
            if (HasRoom(cargo, def)) units.Add(def);
        return units;
    }

    private void ToggleAirdrop()
    {
        airdropOnly = !airdropOnly;
        dirty = true;
    }

    // Loads the same units again in another order.
    private void Reload(string from, string to)
    {
        UnitCargo cargo = CargoRef[cui];
        if (cargo == null) return;
        List<UnitDefinition> before = new List<UnitDefinition>(cargo.GetCargoDefinitions());
        // The new order is only good for the load it was made for.
        if (before.Count != from.Length) return;
        for (int i = 0; i < before.Count; i++)
            if (dragTypes[from[i] - 'A'] != before[i]) return;
        List<UnitDefinition> after = new List<UnitDefinition>();
        foreach (char unit in to) after.Add(dragTypes[unit - 'A']);
        if (Load(cargo, after)) return;
        CargoManagerPlusPlugin.Log.LogWarning("Could not repack the hold in that order; nothing changed");
        Load(cargo, before);
    }

    private void Add(UnitDefinition def)
    {
        UnitCargo cargo = CargoRef[cui];
        if (cargo == null || !Addable(cargo).Contains(def)) return;
        cui.TryAddToCargo(def);
    }

    private void ClearAll()
    {
        cui.ClearCargo();
    }

    // The game can only add units or empty the hold, so removing one means
    // emptying it and loading the rest again.
    internal void RemoveAt(int index)
    {
        UnitCargo cargo = CargoRef[cui];
        if (cargo == null) return;
        List<UnitDefinition> before = new List<UnitDefinition>(cargo.GetCargoDefinitions());
        if (index < 0 || index >= before.Count) return;
        List<UnitDefinition> after = new List<UnitDefinition>(before);
        after.RemoveAt(index);

        if (Load(cargo, after)) return;
        // Packing is order dependent: try the biggest first.
        after.Sort((a, b) => (b.width * b.length).CompareTo(a.width * a.length));
        if (Load(cargo, after)) return;
        CargoManagerPlusPlugin.Log.LogWarning("Could not repack the hold without that unit; nothing removed");
        Load(cargo, before);
    }

    private static bool Load(UnitCargo cargo, List<UnitDefinition> units)
    {
        cargo.Clear(true);
        foreach (UnitDefinition def in units)
            if (!cargo.TryAddUnit(def)) return false;
        return true;
    }
}

// One loaded unit in the hold layout. Dragging the box moves the unit, clicking it removes it.
internal class HoldBox : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    internal CargoPanel Panel;
    internal string UnitName;
    internal string ShortName; // what the box has room for
    internal Button Button;
    internal TextMeshProUGUI Label;
    internal int Index; // place in the load order
    internal int Turn;  // place in the drop order, from 0
    internal int Slot;  // place in the layouts, set when a drag starts
    private Vector2 target;
    private bool over;

    internal void Paint(Color color, int turn)
    {
        // All in one go: each change of colours starts a fade, and this runs on every mouse move.
        ColorBlock colors = Button.colors;
        colors.normalColor = colors.selectedColor = color;
        // Red means a click removes it, which does not go for a box that is being dragged.
        colors.highlightedColor = Panel.Dragging ? color : Ui.Danger;
        colors.pressedColor = Panel.Dragging ? color : Color.Lerp(color, Color.white, 0.32f);
        colors.fadeDuration = 0.06f;
        Button.colors = colors;
        Label.text = "<b><color=#ffd27f>" + (turn + 1) + "</color></b> " + ShortName;
    }

    internal void Put(Vector2 spot, Vector2 size)
    {
        RectTransform rt = (RectTransform)transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = target = spot;
        rt.sizeDelta = size;
    }

    // Moves there over a moment, so it can be followed by eye.
    internal void Slide(Vector2 spot) { target = spot; }

    private void Update()
    {
        RectTransform rt = (RectTransform)transform;
        if (rt.anchoredPosition != target)
            rt.anchoredPosition = Vector2.MoveTowards(Vector2.Lerp(rt.anchoredPosition, target, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime)), target, 0.2f);
    }

    public void OnBeginDrag(PointerEventData e)
    {
        // Needed for the other two, but the drag only starts once the mouse has gone far enough.
    }

    public void OnDrag(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        if (Panel.Dragging) Panel.Drag(e);
        else if (Panel.IsDrag(e))
        {
            e.eligibleForClick = false; // letting go must not count as a click, which removes the unit
            Panel.StartDrag(this, e);
        }
    }

    public void OnEndDrag(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left) Panel.EndDrag();
    }

    public void OnPointerEnter(PointerEventData e)
    {
        over = true;
        Panel.HoverBox(this);
    }

    public void OnPointerExit(PointerEventData e) { Leave(); }

    // A box that is removed or redrawn under the pointer gets no exit event.
    private void OnDisable() { Leave(); }

    private void Leave()
    {
        if (over && !Panel.Dragging) Panel.SetHint("");
        over = false;
    }
}
