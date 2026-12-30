using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace LiveStockMarket.Systems
{
    /// <summary>
    /// Butchering yields in Sheep and Pig barns (prefix on SlaughterAnimalInHerd,
    /// before vanilla adds the carcass). The animal still yields the goat carcass;
    /// the bonus, (multiplier − 1) × the carcass recipe's amount per product (meat,
    /// tallow, hide), goes straight to the barn's output. Fractions carry over to the
    /// next animal per barn and product, so a 1.25 multiplier on a small base yield
    /// averages out exactly instead of rounding away.
    ///
    /// A butchered sheep also yields the fleece on its back: the wool left in a
    /// shearing in progress; during the season, nothing if it was already shorn;
    /// otherwise the barn's current per-sheep yield (the same number the next
    /// shearing would give).
    /// </summary>
    internal static class Butchering
    {
        private static string Tag => LiveStockMarketMod.LogTag;

        internal static float SheepMeatMult   => Mathf.Clamp(LiveStockMarketMod.cfgSheepMeatMultiplier?.Value ?? 1.25f, 0.1f, 10f);
        internal static float SheepTallowMult => Mathf.Clamp(LiveStockMarketMod.cfgSheepTallowMultiplier?.Value ?? 1.5f, 0.1f, 10f);
        internal static float SheepHideMult   => Mathf.Clamp(LiveStockMarketMod.cfgSheepHideMultiplier?.Value ?? 1f, 0.1f, 10f);

        private static readonly FieldInfo ManuDefByStatus = AccessTools.Field(typeof(LivestockBuilding), "manuDefByStatus");
        private static bool _loggedMissing;

        public static void OnSlaughter(GoatBarn barn, LivestockAnimal animal)
        {
            try
            {
                if (barn == null || animal == null) return;
                var mode = GoatBarnModeStore.GetMode(barn);
                if (mode == GoatBarnMode.Goats) return;
                var herd = barn.herd;
                if (herd == null || !animal.isFullyGrown || herd.animalsInHerdRO == null || !herd.animalsInHerdRO.Contains(animal)) return;
                if (mode == GoatBarnMode.Pigs) PigSounds.PlaySqueal(animal.transform.position);   // its last sound; vanilla destroys the object right after
                if (barn.storage == null) return;
                var state = SheepBarnState.GetOrAdd(barn);

                var parts = new List<string>();
                var byStatus = ManuDefByStatus?.GetValue(barn) as Dictionary<LivestockHealthStatus, ManufactureDefinition>;
                if (byStatus == null) LogMissing("manuDefByStatus not found");
                else if (byStatus.TryGetValue(herd.healthStatusIndicator, out var def) && def != null && def.producedItems != null)
                {
                    foreach (var p in def.producedItems)
                    {
                        if (p == null || p.item == null) continue;
                        float extra = (MultiplierFor(mode, p.item.itemID) - 1f) * p.numItemsProduced;
                        int bonus = TakeWhole(state, p.item.itemID, extra);
                        if (bonus <= 0) continue;
                        uint added = barn.storage.AddItems(new ItemBundle(p.item, (uint)bonus, 100u));
                        parts.Add($"+{added} {p.itemName}");
                    }
                }

                if (mode == GoatBarnMode.Sheep && state != null)
                {
                    int fleece = FleeceOf(animal, state);
                    var gm = UnitySingleton<GameManager>.Instance;
                    var wbm = gm != null ? gm.workBucketManager : null;
                    if (fleece > 0 && wbm != null && wbm.itemByItemIDRO.TryGetValue(WoolItem.ItemId, out var wool))
                    {
                        uint added = barn.storage.AddItems(new ItemBundle(wool, (uint)fleece, 100u));
                        parts.Add($"+{added} {WoolItem.ItemName} (fleece)");
                    }
                }

                if (parts.Count > 0)
                    LiveStockMarketMod.Log.Msg(
                        $"{Tag} {(mode == GoatBarnMode.Pigs ? "Pig" : "Sheep")} butchered at '{barn.displayName}' ({herd.healthStatusIndicator}): {string.Join(", ", parts.ToArray())} on top of the carcass.");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} Butchering.OnSlaughter: {ex.Message}");
            }
        }

        /// <summary>Wool on a sheep's back: what a shearing in progress has left, nothing
        /// if it was shorn this season, else the barn's current per-sheep yield.</summary>
        private static int FleeceOf(LivestockAnimal animal, SheepBarnState state)
        {
            if (animal.milkUnitsRemaining > 0) return (int)animal.milkUnitsRemaining;
            if (SheepShearing.InSeason(SheepShearing.DayOfYear()) && animal.milkingCooldownDays > 0f) return 0;
            return SheepShearing.CurrentYield(state);
        }

        private static float MultiplierFor(GoatBarnMode mode, ItemID id)
        {
            bool pigs = mode == GoatBarnMode.Pigs;
            if (id == ItemID.Meat)   return pigs ? PigHusbandry.MeatMult   : SheepMeatMult;
            if (id == ItemID.Tallow) return pigs ? PigHusbandry.TallowMult : SheepTallowMult;
            if (id == ItemID.Hide)   return pigs ? PigHusbandry.HideMult   : SheepHideMult;
            return 1f;
        }

        /// <summary>Adds the extra to the barn's carried fraction for that product and
        /// returns the whole units now due. Multipliers at or below 1 add nothing.</summary>
        private static int TakeWhole(SheepBarnState state, ItemID id, float extra)
        {
            if (extra <= 0f) return 0;
            if (state == null) return Mathf.FloorToInt(extra);
            state.ButcherCarry.TryGetValue(id, out float carry);
            carry += extra;
            int whole = Mathf.FloorToInt(carry + 0.0001f);
            state.ButcherCarry[id] = Mathf.Max(0f, carry - whole);
            return whole;
        }

        private static void LogMissing(string what)
        {
            if (_loggedMissing) return;
            _loggedMissing = true;
            LiveStockMarketMod.Log.Warning($"{Tag} Butchering: {what}.");
        }
    }
}
