using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using LiveStockMarket.Systems;

// ─────────────────────────────────────────────────────────────────────────────
//  RelocationPatches
//
//  Keeps a goat barn's mode (Goats / Sheep / Pigs) and its fleece growth when the
//  player relocates or upgrades it. The game relocates by tearing the old
//  building down and constructing a new one elsewhere; the mode store is keyed by
//  position, so the new barn found nothing at its spot and came up as Goats.
//
//  Vanilla carries its own per-building state across the move in a RelocationData
//  object (Warden of the Wilds' RelocationPatches ride the same object):
//    • LivestockBuilding.PreRelocate runs on the OLD barn when the teardown
//      finishes (or, for an upgrade, right before the new tier is set up). The
//      postfix records the mode and sheep-days against the RelocationData.
//    • The destination's LivestockBuildingBuildSite holds that same RelocationData
//      until the new barn is built, and saves it with the build site. A Save
//      postfix appends the carried mode, and a Load postfix reads it back, so a
//      save made partway through the move keeps the mode. Warden of the Wilds
//      keeps its carried settings in memory only and loses them in that case.
//    • LivestockBuilding.PostRelocate runs on the NEW barn right after it is
//      instantiated, before its Start. The prefix stores the mode for the new
//      position and points the barn at the right setup asset before vanilla
//      adopts the herd; the postfix re-applies the mode-driven name.
//
//  Build-site payload (after vanilla's fields; LivestockBuildingBuildSite has no
//  subclass and its Save writes nothing after base.Save, so the bytes sit at the
//  true end of the site's tagged data and are harmless orphans after an
//  uninstall): int magic 'LSMR', int version (1), int mode, int sheepDays.
//  Written only for a site that carries a barn's mode; the read is a
//  position-restoring peek, so every other build site loads exactly as before.
// ─────────────────────────────────────────────────────────────────────────────

namespace LiveStockMarket.Patches
{
    internal static class RelocationPatches
    {
        internal const int SiteMagic = 0x4C534D52; // 'LSMR'
        private const int SiteVersion = 1;

        private static string Tag => LiveStockMarketMod.LogTag;

        private sealed class Carried
        {
            public GoatBarnMode Mode;
            public int SheepDays;
        }

        private static readonly ConditionalWeakTable<RelocationData, Carried> _carried =
            new ConditionalWeakTable<RelocationData, Carried>();

        public static void Register(HarmonyLib.Harmony harmony)
        {
            try
            {
                var args = new[] { typeof(RelocationData), typeof(ConstructionType) };
                var pre  = AccessTools.Method(typeof(LivestockBuilding), "PreRelocate", args);
                var post = AccessTools.Method(typeof(LivestockBuilding), "PostRelocate", args);
                if (pre == null || post == null)
                {
                    LiveStockMarketMod.Log.Warning(
                        $"{Tag} RelocationPatches: LivestockBuilding.PreRelocate/PostRelocate not found — a relocated Sheep or Pig barn comes back as Goats.");
                    return;
                }
                harmony.Patch(pre, postfix: new HarmonyMethod(typeof(RelocationPatches), nameof(PreRelocatePostfix)));
                harmony.Patch(post,
                    prefix:  new HarmonyMethod(typeof(RelocationPatches), nameof(PostRelocatePrefix)),
                    postfix: new HarmonyMethod(typeof(RelocationPatches), nameof(PostRelocatePostfix)));
                LiveStockMarketMod.Log.Msg(
                    $"{Tag} RelocationPatches: patched LivestockBuilding.PreRelocate/PostRelocate (barn mode and fleece follow a move or upgrade)");

                var save = AccessTools.Method(typeof(LivestockBuildingBuildSite), "Save", new[] { typeof(ES2Writer) });
                var load = AccessTools.Method(typeof(LivestockBuildingBuildSite), "Load", new[] { typeof(ES2Reader) });
                if (save == null || load == null || save.DeclaringType != typeof(LivestockBuildingBuildSite) || load.DeclaringType != typeof(LivestockBuildingBuildSite))
                {
                    // Only the declared override puts the payload at the true end of the
                    // site's data; anything else could land mid-stream. Skip persistence.
                    LiveStockMarketMod.Log.Warning(
                        $"{Tag} RelocationPatches: LivestockBuildingBuildSite.Save/Load not declared — a save made partway through a barn move loses its mode.");
                    return;
                }
                harmony.Patch(save, postfix: new HarmonyMethod(typeof(RelocationPatches), nameof(SiteSavePostfix)));
                harmony.Patch(load, postfix: new HarmonyMethod(typeof(RelocationPatches), nameof(SiteLoadPostfix)));
                LiveStockMarketMod.Log.Msg(
                    $"{Tag} RelocationPatches: patched LivestockBuildingBuildSite.Save/Load (mode survives a save during a move)");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RelocationPatches.Register: {ex}");
            }
        }

        /// <summary>Prepare for removal: a barn still on the move arrives as Goats.
        /// True when the move carried another mode.</summary>
        internal static bool ResetCarriedMode(RelocationData data)
        {
            if (data == null || !_carried.TryGetValue(data, out var carried) || carried.Mode == GoatBarnMode.Goats) return false;
            carried.Mode = GoatBarnMode.Goats;
            return true;
        }

