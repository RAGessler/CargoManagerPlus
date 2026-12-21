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

    private const float Width = 380f;
    private const float HoldLength = 300f, HoldWidth = 112f; // the most room the hold layout may take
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
    private RectTransform chips, header, list, hold, manifest;
    private Button airdropButton, roomButton, clearButton;
    private TMP_InputField searchField;
    private bool dirty = true, placed;
    private InfoCard card;
    private UnitDefinition infoUnit, infoShown; // under the pointer, and on the card
    private bool infoLeaving, infoSettle;
    private float infoAt;
    private InfoMode infoMode;
    private string hint = "";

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
        if (hintLabel != null) hintLabel.text = hint.Length > 0 ? hint : DefaultHint;
    }

    private const string DefaultHint = "Click to add, click a hold box to remove, hover for info. Dimmed: does not fit. Orange: too heavy.  " + AirdropMark + "airdroppable";

    private void OnEnable()
    {
        placed = false;
        dirty = true;
    }

    private void OnDisable()
    {
        if (card != null) card.Hide();
        infoUnit = infoShown = null;
        infoLeaving = false;
    }

    private void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
    }

    private void LateUpdate()
    {
        if (root == null) return;
        if (dirty)
        {
            dirty = false;
            try { Refresh(); }
            catch (System.Exception e) { CargoManagerPlusPlugin.Log.LogError(e); }
        }
        if (!placed)
        {
            placed = true;
            Place();
        }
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
        root.sizeDelta = new Vector2(Width, CargoManagerPlusPlugin.PanelHeight.Value + HoldWidth + 6);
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

        ScrollRect manifestScroll;
        manifest = Ui.Scroll(root, out manifestScroll);
        Ui.Size(manifestScroll, -1, 80, 1, 1f);

        hintLabel = Ui.Label(root, DefaultHint, 11, Ui.Dim, TextAlignmentOptions.MidlineLeft);
        hintLabel.textWrappingMode = TextWrappingModes.Normal;
        Ui.Size(hintLabel, -1, 30, 1, 0);

        card = new InfoCard(cui.transform, root);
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

        massLabel.text = UnitConverter.WeightReading(cargo.currentMass) + " / " + UnitConverter.WeightReading(cargo.CargoLimits.massLimit);
        Ui.Tint(airdropButton, airdropOnly ? Ui.Accent : Ui.RowBg);
        Ui.Tint(roomButton, roomOnly ? Ui.Accent : Ui.RowBg);

        // Everything this hold could take when empty is listed. What cannot be added right now is dimmed.
        List<UnitDefinition> all = Loadable(cargo, 0f, new Dictionary<VehicleDefinition, int>());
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
        if (infoUnit == null) return;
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

    private void FillCard()
    {
        infoShown = infoUnit; // set first, so an error is logged once and not every frame
        infoSettle = true;
        try
        {
            card.Show(infoUnit, infoMode == InfoMode.Price ? InfoText(infoUnit) : null);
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
            TextMeshProUGUI name = Ui.Label(row, (def.IsAirdroppable ? AirdropMark : "") + def.unitName, 13,
                room ? Ui.Text : Ui.Dim, TextAlignmentOptions.MidlineLeft);
            Ui.Size(name, -1, -1, 1, 0);
            Ui.Size(Ui.Label(row, UnitConverter.WeightReading(def.mass), 12,
                def.mass > weightLeft ? Ui.Warn : Ui.Dim, TextAlignmentOptions.MidlineRight), MassCol, -1, 0, 0);
            Ui.Size(Ui.Label(row, InfoText(def), 12, Ui.Dim, TextAlignmentOptions.MidlineRight), InfoCol, -1, 0, 0);
            Ui.Size(Ui.Label(row, room ? "+" : "", 16, Ui.Accent, TextAlignmentOptions.Center), ActCol, -1, 0, 0);
        }
    }

    // The hold floor seen from above, to scale, lying on its side with the nose to the right.
    private void BuildHold(UnitCargo cargo)
    {
        Ui.ClearChildren(hold);
        Vector3 size = cargo.CargoLimits.dimensions;
        if (size.x <= 0 || size.z <= 0) return;
        float scale = Mathf.Min(HoldLength / size.z, HoldWidth / size.x);

        RectTransform border = Ui.Make("Border", hold);
        Middle(border, Vector2.zero, new Vector2(size.z, size.x) * scale);
        Ui.Background(border, Ui.Dim).raycastTarget = false;
        RectTransform floor = Ui.Make("Floor", border);
        Ui.Stretch(floor, 1, 1, 1, 1);
        Ui.Background(floor, Ui.FieldBg).raycastTarget = false;
        EndLabel("TAIL", TextAlignmentOptions.MidlineLeft);
        EndLabel("NOSE", TextAlignmentOptions.MidlineRight);

        IReadOnlyList<UnitDefinition> units;
        IReadOnlyList<Rect> rects;
        if (!cargo.TryGetCargoRects(out units, out rects)) return;
        for (int i = 0; i < units.Count && i < rects.Count; i++)
        {
            UnitDefinition def = units[i];
            int index = i;
            // The game measures x to the right and y to the nose, from the hold's rear left corner.
            Vector2 at = rects[i].center + cargo.centeringOffset - new Vector2(size.x, size.z) * 0.5f;
            RectTransform box = Ui.Make(def.unitName, border);
            Middle(box, new Vector2(at.y, -at.x) * scale,
                new Vector2(rects[i].height, rects[i].width) * scale - new Vector2(2, 2));
            HoverInfo.Hook(box, this, def);
            HoldBox hint = box.gameObject.AddComponent<HoldBox>();
            hint.Panel = this;
            hint.UnitName = def.unitName;
            Button b = Ui.Button(box, Ui.BoxBg, () => RemoveAt(index));
            ColorBlock colors = b.colors;
            colors.highlightedColor = Ui.Danger;
            b.colors = colors;

            TextMeshProUGUI label = Ui.Label(box, def.unitName, 12, Ui.Text, TextAlignmentOptions.Center);
            Ui.Stretch(label.rectTransform, 2, 2, 1, 1);
            label.textWrappingMode = TextWrappingModes.Normal;
            label.enableAutoSizing = true;
            label.fontSizeMin = 7;
            label.fontSizeMax = 12;
        }
    }

    private static void Middle(RectTransform rt, Vector2 position, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }

    private void EndLabel(string text, TextAlignmentOptions align)
    {
        Ui.Stretch(Ui.Label(hold, text, 10, Ui.Dim, align).rectTransform, 0, 0, 0, 0);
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

    private string InfoText(UnitDefinition def)
    {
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
        switch (infoMode)
        {
            case InfoMode.Price: return CargoManagerPlusPlugin.Price(def);
            case InfoMode.Stock:
                VehicleDefinition v = def as VehicleDefinition;
                return v == null || Unlimited() ? float.MaxValue : StockLeft(v);
            default: return def.value;
        }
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

    private List<UnitDefinition> Loadable(UnitCargo cargo, float mass, Dictionary<VehicleDefinition, int> requested)
    {
        List<UnitDefinition> units = new List<UnitDefinition>();
        FitMethod.Invoke(null, new object[] { cargo.CargoLimits, mass, AirbaseRef[cui], requested, units });
        return units;
    }

    // What can be added right now: within the weight, stock and floor space that are left.
    private HashSet<UnitDefinition> Addable(UnitCargo cargo)
    {
        HashSet<UnitDefinition> units = new HashSet<UnitDefinition>();
        foreach (UnitDefinition def in Loadable(cargo, cargo.currentMass, RequestedRef[cui]))
            if (HasRoom(cargo, def)) units.Add(def);
        return units;
    }

    private void ToggleAirdrop()
    {
        airdropOnly = !airdropOnly;
        dirty = true;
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

// One loaded unit in the hold layout. The box is a button that removes it. This adds the hint.
internal class HoldBox : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    internal CargoPanel Panel;
    internal string UnitName;
    private bool over;

    public void OnPointerEnter(PointerEventData e)
    {
        over = true;
        Panel.SetHint("Click to remove this " + UnitName + ".");
    }

    public void OnPointerExit(PointerEventData e) { Leave(); }

    // A box that is removed or redrawn under the pointer gets no exit event.
    private void OnDisable() { Leave(); }

    private void Leave()
    {
        if (over) Panel.SetHint("");
        over = false;
    }
}
