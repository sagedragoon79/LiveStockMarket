using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using LiveStockMarket.Systems;

// ─────────────────────────────────────────────────────────────────────────────
//  SheepBarnUiPatches (step 4; map badge and divide-herd picker 1.3.0)
//
//  The livestock widgets pick their sprites from the building's TYPE, so a Sheep
//  or Pig barn shows goats:
//    • the barn window's Misc status block (herd health icon, population icon =
//      the goat "overpopulation" herd sprite) and controls row (herd icon on the
//      divide / slaughter buttons);
//    • the map badge over the building (UIBarnSubWidget: animal picture, count,
//      health and grazing bars), which takes its serialized goatSprite;
//    • each barn in the divide-herd picker (UISelectGameObjectWindow_BarnWidget):
//      animal icon and herd picture.
//  After vanilla's Init, swap them for the mode's icons — the single head for the
//  animal, the double heads for the herd — and re-apply or restore on a mode
//  change, or when the Sheep Model / Pig Model setting changes. The picker's
//  picture of the barn building and the four-state button art (grazing, herd
//  size, divide) stay vanilla.
// ─────────────────────────────────────────────────────────────────────────────

namespace LiveStockMarket.Patches
{
    internal static class SheepBarnUiPatches
    {
        private static string Tag => LiveStockMarketMod.LogTag;

        private static readonly FieldInfo StatusBuilding    = AccessTools.Field(typeof(UISubWidgetLivestockStatus), "livestockBuilding");
        private static readonly FieldInfo StatusAnimalImg   = AccessTools.Field(typeof(UISubWidgetLivestockStatus), "livestockImg");
        private static readonly FieldInfo StatusHerdImg     = AccessTools.Field(typeof(UISubWidgetLivestockStatus), "herdSizeImg");
        private static readonly FieldInfo ControlsBuilding  = AccessTools.Field(typeof(UISubWidgetLivestockControls), "livestockBuilding");
        private static readonly FieldInfo[] ControlsAnimalImgs =
        {
            AccessTools.Field(typeof(UISubWidgetLivestockControls), "livestockImg"),
            AccessTools.Field(typeof(UISubWidgetLivestockControls), "livestockDivideHerdLeftImg"),
            AccessTools.Field(typeof(UISubWidgetLivestockControls), "livestockDivideHerdRightImg"),
            AccessTools.Field(typeof(UISubWidgetLivestockControls), "livestockSlaughterImg"),
        };
        private static readonly FieldInfo BadgeBuilding     = AccessTools.Field(typeof(UIBarnSubWidget), "livestockBuilding");
        private static readonly FieldInfo BadgeAnimalImg    = AccessTools.Field(typeof(UIBarnSubWidget), "livestockSprite");
        private static readonly FieldInfo BadgeGoatSprite   = AccessTools.Field(typeof(UIBarnSubWidget), "goatSprite");
        private static readonly FieldInfo PickerBuilding    = AccessTools.Field(typeof(UISelectGameObjectWindow_BarnWidget), "livestockBuilding");
        private static readonly FieldInfo PickerAnimalImg   = AccessTools.Field(typeof(UISelectGameObjectWindow_BarnWidget), "livestockImg");
        private static readonly FieldInfo PickerHerdImg     = AccessTools.Field(typeof(UISelectGameObjectWindow_BarnWidget), "livestockPopulationImg");

        public static void Register(HarmonyLib.Harmony harmony)
        {
            try
            {
                var args = new[] { typeof(GameObject), typeof(WidgetSetupData) };
                var status = AccessTools.Method(typeof(UISubWidgetLivestockStatus), "Init", args);
                var controls = AccessTools.Method(typeof(UISubWidgetLivestockControls), "Init", args);
                var badge = AccessTools.Method(typeof(UIBarnSubWidget), "Init", args);
                var picker = AccessTools.Method(typeof(UISelectGameObjectWindow_BarnWidget), "Init", new[] { typeof(LivestockBuilding) });
                int patched = 0;
                if (status != null && StatusBuilding != null && StatusAnimalImg != null)
                {
                    harmony.Patch(status, postfix: new HarmonyMethod(typeof(SheepBarnUiPatches), nameof(StatusInitPostfix)));
                    patched++;
                }
                if (controls != null && ControlsBuilding != null)
                {
                    harmony.Patch(controls, postfix: new HarmonyMethod(typeof(SheepBarnUiPatches), nameof(ControlsInitPostfix)));
                    patched++;
                }
                if (badge != null && BadgeBuilding != null && BadgeAnimalImg != null)
                {
                    harmony.Patch(badge, postfix: new HarmonyMethod(typeof(SheepBarnUiPatches), nameof(BadgeInitPostfix)));
                    patched++;
                }
                if (picker != null && PickerBuilding != null && PickerAnimalImg != null)
                {
                    harmony.Patch(picker, postfix: new HarmonyMethod(typeof(SheepBarnUiPatches), nameof(PickerInitPostfix)));
                    patched++;
                }
                GoatBarnModeStore.OnModeChanged += changed => { if (changed is GoatBarn barn) RefreshOpenWindows(barn); };
                LiveStockMarketMod.cfgSheepVisuals?.OnEntryValueChanged.Subscribe((oldValue, newValue) => RefreshOpenWindows(null));
                LiveStockMarketMod.cfgPigVisuals?.OnEntryValueChanged.Subscribe((oldValue, newValue) => RefreshOpenWindows(null));
                if (patched == 4)
                    LiveStockMarketMod.Log.Msg($"{Tag} SheepBarnUiPatches: patched the barn window's livestock status + controls widgets, the map badge and the divide-herd picker (sheep and pig icons)");
                else
                    LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches: only {patched}/4 livestock widgets patched — some barn icons stay goats.");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.Register: {ex}");
            }
        }

