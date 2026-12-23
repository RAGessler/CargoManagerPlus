using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("ragessler.cargomanagerplus", "Cargo Manager Plus", "1.2.0")]
public class CargoManagerPlusPlugin : BaseUnityPlugin
{
    internal static ManualLogSource Log;
    internal static ConfigEntry<bool> HoldCamera;
    internal static ConfigEntry<float> OffsetX;
    internal static ConfigEntry<float> OffsetY;
    internal static ConfigEntry<float> PanelHeight;

    // Cargo Purchase, if installed, sets the price of each unit. Found by name so neither mod needs the other.
    private static MethodInfo purchasePrice;
    private static MethodInfo purchaseSells;

    private void Awake()
    {
        Log = Logger;
        HoldCamera = Config.Bind("Display", "HoldCamera", true,
            "Look into the cargo hold while managing cargo, on every cargo aircraft. When off, only aircraft that come with "
            + "this view have it. Takes effect the next time you open the cargo menu.");
        PanelHeight = Config.Bind("Display", "PanelHeight", 560f, new ConfigDescription(
            "Height of the cargo panel, not counting the hold layout.", new AcceptableValueRange<float>(320f, 1000f)));
        OffsetX = Config.Bind("Position", "OffsetX", 0f, "Where you dragged the panel to. Set both to 0 to put it back.");
        OffsetY = Config.Bind("Position", "OffsetY", 0f, "Where you dragged the panel to. Set both to 0 to put it back.");
        new Harmony("ragessler.cargomanagerplus").PatchAll(typeof(CargoManagerPlusPlugin).Assembly);
        Log.LogInfo("Cargo Manager Plus loaded");
    }

    private void Start()
    {
        // Every plugin has loaded by now, so Cargo Purchase can be looked up.
        System.Type t = AccessTools.TypeByName("CargoPurchasePlugin");
        if (t == null) return;
        purchasePrice = AccessTools.Method(t, "Price", new[] { typeof(UnitDefinition) });
        purchaseSells = AccessTools.Method(t, "SellsCargo", new[] { typeof(FactionHQ) });
        if (purchasePrice != null && purchaseSells != null) Log.LogInfo("Cargo Purchase found: showing prices");
    }

    internal static bool ShowsPrice(FactionHQ hq)
    {
        return purchasePrice != null && purchaseSells != null && hq != null
            && (bool)purchaseSells.Invoke(null, new object[] { hq });
    }

    internal static float Price(UnitDefinition def)
    {
        return (float)purchasePrice.Invoke(null, new object[] { def });
    }
}

// The new panel is added the first time the game opens the cargo menu.
[HarmonyPatch(typeof(CargoManagerUI), "Initialize")]
internal static class InitializePatch
{
    private static void Postfix(CargoManagerUI __instance)
    {
        CargoPanel.Attach(__instance).MarkAllDirty();
    }
}

// The game has just worked out which units can be added: list them.
[HarmonyPatch(typeof(CargoManagerUI), "DisplayNumAvailable")]
internal static class AvailablePatch
{
    private static void Postfix(CargoManagerUI __instance)
    {
        CargoPanel.Attach(__instance).MarkAllDirty();
    }
}

// The cargo has changed: redraw the hold layout and the Loaded list.
[HarmonyPatch(typeof(CargoManagerUI), "DisplayCargo")]
internal static class DisplayCargoPatch
{
    private static void Postfix(CargoManagerUI __instance)
    {
        CargoPanel.Attach(__instance).MarkAllDirty();
    }
}
