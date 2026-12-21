using HarmonyLib;
using UnityEngine;

// The game moves the camera to a bay's editorCameraPoint while its cargo is managed, but most aircraft
// have none set. Fill in the missing ones just before the menu opens, and the game does the rest,
// including moving the camera back when the menu closes.
[HarmonyPatch(typeof(WeaponSelector), "ManageCargo")]
internal static class HoldCameraPatch
{
    private const string PointName = "CargoManagerPlusCamera";

    private static void Prefix(HardpointSet ___hardpointSet, CargoManagerUI ___cargoManagerUI)
    {
        // The same button closes the menu. The game still needs the point then, to let go of the camera.
        if (___cargoManagerUI.gameObject.activeSelf) return;
        try { AddPoint(___hardpointSet); }
        catch (System.Exception e) { CargoManagerPlusPlugin.Log.LogError(e); }
    }

    // Not called "Prepare": Harmony runs a method of that name by itself while patching.
    private static void AddPoint(HardpointSet set)
    {
        Hardpoint bay = set.hardpoints[0];
        Transform point = bay.editorCameraPoint;
        if (point != null)
        {
            // Leave the aircraft's own points alone. Take ours away if the setting was turned off.
            if (point.name == PointName && !CargoManagerPlusPlugin.HoldCamera.Value)
            {
                bay.editorCameraPoint = null;
                Object.Destroy(point.gameObject);
            }
            return;
        }
        if (!CargoManagerPlusPlugin.HoldCamera.Value) return;

        // The bay's origin is the middle of its floor, with z pointing to the nose.
        Transform floor = bay.transform;
        float rear = -set.dimensions.z * 0.5f;
        Transform borrowed = null;
        Aircraft aircraft = bay.part != null ? bay.part.parentUnit as Aircraft : null;
        if (aircraft != null && aircraft.weaponManager != null)
        {
            foreach (HardpointSet other in aircraft.weaponManager.hardpointSets)
            {
                if (other.dimensions.x <= 0f || other.hardpoints.Count == 0 || other.hardpoints[0].transform == null) continue;
                // Bays in line with this one share its ramp, so look in from behind the rearmost.
                Vector3 at = floor.InverseTransformPoint(other.hardpoints[0].transform.position);
                if (Mathf.Abs(at.x) < set.dimensions.x * 0.5f) rear = Mathf.Min(rear, at.z - other.dimensions.z * 0.5f);
                // Better still is a view from behind that came with the aircraft (the UH-90's rear bay).
                Transform cam = other.hardpoints[0].editorCameraPoint;
                if (cam != null && cam.name != PointName
                    && floor.InverseTransformPoint(cam.position).z < -set.dimensions.z * 0.5f
                    && floor.InverseTransformDirection(cam.forward).z > 0.7f) borrowed = cam;
            }
        }

        point = new GameObject(PointName).transform;
        point.SetParent(floor, false);
        if (borrowed != null)
        {
            point.position = borrowed.position;
            point.rotation = borrowed.rotation;
        }
        else
        {
            // The MC-260 Chimera's view, scaled to the size of the hold.
            point.localPosition = new Vector3(0f, set.dimensions.y * 0.52f, rear - set.dimensions.x * 1.3f);
            point.localRotation = Quaternion.Euler(5f, 0f, 0f);
        }
        bay.editorCameraPoint = point;
    }
}
