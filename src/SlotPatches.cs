using System;
using EHS;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace RenameWorlds;

/// Hooks the world list: shows custom names, adds the pencil, remembers the selected slot (for the R key).
internal static class SlotPatches
{
    const string PencilName = "RenameWorldsPencil";
    internal static SaveSlotButton Selected;

    /// The game can refresh the map label without reinitializing the row.
    [HarmonyPatch(typeof(SaveSlotView), nameof(SaveSlotView.ApplyMapName))]
    [HarmonyPostfix]
    static void ViewInit(SaveSlotView __instance, SaveSlotMetaData __0)
    {
        try { ApplyName(__instance, __0); }
        catch (Exception e) { Plugin.Logger.LogError($"name: {e}"); }
    }

    /// SaveSlotButton.Init(StartGameManager, UIPanelManager, SaveSlotMetaData) sets up one world button.
    [HarmonyPatch(typeof(SaveSlotButton), nameof(SaveSlotButton.Init))]
    [HarmonyPostfix]
    static void ButtonInit(SaveSlotButton __instance, SaveSlotMetaData __2)
    {
        try { RefreshSlot(__instance, __2); }
        catch (Exception e) { Plugin.Logger.LogError($"pencil: {e}"); }
    }

    [HarmonyPatch(typeof(SaveSlotButton), nameof(SaveSlotButton.OnEnable))]
    [HarmonyPostfix]
    static void ButtonEnabled(SaveSlotButton __instance) => ButtonInit(__instance, __instance.Data);

    static void RefreshSlot(SaveSlotButton slot, SaveSlotMetaData data)
    {
        ApplyName(slot.view, data);
        AddPencil(slot, data);
    }

    [HarmonyPatch(typeof(SaveSlotButton), nameof(SaveSlotButton.SetSelectedVisual))]
    [HarmonyPostfix]
    static void SelectedVisual(SaveSlotButton __instance, bool __0)
    {
        if (__0) Selected = __instance;
        else if (Selected != null && Selected.Pointer == __instance.Pointer) Selected = null;
    }

    /// While the Rename box is open the game's menus don't react to keys (E, Esc, arrows…).
    [HarmonyPatch(typeof(SaveSlotPageController), nameof(SaveSlotPageController.Update))]
    [HarmonyPrefix]
    static bool PageUpdate() => !GameInputPause.Active;

    [HarmonyPatch(typeof(UIPanelManager), nameof(UIPanelManager.Update))]
    [HarmonyPrefix]
    static bool PanelUpdate() => !GameInputPause.Active;

    internal static bool IsRenamable(SaveSlotMetaData data) =>
        data != null && !data.IsEmptySlot && !string.IsNullOrEmpty(data.WorldGuid);

    static readonly System.Collections.Generic.Dictionary<IntPtr,
        (SaveSlotView view, SaveSlotMetaData data, LocalizedUIText label, bool wasEnabled)> named = new();
    static readonly System.Collections.Generic.List<GameObject> pencils = new();

    // The main menu can build its rows before ScriptEngine enables this mod.
    // Include hidden rows so opening Start Game later does not require a scene change.
    internal static void RefreshExistingSlots()
    {
        foreach (var slot in UnityEngine.Object.FindObjectsByType<SaveSlotButton>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (slot == null || !IsRenamable(slot.Data)) continue;
            ButtonInit(slot, slot.Data);
        }
        Plugin.Logger.LogInfo($"Refreshed existing save rows ({pencils.Count} rename buttons).");
    }

    /// The mod is being switched off: every slot shows its map's name again and the pencils go.
    internal static void Shutdown()
    {
        foreach (var (view, data, label, wasEnabled) in named.Values)
        {
            if (label != null) label.enabled = wasEnabled;
            if (view != null && data != null) view.ApplyMapName(data);
        }
        named.Clear();
        foreach (var p in pencils)
        {
            if (p == null) continue;
            // Destroy is deferred. Detach now so a reload cannot find and reuse
            // a button still wired to the previous generation.
            p.SetActive(false);
            p.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(p);
        }
        pencils.Clear();
        Selected = null;
    }