        private static void StatusInitPostfix(UISubWidgetLivestockStatus __instance) => ApplyStatus(__instance, null);
        private static void ControlsInitPostfix(UISubWidgetLivestockControls __instance) => ApplyControls(__instance, null);
        private static void BadgeInitPostfix(UIBarnSubWidget __instance) => ApplyBadge(__instance, null);
        private static void PickerInitPostfix(UISelectGameObjectWindow_BarnWidget __instance) => ApplyPicker(__instance, null);

        /// <summary>The map badge: the single head beside the herd count.</summary>
        private static void ApplyBadge(UIBarnSubWidget widget, GoatBarn only)
        {
            try
            {
                var barn = BadgeBuilding.GetValue(widget) as GoatBarn;
                if (barn == null || (only != null && barn != only)) return;
                Set(BadgeAnimalImg, widget, ModeSingle(barn) ?? (BadgeGoatSprite?.GetValue(widget) as Sprite));
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.ApplyBadge: {ex.Message}");
            }
        }

        /// <summary>A barn in the divide-herd picker: the single head and the herd picture.</summary>
        private static void ApplyPicker(UISelectGameObjectWindow_BarnWidget widget, GoatBarn only)
        {
            try
            {
                var barn = PickerBuilding.GetValue(widget) as GoatBarn;
                if (barn == null || (only != null && barn != only)) return;
                var map = GlobalAssets.uiAssetMap;
                Set(PickerAnimalImg, widget, ModeSingle(barn) ?? map?.goatIcon);
                Set(PickerHerdImg,   widget, ModeHerd(barn)   ?? map?.goatOverpopulationIcon);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.ApplyPicker: {ex.Message}");
            }
        }

        private static void ApplyStatus(UISubWidgetLivestockStatus widget, GoatBarn only)
        {
            try
            {
                var barn = StatusBuilding.GetValue(widget) as GoatBarn;
                if (barn == null || (only != null && barn != only)) return;
                var map = GlobalAssets.uiAssetMap;
                Set(StatusAnimalImg, widget, ModeSingle(barn) ?? map?.goatIcon);
                Set(StatusHerdImg,   widget, ModeHerd(barn)   ?? map?.goatOverpopulationIcon);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.ApplyStatus: {ex.Message}");
            }
        }

        private static void ApplyControls(UISubWidgetLivestockControls widget, GoatBarn only)
        {
            try
            {
                var barn = ControlsBuilding.GetValue(widget) as GoatBarn;
                if (barn == null || (only != null && barn != only)) return;
                var sprite = ModeSingle(barn) ?? GlobalAssets.uiAssetMap?.goatIcon;
                foreach (var f in ControlsAnimalImgs) Set(f, widget, sprite);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.ApplyControls: {ex.Message}");
            }
        }

        /// <summary>The mode's animal icon, or null to keep the goat's (no art yet, or visuals off).</summary>
        private static Sprite ModeSingle(GoatBarn barn)
        {
            if (SheepVisuals.WantSheep(barn)) return SheepVisuals.Icon;
            if (PigVisuals.WantPig(barn)) return PigVisuals.Icon;
            return null;
        }

        private static Sprite ModeHerd(GoatBarn barn)
        {
            if (SheepVisuals.WantSheep(barn)) return SheepVisuals.Image;
            if (PigVisuals.WantPig(barn)) return PigVisuals.Image ?? PigVisuals.Icon;
            return null;
        }

        private static void Set(FieldInfo field, object widget, Sprite sprite)
        {
            var img = field?.GetValue(widget) as Image;
            if (img != null && sprite != null) img.sprite = sprite;
        }

        /// <summary>A mode change (one barn) or a Sheep Model / Pig Model change (null =
        /// every barn): redraw the open window, the map badges and the picker.</summary>
        private static void RefreshOpenWindows(GoatBarn barn)
        {
            try
            {
                foreach (var w in UnityEngine.Object.FindObjectsOfType<UISubWidgetLivestockStatus>()) ApplyStatus(w, barn);
                foreach (var w in UnityEngine.Object.FindObjectsOfType<UISubWidgetLivestockControls>()) ApplyControls(w, barn);
                foreach (var w in UnityEngine.Object.FindObjectsOfType<UIBarnSubWidget>()) ApplyBadge(w, barn);
                foreach (var w in UnityEngine.Object.FindObjectsOfType<UISelectGameObjectWindow_BarnWidget>()) ApplyPicker(w, barn);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} SheepBarnUiPatches.Refresh: {ex.Message}");
            }
        }
    }
}