        // ── Old barn: record what moves ──────────────────────────────────────
        private static void PreRelocatePostfix(LivestockBuilding __instance, RelocationData relocationData, ConstructionType constructionType)
        {
            try
            {
                if (!(__instance is GoatBarn barn) || relocationData == null) return;
                var carried = new Carried
                {
                    Mode = GoatBarnModeStore.GetMode(barn),
                    SheepDays = SheepShearing.GetSheepDays(barn),
                };
                _carried.Remove(relocationData);
                _carried.Add(relocationData, carried);

                // The old spot is being vacated: a barn built there later starts as Goats.
                // An upgrade rebuilds on the same spot, so its key stays.
                if (constructionType == ConstructionType.RELOCATE)
                    GoatBarnModeStore.ForgetPosition(barn.transform.position);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RelocationPatches.PreRelocate: {ex.Message}");
            }
        }

        // ── New barn: restore before vanilla adopts the herd ─────────────────
        private static void PostRelocatePrefix(LivestockBuilding __instance, RelocationData relocationData)
        {
            try
            {
                if (!(__instance is GoatBarn barn) || relocationData == null) return;
                if (!_carried.TryGetValue(relocationData, out var carried)) return;
                GoatBarnModeStore.SetSavedModeForPosition(barn.transform.position, carried.Mode);
                SheepShearing.RestoreSheepDays(barn, carried.SheepDays);
                // Points the barn's setup field at the Sheep or Pig clone, which vanilla's
                // PostRelocate hands to the herd it adopts or creates.
                SheepShearing.ApplyMode(barn, onSwitch: false);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RelocationPatches.PostRelocatePrefix: {ex.Message}");
            }
        }

        private static void PostRelocatePostfix(LivestockBuilding __instance, RelocationData relocationData, ConstructionType constructionType)
        {
            try
            {
                if (!(__instance is GoatBarn barn) || relocationData == null) return;
                if (!_carried.TryGetValue(relocationData, out var carried)) return;
                GoatBarnNaming.Apply(barn);   // vanilla named the new instance before the mode was known
                if (carried.Mode == GoatBarnModeStore.DefaultMode && carried.SheepDays <= 0) return;   // a plain goat barn: nothing to report

                // What the new barn actually holds now, so a test log shows the carry landed.
                var mode = GoatBarnModeStore.GetMode(barn);
                int sheepDays = SheepShearing.GetSheepDays(barn);
                string what = constructionType == ConstructionType.RELOCATE ? "Relocated"
                            : constructionType == ConstructionType.UPGRADE || constructionType == ConstructionType.AUTO_UPGRADE ? "Upgraded"
                            : constructionType.ToString();
                string mismatch = mode != carried.Mode || sheepDays != carried.SheepDays
                    ? $" (carried {carried.Mode}, sheep-days {carried.SheepDays})" : "";
                LiveStockMarketMod.Log.Msg(
                    $"{Tag} {what} '{barn.displayName}' ({barn.name}): mode {mode}, sheep-days {sheepDays}{mismatch}.");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RelocationPatches.PostRelocatePostfix: {ex.Message}");
            }
        }

        // ── Build site: the carried mode rides in the save ───────────────────
        private static void SiteSavePostfix(LivestockBuildingBuildSite __instance, ES2Writer writer)
        {
            try
            {
                var data = __instance != null ? __instance.relocationData : null;
                if (data == null || !_carried.TryGetValue(data, out var carried)) return;
                writer.Write(SiteMagic);
                writer.Write(SiteVersion);
                writer.Write((int)carried.Mode);
                writer.Write(carried.SheepDays);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RelocationPatches.SiteSave: {ex.Message}");
            }
        }

        private static void SiteLoadPostfix(LivestockBuildingBuildSite __instance, ES2Reader reader)
        {
            if (reader == null) return;
            var stream = reader.stream;
            long start = stream != null ? stream.Position : -1;
            try
            {
                int magic = reader.Read<int>();
                if (magic != SiteMagic)
                {
                    // No payload behind this site's data (any other build site): rewind
                    // so nothing downstream shifts.
                    if (stream != null && start >= 0) stream.Position = start;
                    return;
                }
                reader.Read<int>();   // version: 1
                int mode = reader.Read<int>();
                int sheepDays = reader.Read<int>();

                var data = __instance != null ? __instance.relocationData : null;
                if (data == null || !GoatBarnModeStore.IsValid(mode)) return;
                _carried.Remove(data);
                _carried.Add(data, new Carried { Mode = (GoatBarnMode)mode, SheepDays = Mathf.Max(0, sheepDays) });
                LiveStockMarketMod.Log.Msg(
                    $"{Tag} RelocationPatches: barn move in progress at '{__instance.name}' carries mode {(GoatBarnMode)mode}, sheep-days {sheepDays}.");
            }
            catch (Exception)
            {
                if (stream != null && start >= 0) stream.Position = start;   // ran off the end of the site's data
            }
        }
    }
}
