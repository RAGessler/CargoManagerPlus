using System;
using System.Collections.Generic;

// Groups and orders the units the cargo menu offers.
internal enum Category { All, Supplies, Trucks, Light, Armored, Artillery, AirDefense, Radar, Other }

internal enum SortKey { Name, Mass, Info }

internal static class Catalog
{
    internal static readonly Category[] Order =
    {
        Category.All, Category.Supplies, Category.Trucks, Category.Light, Category.Armored,
        Category.Artillery, Category.AirDefense, Category.Radar, Category.Other
    };

    internal static string Label(Category c)
    {
        switch (c)
        {
            case Category.AirDefense: return "Air def";
            default: return c.ToString();
        }
    }

    internal static Category Of(UnitDefinition def)
    {
        VehicleDefinition vehicle = def as VehicleDefinition;
        if (vehicle == null) return def is ShipDefinition ? Category.Other : Category.Supplies;
        switch (vehicle.vehicleType)
        {
            case VehicleType.TRUCK: return Category.Trucks;
            case VehicleType.UGV:
            case VehicleType.LCV: return Category.Light;
            // The game types the 5 t LCV25 AT truck as an AFV. Its real AFVs start at 19.5 t.
            case VehicleType.AFV: return def.mass < 12000f ? Category.Light : Category.Armored;
            case VehicleType.MBT: return Category.Armored;
            case VehicleType.ART: return Category.Artillery;
            case VehicleType.AAA:
            case VehicleType.IR_SAM:
            case VehicleType.R_SAM: return Category.AirDefense;
            case VehicleType.RDR: return Category.Radar;
            default: return Category.Other;
        }
    }

    // A unit is listed in every category it fits. Of() gives its main one, from the game's own
    // vehicle type. The rest come from what the unit is and carries.
    internal static bool IsIn(UnitDefinition def, Category c)
    {
        Category main = Of(def);
        if (c == Category.All || c == main) return true;
        if (!(def is VehicleDefinition)) return false;
        switch (c)
        {
            case Category.Supplies: // munitions trucks and fuel tankers
                return def.code == "AMMO" || def.code == "FUEL";
            case Category.Trucks: // anything on a truck: the MSV, HLT and LCV25 families, and the LCV45
                string id = def.jsonKey + " " + def.unitName;
                return Has(id, "truck") || Has(id, "MSV") || Has(id, "HLT");
            case Category.Light: // the LCV25 AA. Weight alone would also catch the container SAM launchers.
                return def.code == "LCV25";
            case Category.Armored:
                return def.armorTier >= 3f;
            case Category.AirDefense:
                // Fire control trucks, and light or armored vehicles built mainly to shoot at aircraft.
                // The rating is not used for other types: even an unarmed tractor has a high one.
                return def.code == "CMD" || ((main == Category.Light || main == Category.Armored)
                    && def.roleIdentity.antiAir >= 0.45f && def.roleIdentity.antiAir > def.roleIdentity.antiSurface);
            case Category.Radar:
                return CarriesRadar(def);
            default:
                return false;
        }
    }

    private static bool Has(string text, string part)
    {
        return text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Searching a prefab is slow and the answer never changes, so it is done once per unit.
    private static readonly Dictionary<UnitDefinition, bool> radars = new Dictionary<UnitDefinition, bool>();

    private static bool CarriesRadar(UnitDefinition def)
    {
        bool found;
        if (!radars.TryGetValue(def, out found))
        {
            found = def.unitPrefab != null && def.unitPrefab.GetComponentsInChildren<Radar>(true).Length > 0;
            radars[def] = found;
        }
        return found;
    }

    internal static string Labels(UnitDefinition def)
    {
        string text = Label(Of(def));
        foreach (Category c in Order)
            if (c != Category.All && c != Of(def) && IsIn(def, c)) text += ", " + Label(c);
        return text;
    }

    // Tanks are listed under Armored, but searching for "tank" still finds them.
    private static bool IsTank(UnitDefinition def)
    {
        VehicleDefinition vehicle = def as VehicleDefinition;
        return vehicle != null && vehicle.vehicleType == VehicleType.MBT;
    }

    // Every word of the search must appear in the unit's name, code or category.
    internal static bool Matches(UnitDefinition def, string search)
    {
        if (string.IsNullOrEmpty(search)) return true;
        string hay = ((def.unitName ?? "") + " " + (def.code ?? "") + " " + Labels(def) + (IsTank(def) ? " tank" : "")).ToLowerInvariant();
        foreach (string word in search.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            if (hay.IndexOf(word, StringComparison.Ordinal) < 0) return false;
        return true;
    }

    internal static int Compare(UnitDefinition a, UnitDefinition b, SortKey key, bool descending,
        Func<UnitDefinition, float> info)
    {
        int c;
        switch (key)
        {
            case SortKey.Mass: c = a.mass.CompareTo(b.mass); break;
            case SortKey.Info: c = info(a).CompareTo(info(b)); break;
            default: c = 0; break;
        }
        if (c == 0) c = string.Compare(a.unitName, b.unitName, StringComparison.OrdinalIgnoreCase);
        return descending ? -c : c;
    }
}