    internal static void ApplyName(SaveSlotView view, SaveSlotMetaData data)
    {
        if (view == null || view.mapNameText == null) return;
        var text = view.mapNameText;
        if (!IsRenamable(data) || !WorldNames.TryGet(data.WorldGuid, out var name))
        {
            if (named.Remove(text.Pointer, out var old) && old.label != null)
                old.label.enabled = old.wasEnabled;
            return;
        }

        // A localization refresh can otherwise put the map name back over the custom title.
        var localized = view.mapNameLocalizedText;
        bool wasEnabled = named.TryGetValue(text.Pointer, out var previous)
            ? previous.wasEnabled : localized != null && localized.enabled;
        named[text.Pointer] = (view, data, localized, wasEnabled);
        if (localized != null) localized.enabled = false;
        text.text = name;
    }

    /// Keep the pencil in the same action area as the game's delete button.
    static void AddPencil(SaveSlotButton slot, SaveSlotMetaData data)
    {
        var view = slot.view;
        var row = slot.GetComponent<RectTransform>();
        if (view == null || row == null) return;
        var existing = row.Find(PencilName);
        if (!IsRenamable(data))
        {
            // Slots are reused: an empty slot has nothing to rename.
            if (existing != null) existing.gameObject.SetActive(false);
            return;
        }
        var pencil = existing == null ? BuildPencil(row, slot).GetComponent<RectTransform>() : existing.GetComponent<RectTransform>();
        pencil.gameObject.SetActive(true);
        PlacePencil(slot, row, pencil);
    }

    static void PlacePencil(SaveSlotButton slot, RectTransform row, RectTransform pencil)
    {
        var area = row.rect;
        var delete = slot.DeleteSelectable?.GetComponent<RectTransform>();
        float size = Mathf.Clamp(area.height * .45f, 28f, 44f);
        var point = new Vector2(area.xMax - size - 8f, area.center.y);
        if (delete != null)
        {
            var left = new Vector3(delete.rect.xMin, delete.rect.center.y);
            point = row.InverseTransformPoint(delete.TransformPoint(left));
            point.x -= size / 2f + 8f;
        }
        if (area.width >= size) point.x = Mathf.Clamp(point.x, area.xMin + size / 2f, area.xMax - size / 2f);
        if (area.height >= size) point.y = Mathf.Clamp(point.y, area.yMin + size / 2f, area.yMax - size / 2f);
        pencil.sizeDelta = new Vector2(size, size);
        pencil.anchoredPosition = point - area.center;
    }

    static GameObject BuildPencil(RectTransform row, SaveSlotButton slot)
    {
        var go = new GameObject(PencilName);
        pencils.Add(go);
        go.layer = row.gameObject.layer;
        var rect = go.AddComponent<RectTransform>();
        rect.SetParent(row, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);

        // A soft rounded button, like the game's STORY / HARD tags, with the pencil inside.
        var background = go.AddComponent<Image>();
        background.sprite = Assets.Rounded;
        background.type = Image.Type.Sliced;
        background.pixelsPerUnitMultiplier = 1.6f;
        background.color = new Color(1f, 1f, 1f, 0.32f);
        var iconGo = new GameObject("Icon");
        iconGo.layer = go.layer;
        var iconRect = iconGo.AddComponent<RectTransform>();
        iconRect.SetParent(rect, false);
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.one;
        iconRect.anchorMin = new Vector2(0.14f, 0.14f);
        iconRect.anchorMax = new Vector2(0.86f, 0.86f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;
        var icon = iconGo.AddComponent<Image>();
        icon.sprite = Assets.Pencil;
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        var button = go.AddComponent<Button>();
        button.targetGraphic = background;
        var colors = button.colors;
        // Brighter pill on hover, darker when pressed (the tint multiplies the pill's colour).
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 1f, 1f, 1.7f);
        colors.pressedColor = new Color(0.55f, 0.55f, 0.55f, 1.4f);
        colors.selectedColor = Color.white;
        colors.colorMultiplier = 1f;
        button.colors = colors;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var slotRef = slot;
        button.onClick.AddListener((UnityAction)new Action(() => RenameBox.Open(slotRef)));
        return go;
    }
}
