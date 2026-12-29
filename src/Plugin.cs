using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace RenameWorlds;

/// Fabuleo's World Namer for Flipping is Hard: a pencil next to each world's delete button opens a Rename box.
/// The game itself has no world names (a slot shows its map), so names are kept by this mod in
/// BepInEx/config/FabuleosWorldNamer.json, keyed by each world's WorldGuid. Saves are never touched.
[BepInPlugin(Guid, "Fabuleo's World Namer", "1.1.0")]
public class Plugin : BasePlugin
{
    public const string Guid = "com.fabuleo8796.worldnamer";
    internal static ManualLogSource Logger;

    public override void Load()
    {
        Logger = Log;
        WorldNames.Load();
        ClassInjector.RegisterTypeInIl2Cpp<RenameDriver>();
        host = new GameObject("RenameWorlds");
        Object.DontDestroyOnLoad(host);
        host.hideFlags = HideFlags.HideAndDontSave;
        host.AddComponent<RenameDriver>();
        harmony = new Harmony(Guid);
        harmony.PatchAll(typeof(SlotPatches));
        SlotPatches.RefreshExistingSlots();
        Log.LogInfo($"Fabuleo's World Namer loaded ({WorldNames.Count} custom name(s))");
    }

    static GameObject host;
    static Harmony harmony;

    /// FIH Mods Menu can switch the mod off without restarting: the pencils go and the save list shows the maps'
    /// own names again (your names stay saved for next time).
    public override bool Unload()
    {
        harmony?.UnpatchSelf();
        harmony = null;
        try { RenameBox.Shutdown(); } catch (System.Exception e) { Log.LogWarning($"switch off (rename box): {e.Message}"); }
        GameInputPause.ReleaseNow();
        try { SlotPatches.Shutdown(); } catch (System.Exception e) { Log.LogWarning($"switch off (save list): {e.Message}"); }
        if (host != null) { host.SetActive(false); Object.Destroy(host); }
        host = null;
        Log.LogInfo("Fabuleo's World Namer switched off");
        return true;
    }
}
