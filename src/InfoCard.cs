using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Tells the panel which unit the pointer is resting on. Goes on every unit row.
internal class HoverInfo : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    internal CargoPanel Panel;
    internal UnitDefinition Unit;

    internal static void Hook(RectTransform row, CargoPanel panel, UnitDefinition unit)
    {
        HoverInfo hover = row.gameObject.AddComponent<HoverInfo>();
        hover.Panel = panel;
        hover.Unit = unit;
    }

    public void OnPointerEnter(PointerEventData e) { if (Panel != null) Panel.ShowInfo(Unit); }
    public void OnPointerExit(PointerEventData e) { if (Panel != null) Panel.HideInfo(Unit); }

    // Rows are rebuilt while the pointer is over them, and a removed row gets no exit event.
    private void OnDisable() { if (Panel != null) Panel.HideInfo(Unit); }
}

// The unit's stats, weapons and description, shown beside the panel. Everything is read
// from the unit's definition and prefab: nothing is spawned.
internal class InfoCard
{
    private const float Width = 340f, Gap = 8f;

    private readonly RectTransform card;
    private readonly RectTransform panel;

    internal InfoCard(Transform parent, RectTransform panel)
    {
        this.panel = panel;
        card = Ui.Make("CargoInfo", parent);
        LayoutElement ignore = card.gameObject.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;
        card.sizeDelta = new Vector2(Width, 100);
        Ui.Background(card, new Color(0.05f, 0.07f, 0.08f, 0.98f)).raycastTarget = false;
        Ui.Column(card, 2, 10);
        ContentSizeFitter fit = card.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        card.gameObject.SetActive(false);
    }

    internal bool Visible { get { return card.gameObject.activeSelf; } }

    internal void Hide()
    {
        card.gameObject.SetActive(false);
    }

    // Only what the panel does not already show. price is null unless Cargo Purchase is selling.
    internal void Show(UnitDefinition def, string price)
    {
        card.gameObject.SetActive(true);
        card.SetAsLastSibling();
        Ui.ClearChildren(card);

        TextMeshProUGUI title = Ui.Label(card, def.unitName, 15, Ui.Text, TextAlignmentOptions.MidlineLeft);
        title.fontStyle = FontStyles.Bold;
        Ui.Size(title, -1, 20, 1, 0);
        Ui.Size(Ui.Label(card, Catalog.Labels(def), 12, Ui.Dim, TextAlignmentOptions.MidlineLeft), -1, 16, 1, 0);

        if (price != null) Stat("Price", price);

        GameObject prefab = def.unitPrefab;
        if (prefab != null)
        {
            Unit unit = prefab.GetComponent<Unit>();
            float speed = unit != null ? unit.GetTopSpeed() : 0f;
            // Vehicle top speeds are stored in km/h, but the game's formatter expects m/s. The game's
            // own encyclopedia misses that and shows them 3.6 times too fast.
            if (speed > 0) Stat("Top speed", UnitConverter.SpeedReadingGround(speed / 3.6f));
            if (def.armorTier > 0) Stat("Armor tier", def.armorTier.ToString("0.#"));
            if (def.captureStrength > 0) Stat("Capture strength", def.captureStrength.ToString("0.#"));

            float radarRange = 0;
            foreach (Radar radar in prefab.GetComponentsInChildren<Radar>(true))
                radarRange = Mathf.Max(radarRange, radar.GetRadarRange());
            if (radarRange > 0) Stat("Radar range", UnitConverter.DistanceReading(radarRange));

            Weapons(def, prefab);
        }

        if (!string.IsNullOrEmpty(def.description))
        {
            Heading("ABOUT");
            TextMeshProUGUI about = Ui.Label(card, def.description, 12, Ui.Text, TextAlignmentOptions.TopLeft);
            about.textWrappingMode = TextWrappingModes.Normal;
            about.overflowMode = TextOverflowModes.Overflow;
        }
        Place();
    }

    private void Weapons(UnitDefinition def, GameObject prefab)
    {
        List<WeaponInfo> order = new List<WeaponInfo>();
        Dictionary<WeaponInfo, int> rounds = new Dictionary<WeaponInfo, int>();
        foreach (Weapon weapon in prefab.GetComponentsInChildren<Weapon>(true))
        {
            if (weapon.info == null) continue;
            if (!rounds.ContainsKey(weapon.info)) { order.Add(weapon.info); rounds[weapon.info] = 0; }
            // Guns only work out their ammunition once spawned, so count missiles only.
            if (weapon is MissileLauncher) rounds[weapon.info] += weapon.ammo;
            else if (weapon is MountedMissile) rounds[weapon.info]++;
        }
        if (order.Count == 0) return;

        Heading("WEAPONS");
        foreach (WeaponInfo info in order)
        {
            string name = string.IsNullOrEmpty(info.weaponName) ? info.shortName : info.weaponName;
            if (rounds[info] > 0) name += "  x" + rounds[info];
            float range = info.targetRequirements.maxRange;
            Stat(name, range > 0 ? UnitConverter.DistanceReading(range) : "", Ui.Text);
        }
        // Only for armed units: the game also gives some unarmed trucks a rating.
        string good = Rating("ground", def.roleIdentity.antiSurface) + Rating("air", def.roleIdentity.antiAir)
            + Rating("missiles", def.roleIdentity.antiMissile) + Rating("radar", def.roleIdentity.antiRadar);
        if (good.Length > 0) Stat("Against", good.Substring(2));
    }

    // The game rates each unit from 0 to 1 against each kind of target.
    private static string Rating(string target, float value)
    {
        if (value < 0.05f) return "";
        return ", " + target + " " + Mathf.RoundToInt(value * 100) + "%";
    }

    private void Heading(string text)
    {
        TextMeshProUGUI t = Ui.Label(card, text, 12, Ui.Accent, TextAlignmentOptions.BottomLeft);
        t.fontStyle = FontStyles.Bold;
        Ui.Size(t, -1, 22, 1, 0);
    }

    private void Stat(string name, string value)
    {
        Stat(name, value, Ui.Dim);
    }

    private void Stat(string name, string value, Color nameColor)
    {
        RectTransform row = Ui.Make("Stat", card);
        Ui.Row(row, 6, 0);
        Ui.Size(row, -1, 17, 1, 0);
        TextMeshProUGUI label = Ui.Label(row, name, 12, nameColor, TextAlignmentOptions.MidlineLeft);
        LayoutElement le = Ui.Size(label, -1, -1, 1, 0);
        le.minWidth = 0;
        TextMeshProUGUI v = Ui.Label(row, value, 12, Ui.Text, TextAlignmentOptions.MidlineRight);
        v.gameObject.AddComponent<LayoutElement>().minWidth = v.preferredWidth;
    }

    // Right of the panel, or left of it if that runs off screen, level with its top.
    internal void Place()
    {
        LayoutRebuilder.ForceRebuildLayoutImmediate(card);
        Vector3[] p = new Vector3[4];
        panel.GetWorldCorners(p);
        Vector3 gap = new Vector3(Gap * panel.lossyScale.x, 0, 0);
        card.pivot = new Vector2(0, 1);
        card.position = p[2] + gap;
        if (Ui.Overflow(card).x < 0)
        {
            card.pivot = new Vector2(1, 1);
            card.position = p[1] - gap;
        }
        card.position += Ui.Overflow(card);
    }
}
