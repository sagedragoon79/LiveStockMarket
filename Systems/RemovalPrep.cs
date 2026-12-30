using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using LiveStockMarket.Patches;

namespace LiveStockMarket.Systems
{
    /// <summary>
    /// Prepare for removal (1.3.0): a switch that makes the open save load cleanly in
    /// the game without Live-Stock Market. It acts on the loaded game only, and it is
    /// never armed across a restart or another save.
    ///
    /// Turning it on:
    ///   • switches every Sheep and Pig barn back to Goats, including a barn on the move;
    ///   • holds every livestock building at its vanilla maximum for the rest of the
    ///     session (LivestockCapacity.ForceVanilla): herd-size settings above it come
    ///     down, and vanilla's setter sends the extra animals to the butcher;
    ///   • finishes the in-progress work orders of the mod's recipes (garments, tallow
    ///     candles) and turns those recipes off in every building;
    ///   • resets the quota and production limit of wool and the garments, clears their
    ///     per-storage quotas and Trading Center requests, and takes them out of every
    ///     storage filter;
    ///   • converts every stack, keeping wear: wool → hides one for one, Winter Boots →
    ///     shoes, Winter Cloak → hide coat, Woolen Clothes → linen clothes (each mod
    ///     item's template). Converted stock stays where it was, except where the
    ///     owner has no use for it (a barn, a workshop that doesn't use the item) or a
    ///     villager already wears the vanilla item: then it is dropped beside the owner
    ///     for haulers.
    ///
    /// While it is on, every save repeats the clean-up first (new stock, a garment a
    /// trader sold), leaves the mod's names out of the village statistics, and writes
    /// any mod item it could not reach (in a hauler's or wagon's hands, which can't be
    /// converted mid-delivery) under its vanilla name.
    ///
    /// Why each step exists — what a save loaded without the mod chokes on — is in the
    /// knowledge base, items-system.md ("Making a save safe to load without the mod").
    /// </summary>
    internal static class RemovalPrep
    {
        /// <summary>True once the open save has been prepared, until another game loads.</summary>
        internal static bool Active { get; private set; }

        private const string ModRecipeGuidPrefix = "5a1c0f0e-4c6d-4e00-9e01-";   // GarmentRecipes and AltRecipes

        private static string Tag => LiveStockMarketMod.LogTag;
        private static MelonPreferences_Entry<bool> Switch => LiveStockMarketMod.cfgPrepareForRemoval;

        private static bool _writingSwitch;
        private static int _namesSwapped;

        private static readonly FieldInfo    WorkOrdersField       = AccessTools.Field(typeof(Building), "workOrders");
        private static readonly MethodInfo   AssignedRequestSetter = AccessTools.PropertySetter(typeof(TradeWagon), "assignedRequestedItemID");
        private static readonly FieldInfo    RaiderGroupsField     = AccessTools.Field(typeof(CombatManager), "groupIDToRaiderGroup");
        private static readonly FieldInfo    StolenItemsField      = AccessTools.Field(typeof(RaiderGroup), "stolenItems");
        private static readonly FieldInfo    DroppedItemsField     = AccessTools.Field(typeof(RaiderGroup), "droppedItems");
        private static readonly PropertyInfo RaiderStolenProp      = AccessTools.Property(typeof(Raider), "stolenInventory");
        private static readonly PropertyInfo RaiderPermanentProp   = AccessTools.Property(typeof(Raider), "permanentInventory");

        /// <summary>What one pass did, for the log.</summary>
        private sealed class Report
        {
            public readonly Dictionary<string, uint> Converted = new Dictionary<string, uint>();
            public uint Dropped, Lost;
            public int OrdersFinished, RecipesOff, Quotas, StorageQuotas, Filters, TradeRequests, RaiderLoot, Relocations, Demand;

            public void Add(ModItemDef def, uint n)
            {
                Converted.TryGetValue(def.Name, out uint had);
                Converted[def.Name] = had + n;
            }

            public bool Empty => Converted.Count == 0 && Dropped == 0 && Lost == 0 && OrdersFinished == 0 && RecipesOff == 0
                && Quotas == 0 && StorageQuotas == 0 && Filters == 0 && TradeRequests == 0 && RaiderLoot == 0 && Relocations == 0 && Demand == 0;

            public override string ToString()
            {
                var parts = new List<string>();
                foreach (var kv in Converted)
                {
                    var def = ModItems.Get(kv.Key);
                    parts.Add($"{kv.Value} {kv.Key} → {(def != null ? def.TemplateName : "?")}");
                }
                if (Dropped > 0)        parts.Add($"{Dropped} dropped beside their owner for haulers");
                if (Lost > 0)           parts.Add($"{Lost} lost (could not be dropped)");
                if (OrdersFinished > 0) parts.Add($"{OrdersFinished} work order(s) finished");
                if (RecipesOff > 0)     parts.Add($"{RecipesOff} recipe(s) turned off");
                if (Quotas > 0)         parts.Add($"{Quotas} quota or production limit(s) reset");
                if (StorageQuotas > 0)  parts.Add($"{StorageQuotas} storage quota(s) cleared");
                if (Filters > 0)        parts.Add($"{Filters} storage filter(s) cleaned");
                if (TradeRequests > 0)  parts.Add($"{TradeRequests} trade request(s) cleared");
                if (RaiderLoot > 0)     parts.Add($"{RaiderLoot} raider loot entr(ies) merged");
                if (Relocations > 0)    parts.Add($"{Relocations} building move(s) cleaned");
                if (Demand > 0)         parts.Add($"{Demand} demand marker(s) dropped");
                return parts.Count > 0 ? string.Join(", ", parts.ToArray()) : "nothing to convert";
            }
        }

        // ── Registration and the switch ──────────────────────────────────────
        public static void Register(HarmonyLib.Harmony harmony)
        {
            var sw = Switch;
            if (sw == null) return;
            if (sw.Value) SetSwitch(false);   // never armed across a restart
            sw.OnEntryValueChanged.Subscribe((oldValue, newValue) => OnSwitchChanged(newValue));

            Patch(harmony, typeof(Item), "Save", new[] { typeof(ES2Writer) }, nameof(ItemSavePrefix), null, null,
                "mod items still in transit are saved under their vanilla names");
            // 1.1: (string, bool isHighMemoryAutoSave); 1.2 added bool isAutoSave.
            var saveArgs = AccessTools.Method(typeof(SaveManager), "SaveInternal", new[] { typeof(string), typeof(bool), typeof(bool) }) != null
                ? new[] { typeof(string), typeof(bool), typeof(bool) }
                : new[] { typeof(string), typeof(bool) };
            Patch(harmony, typeof(SaveManager), "SaveInternal", saveArgs, nameof(SaveInternalPrefix), nameof(SaveInternalPostfix), null,
                "clean-up before each save");
            Patch(harmony, typeof(VillageStats), "Save", new[] { typeof(ES2Writer) }, nameof(VillageStatsSavePrefix), null, nameof(VillageStatsSaveFinalizer),
                "village statistics saved without the mod's item names");
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string method, Type[] args, string prefix, string postfix, string finalizer, string what)
        {
            try
            {
                var target = AccessTools.Method(type, method, args);
                if (target == null)
                {
                    LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep: {type.Name}.{method} not found — {what} is off.");
                    return;
                }
                harmony.Patch(target,
                    prefix:    prefix    != null ? new HarmonyMethod(typeof(RemovalPrep), prefix)    : null,
                    postfix:   postfix   != null ? new HarmonyMethod(typeof(RemovalPrep), postfix)   : null,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(RemovalPrep), finalizer) : null);
                LiveStockMarketMod.Log.Msg($"{Tag} RemovalPrep: patched {target.DeclaringType.Name}.{method} ({what})");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep: patching {type.Name}.{method} failed: {ex.Message}");
            }
        }

        /// <summary>A game loading (the Frontier or Map scene): a prepared session ends and
        /// the switch turns off.</summary>
        public static void OnSceneLoaded()
        {
            if (Active)
            {
                Active = false;
                LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal: another game is loading, so the switch is off again.");
            }
            LivestockCapacity.ForceVanilla = false;
            _pending = 0;
            if (Switch != null && Switch.Value) SetSwitch(false);
        }

        /// <summary>Sets the switch without acting on it, and writes the file: MelonLoader
        /// reloads MelonPreferences.cfg when it changes, so a stale "true" left in the file
        /// would switch it back on, and prepare whatever save is open, the next time
        /// anything edits that file.</summary>
        private static void SetSwitch(bool value)
        {
            _writingSwitch = true;
            try
            {
                Switch.Value = value;
                LiveStockMarketMod.cfgCategory?.SaveToFile(false);
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep: saving the switch failed: {ex.Message}");
            }
            finally { _writingSwitch = false; }
        }

        private static volatile int _pending;   // 0 = nothing, 1 = turned on, 2 = turned off

        /// <summary>The change can arrive from MelonLoader's file watcher on a worker thread
        /// (a hand edit of MelonPreferences.cfg), so it only queues; Tick acts on the main thread.</summary>
        private static void OnSwitchChanged(bool on)
        {
            if (_writingSwitch) return;
            _pending = on ? 1 : 2;
        }

        /// <summary>Called every frame from OnUpdate.</summary>
        public static void Tick()
        {
            int pending = _pending;
            if (pending == 0) return;
            _pending = 0;
            Apply(pending == 1);
        }

        private static void Apply(bool on)
        {
            try
            {
                if (on)
                {
                    if (Active) return;
                    var gm = UnitySingleton<GameManager>.Instance;
                    if (!LiveStockMarketMod.InMap || gm == null || !gm.isGameFinishedLoading || gm.isShuttingDownOrUnloading
                        || gm.resourceManager == null || gm.workBucketManager == null || !ModItems.IsRegistered)
                    {
                        LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal: load the save you want to prepare first. The switch turned itself back off.");
                        SetSwitch(false);
                        return;
                    }
                    Prepare(gm);
                }
                else if (Active)
                {
                    Active = false;
                    LivestockCapacity.ForceVanilla = false;
                    LivestockCapacity.ApplyPrefs();
                    LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal turned off: herd sizes follow the capacity settings again. " +
                        "Converted items, the goat barns and the turned-off recipes stay as they are.");
                }
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep.OnSwitchChanged: {ex}");
            }
        }

        private static void Prepare(GameManager gm)
        {
            Active = true;
            int barns = SwitchBarnsToGoats();
            LivestockCapacity.ForceVanilla = true;
            LivestockCapacity.ApplyPrefs();   // logs how many buildings came down to the vanilla maximum
            var r = new Report();
            Clean(gm, r);
            LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal: {barns} Sheep or Pig barn(s) switched to Goats; " +
                $"every herd held at its vanilla maximum (the butcher takes the extra animals); {r}. " +
                "Save the game, then remove the mod. Saves made while the switch is on repeat the clean-up first.");
        }

        private static int SwitchBarnsToGoats()
        {
            int n = 0;
            foreach (var barn in UnityEngine.Object.FindObjectsOfType<GoatBarn>())
            {
                if (barn == null || GoatBarnModeStore.GetMode(barn) == GoatBarnMode.Goats) continue;
                GoatBarnModeStore.SetMode(barn, GoatBarnMode.Goats);   // the button's path: setup asset, name, look, producer lists
                n++;
            }
            return n;
        }

        // ── The repeatable clean-up (on the switch and before every save) ────
        private static void Clean(GameManager gm, Report r)
        {
            _warnings = 0;
            Step("recipes", () => FinishModRecipes(gm, r));
            Step("quotas", () => ResetQuotas(gm, r));
            Step("storage filters", () => CleanStorageBuildings(gm, r));
            Step("trade requests", () => ClearTradeRequests(gm, r));
            Step("trading center tables", () => ClearTradingCenterTables(gm, r));
            Step("raider loot", () => CleanRaiders(gm, r));
            Step("stock", () => ConvertStock(gm, r));
            Step("building moves", () => CleanRelocations(gm, r));
            Step("item counts", () => gm.resourceManager.UpdateItemCounts());
        }

        private static void Step(string what, Action action)
        {
            try { action(); }
            catch (Exception ex) { LiveStockMarketMod.Log.Warning($"{Tag} Prepare for removal: {what} step failed: {ex.Message}"); }
        }

        private static int _warnings;

        /// <summary>One building, storage or order at a time: a failure skips only that
        /// one. The first few failures of a pass are logged.</summary>
        private static void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                if (_warnings++ < 5) LiveStockMarketMod.Log.Warning($"{Tag} Prepare for removal: {what}: {ex.Message}");
            }
        }

        internal static bool IsModRecipe(ManufactureDefinition def)
        {
            if (def == null) return false;
            if (def.name != null && def.name.StartsWith("LSM_", StringComparison.Ordinal)) return true;
            try { return IsModRecipeGuid(def.guid.ToString()); } catch { return false; }
        }

        private static bool IsModRecipeGuid(string guid)
            => !string.IsNullOrEmpty(guid) && guid.StartsWith(ModRecipeGuidPrefix, StringComparison.OrdinalIgnoreCase);

        private static bool IsModOrder(ManufactureWorkOrder order)
            => order != null && (order.manufactureDefinition != null ? IsModRecipe(order.manufactureDefinition) : IsModRecipeGuid(order.manufactureDefinitionSavedGuid));

        private static Item Lookup(WorkBucketManager wbm, ItemID id)
            => wbm != null && wbm.itemByItemIDRO.TryGetValue(id, out var item) ? item : null;

        /// <summary>Finishes the mod's in-progress work orders (their output is converted
        /// next) and turns the mod's recipes off, so the save names no mod recipe.</summary>
        private static void FinishModRecipes(GameManager gm, Report r)
        {
            foreach (var b in gm.resourceManager.allBuildingsRO)
            {
                var defs = b != null ? b.manufactureDefinitions : null;
                if (defs == null || !defs.Exists(IsModRecipe)) continue;
                Guard($"recipes at '{b.name}'", () =>
                {
                    if (WorkOrdersField?.GetValue(b) is List<ManufactureWorkOrder> orders)
                    {
                        foreach (var order in orders.ToArray())
                        {
                            if (order == null || order.completed || !IsModOrder(order)) continue;
                            order.CompleteWorkOrder();
                            r.OrdersFinished++;
                        }
                    }
                    foreach (var def in defs.ToArray())
                    {
                        if (!IsModRecipe(def)) continue;
                        bool enabled = !b.manufactureDefEnabledDict.TryGetValue(def, out bool on) || on;
                        if (!enabled) continue;
                        b.SetManufactureDefStatus(def, false);
                        r.RecipesOff++;
                    }
                    b.DebugCheckWorkAvailability();   // drops the stocking requests for wool
                });
            }
        }

        /// <summary>A quota or production-limit record for a mod item makes vanilla's
        /// ResourceManager.Load stop partway; the default settings write no record.</summary>
        private static void ResetQuotas(GameManager gm, Report r)
        {
            var rm = gm.resourceManager;
            foreach (var def in ModItems.All)
            {
                var info = rm.GetItemInfo(def.Name);
                if (info == null) continue;
                bool limited = info.areProductionLimitsEnabled || info.isProductionLimited;
                if (!limited && info.autoMinQuota
                    && info.minQuota == ResourceManager.ItemInfo.minQuotaDefault && info.maxQuota == ResourceManager.ItemInfo.maxQuotaDefault) continue;

                info.areProductionLimitsEnabled = false;
                info.isProductionLimited = false;
                info.autoMinQuota = true;
                info.minQuota = ResourceManager.ItemInfo.minQuotaDefault;
                info.maxQuota = ResourceManager.ItemInfo.maxQuotaDefault;
                r.Quotas++;

                // A producer stopped by the limit saves that state; release it.
                var item = Lookup(gm.workBucketManager, def.Id);
                if (limited && item != null)
                    foreach (var b in rm.GetBuildingsByProducedItem(item))
                        b?.OnProductionLimitRemoved(def.Id);
            }
        }

        /// <summary>Filters: unknown names survive a load on the relocation path and
        /// leave duplicates once renamed. Per-storage quotas are saved by raw ItemID.</summary>
        private static void CleanStorageBuildings(GameManager gm, Report r)
        {
            foreach (var b in gm.resourceManager.allBuildingsRO)
            {
                if (!(b is StorageBuilding sb)) continue;
                bool changed = false;
                var allowable = WoolItemPatches.AllowableList(sb);
                if (allowable != null && allowable.RemoveAll(ModItems.IsModItem) > 0) changed = true;
                var user = sb.userDefinedAllowableItems;
                if (user != null && user.RemoveAll(ModItems.IsModItem) > 0) changed = true;
                if (changed)
                {
                    r.Filters++;
                    sb.OnUserDefinedAllowableItemsChanged();
                }

                var quotas = sb.quotaHandler;
                if (quotas == null) continue;
                foreach (var def in ModItems.All)
                {
                    if (quotas.quotasByItemID != null && quotas.quotasByItemID.ContainsKey(def.Id))
                    {
                        quotas.ClearQuotasForItem(def.Id);
                        r.StorageQuotas++;
                    }
                    if (quotas.cachedQuotasByItemID != null && quotas.cachedQuotasByItemID.Remove(def.Id)) r.StorageQuotas++;
                }
            }
        }

        /// <summary>A Trading Center request saved as a mod ItemID breaks the next merchant.</summary>
        private static void ClearTradeRequests(GameManager gm, Report r)
        {
            var rm = gm.resourceManager;
            foreach (var tp in rm.tradingPostsRO)
            {
                if (tp == null || ModItems.Get(tp.requestedItemID) == null) continue;
                tp.SetRequestedItemID(ItemID.Unassigned);
                r.TradeRequests++;
            }
            foreach (var wagon in rm.tradeWagonsRO)
            {
                if (wagon == null || ModItems.Get(wagon.assignedRequestedItemID) == null || AssignedRequestSetter == null) continue;
                AssignedRequestSetter.Invoke(wagon, new object[] { ItemID.Unassigned });
                r.TradeRequests++;
            }
        }

        // 1.2 Trading Center tables, all keyed by item name (reflection: absent in 1.1).
        // A town quota for an unknown name throws every month in UpdateQuotaTarget; the
        // rest are inert without the mod and are cleared for a tidy save.
        private static readonly string[] TradingPostNameTables = { "townStorageQuotas", "traderStorageQuotas", "itemTransferOverrideMonthsRemaining" };
        private static readonly MethodInfo RemoveAutoBuy  = AccessTools.Method(typeof(TradingPost), "RemoveAutoBuy", new[] { typeof(string) });
        private static readonly MethodInfo RemoveAutoSell = AccessTools.Method(typeof(TradingPost), "RemoveAutoSell", new[] { typeof(string) });
        private static readonly FieldInfo AutoTransferSet = AccessTools.Field(typeof(TradingPost), "autoTransferSet");
        private static readonly FieldInfo SupplyDemandDict = AccessTools.Field(typeof(TradeManager), "supplyDemandDict");

        private static void ClearTradingCenterTables(GameManager gm, Report r)
        {
            foreach (var post in gm.resourceManager.tradingPostsRO)
            {
                if (post == null) continue;
                foreach (var def in ModItems.All)
                {
                    foreach (var name in TradingPostNameTables)
                        if (AccessTools.Field(typeof(TradingPost), name)?.GetValue(post) is IDictionary table && table.Contains(def.Name))
                        {
                            table.Remove(def.Name);
                            r.TradeRequests++;
                        }
                    if (AutoTransferSet?.GetValue(post) is HashSet<string> transfers && transfers.Remove(def.Name)) r.TradeRequests++;
                    // Removing a missing entry is a no-op; the methods exist only in 1.2.
                    RemoveAutoBuy?.Invoke(post, new object[] { def.Name });
                    RemoveAutoSell?.Invoke(post, new object[] { def.Name });
                }
            }
            if (SupplyDemandDict?.GetValue(gm.tradeManager) is IDictionary prices)
                foreach (var def in ModItems.All)
                    if (prices.Contains(def.Name)) { prices.Remove(def.Name); r.TradeRequests++; }
        }

        /// <summary>A raid's loot tables are item-keyed dictionaries: two keys that load as
        /// the same item throw. Mod keys merge into the vanilla key.</summary>
        private static void CleanRaiders(GameManager gm, Report r)
        {
            var cm = gm.combatManager;
            if (cm == null) return;
            var wbm = gm.workBucketManager;
            if (RaiderGroupsField?.GetValue(cm) is IDictionary groups)
            {
                foreach (var g in groups.Values)
                {
                    if (g == null) continue;
                    r.RaiderLoot += MergeLoot(StolenItemsField?.GetValue(g) as Dictionary<Item, uint>, wbm);
                    r.RaiderLoot += MergeLoot(DroppedItemsField?.GetValue(g) as Dictionary<Item, uint>, wbm);
                }
            }
            if (cm.raidersRO == null) return;
            foreach (var raider in cm.raidersRO)
            {
                if (raider == null) continue;
                Guard($"raider '{raider.name}'", () =>
                {
                    ConvertPlain(RaiderStolenProp?.GetValue(raider, null) as ItemStorage, raider.gameObject, wbm, r, villager: null);
                    ConvertPlain(RaiderPermanentProp?.GetValue(raider, null) as ItemStorage, raider.gameObject, wbm, r, villager: null);
                });
            }
        }

        private static int MergeLoot(Dictionary<Item, uint> loot, WorkBucketManager wbm)
        {
            if (loot == null || loot.Count == 0) return 0;
            int merged = 0;
            foreach (var key in new List<Item>(loot.Keys))
            {
                var def = key != null ? ModItems.Get(key.itemID) : null;
                var vanilla = def != null ? Lookup(wbm, def.TemplateId) : null;
                if (vanilla == null) continue;
                uint n = loot[key];
                loot.Remove(key);
                loot.TryGetValue(vanilla, out uint had);
                loot[vanilla] = had + n;
                merged++;
            }
            return merged;
        }

        // ── Stock ────────────────────────────────────────────────────────────
        private static void ConvertStock(GameManager gm, Report r)
        {
            var rm = gm.resourceManager;
            var wbm = gm.workBucketManager;
            var visited = new HashSet<ReservableItemStorage>();

            foreach (var b in rm.allBuildingsRO)
            {
                if (b == null) continue;
                Guard($"stock at '{b.name}'", () =>
                {
                    // A barn has no use for hides: they go beside it for the haulers.
                    ConvertReservable(b.storage, b, wbm, r, visited, dropAll: b is LivestockBuilding);
                    ConvertReservable(b.manufacturingStorage, b, wbm, r, visited, dropAll: false, inputsOf: b);
                    if (b is Residence home) ConvertReservable(home.residentsStorage, b, wbm, r, visited, dropAll: false);
                    if (b is TradingPost post) ConvertReservable(post.traderStorage, b, wbm, r, visited, dropAll: false);
                });
            }
            foreach (var wagon in rm.tradeWagonsRO)
                if (wagon != null) Guard($"merchant '{wagon.name}'", () => ConvertReservable(wagon.storage, wagon, wbm, r, visited, dropAll: false));
            foreach (var v in rm.villagersRO)
                if (v != null) Guard($"villager '{v.name}'", () => ConvertPlain(v.permanentInventory, v.gameObject, wbm, r, villager: v));   // carried goods (temporaryInventory) are left to the save-time rename

            // Everything else that holds stock: piles, wagons, build sites.
            foreach (var rs in UnityEngine.Object.FindObjectsOfType<ReservableItemStorage>(true))
                if (rs != null) Guard($"storage on '{rs.name}'", () => ConvertReservable(rs, rs, wbm, r, visited, dropAll: false));
        }

        /// <summary>
        /// Converts the mod stacks of one reservable storage. Reservations on them are
        /// cancelled the vanilla way first (CancelReservationsAndRemoveItem). The vanilla
        /// stack is added before the mod stack is removed, so a pile that empties never
        /// destroys itself first. inputsOf: a workshop's input storage keeps the stock
        /// only when one of its recipes uses the vanilla item.
        /// </summary>
        private static void ConvertReservable(ReservableItemStorage rs, Component owner, WorkBucketManager wbm, Report r,
            HashSet<ReservableItemStorage> visited, bool dropAll, Building inputsOf = null)
        {
            if (rs == null || !visited.Add(rs)) return;
            var bundles = rs.GetCopyOfAllItems();
            if (bundles == null) return;
            foreach (var copy in bundles)
            {
                var def = copy != null ? ModItems.Get(copy.itemID) : null;
                if (def == null || copy.numberOfItems == 0) continue;
                if (copy.needed)
                {
                    rs.CancelReservationsAndRemoveItem(copy, rs.gameObject);   // a demand marker, not goods
                    r.Demand++;
                    continue;
                }
                var vanilla = Lookup(wbm, def.TemplateId);
                if (vanilla == null) continue;
                var converted = new ItemBundle(vanilla);
                converted.AddItems(copy);   // the wear histogram, slot by slot

                bool drop = dropAll || (inputsOf != null && inputsOf.GetSourceItemDefinition(vanilla) == null);
                if (drop)
                {
                    rs.CancelReservationsAndRemoveItem(copy, rs.gameObject);
                    Drop(converted, owner != null ? owner.transform.position : rs.transform.position, owner != null ? owner.gameObject : rs.gameObject, r);
                }
                else
                {
                    rs.AddItems(converted);
                    rs.CancelReservationsAndRemoveItem(copy, rs.gameObject);
                }
                r.Add(def, copy.numberOfItems);
            }
        }

        /// <summary>Converts a plain inventory (a villager's worn clothing, a raider's
        /// loot). A villager who already wears the vanilla item gets no second one: a
        /// second coat would double its warmth and armor, so it goes on the ground.</summary>
        private static void ConvertPlain(ItemStorage inv, GameObject owner, WorkBucketManager wbm, Report r, Villager villager)
        {
            if (inv == null || owner == null) return;
            foreach (var def in ModItems.All)
            {
                var item = Lookup(wbm, def.Id);
                var vanilla = Lookup(wbm, def.TemplateId);
                if (item == null || vanilla == null) continue;
                var copy = inv.GetCopyOfItemBundle(item);   // raw: GarmentPatches substitutes only in GetItemCount
                if (copy == null || copy.numberOfItems == 0) continue;
                var converted = new ItemBundle(vanilla);
                converted.AddItems(copy);

                var held = villager != null ? inv.GetCopyOfItemBundle(vanilla) : null;
                if (held != null && held.numberOfItems > 0)
                {
                    inv.RemoveItems(item, copy.numberOfItems, owner);
                    Drop(converted, owner.transform.position, owner, r);
                }
                else
                {
                    inv.AddItems(converted);   // first, so a villager never reads as missing it
                    inv.RemoveItems(item, copy.numberOfItems, owner);
                }
                r.Add(def, copy.numberOfItems);
            }
        }

        // MiscUtilities.DropItemBundleOnGround: 5 parameters in 1.1, 6 in 1.2 (bool isStolen).
        // A direct call binds to the build's game version, so it is called by reflection.
        private static readonly MethodInfo DropMethod =
            AccessTools.Method(typeof(MiscUtilities), "DropItemBundleOnGround",
                new[] { typeof(ItemBundle), typeof(Vector3), typeof(float), typeof(float), typeof(GameObject), typeof(bool) })
            ?? AccessTools.Method(typeof(MiscUtilities), "DropItemBundleOnGround",
                new[] { typeof(ItemBundle), typeof(Vector3), typeof(float), typeof(float), typeof(GameObject) });

        private static bool DropOnGround(ItemBundle bundle, Vector3 position, GameObject instigator)
        {
            if (DropMethod == null) return false;
            var args = DropMethod.GetParameters().Length == 6
                ? new object[] { bundle, position, 1.5f, 1.5f, instigator, false }
                : new object[] { bundle, position, 1.5f, 1.5f, instigator };
            return DropMethod.Invoke(null, args) is bool dropped && dropped;
        }

        private static void Drop(ItemBundle bundle, Vector3 position, GameObject instigator, Report r)
        {
            if (bundle == null || bundle.numberOfItems == 0) return;
            if (DropOnGround(bundle, position, instigator)) r.Dropped += bundle.numberOfItems;
            else r.Lost += bundle.numberOfItems;
        }

        // ── Buildings on the move ────────────────────────────────────────────
        /// <summary>A build site carries the moving building's stock, filters, quotas,
        /// request and work orders in its RelocationData, and saves it.</summary>
        private static void CleanRelocations(GameManager gm, Report r)
        {
            var queue = gm.buildManager != null ? gm.buildManager.buildQueue : null;
            var sites = queue != null ? queue.buildSitesRO : null;
            if (sites == null) return;
            var wbm = gm.workBucketManager;
            foreach (var site in sites)
            {
                var data = site != null ? site.relocationData : null;
                if (data == null) continue;
                bool touched = RelocationPatches.ResetCarriedMode(data);
                touched |= ConvertList(data.publicStorageContents, wbm, r);
                touched |= ConvertList(data.residentStorageContents, wbm, r);
                touched |= ConvertList(data.merchantStorageContents, wbm, r);
                touched |= ConvertList(data.traderStorageContents, wbm, r);
                touched |= ConvertList(data.manufacturingStorageContents, wbm, r);
                if (data.userDefinedAllowableItems != null && data.userDefinedAllowableItems.RemoveAll(ModItems.IsModItem) > 0) touched = true;
                if (data.allowableItems != null && data.allowableItems.RemoveAll(ModItems.IsModItem) > 0) touched = true;
                foreach (var def in ModItems.All)
                {
                    if (data.quotasByItemID != null && data.quotasByItemID.Remove(def.Id)) touched = true;
                    if (data.cachedQuotasByItemID != null && data.cachedQuotasByItemID.Remove(def.Id)) touched = true;
                }
                if (ModItems.Get(data.requestedItemID) != null) { data.requestedItemID = ItemID.Unassigned; touched = true; }
                // A mod-recipe order that can't find its recipe after the move idles the workshop for good.
                if (data.workOrders != null && data.workOrders.RemoveAll(IsModOrder) > 0) touched = true;
                if (touched) r.Relocations++;
            }
        }

        /// <summary>Converts mod bundles in a saved stock list, merging into a vanilla
        /// bundle already in the list.</summary>
        private static bool ConvertList(List<ItemBundle> list, WorkBucketManager wbm, Report r)
        {
            if (list == null || list.Count == 0) return false;
            bool touched = false;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var bundle = list[i];
                var def = bundle != null ? ModItems.Get(bundle.itemID) : null;
                if (def == null) continue;
                touched = true;
                list.RemoveAt(i);
                if (bundle.needed) { r.Demand++; continue; }
                var vanilla = Lookup(wbm, def.TemplateId);
                if (vanilla == null) { r.Lost += bundle.numberOfItems; continue; }
                var into = list.Find(b => b != null && !b.needed && b.itemID == def.TemplateId);
                if (into != null) into.AddItems(bundle);
                else
                {
                    var converted = new ItemBundle(vanilla);
                    converted.AddItems(bundle);
                    list.Add(converted);
                }
                r.Add(def, bundle.numberOfItems);
            }
            return touched;
        }

        // ── Save hooks (only while prepared) ─────────────────────────────────
        private static void SaveInternalPrefix()
        {
            _namesSwapped = 0;
            if (!Active) return;
            try
            {
                var gm = UnitySingleton<GameManager>.Instance;
                if (gm == null || gm.resourceManager == null) return;
                var r = new Report();
                Clean(gm, r);
                if (!r.Empty)
                    LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal: cleaned up before saving: {r}.");
            }
            catch (Exception ex)
            {
                LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep.SaveInternalPrefix: {ex.Message}");
            }
        }

        private static void SaveInternalPostfix()
        {
            if (Active && _namesSwapped > 0)
                LiveStockMarketMod.Log.Msg($"{Tag} Prepare for removal: {_namesSwapped} item record(s) still in transit were saved under their vanilla names.");
            _namesSwapped = 0;
        }

        /// <summary>Writes a mod item's record under its vanilla stand-in's name. Every
        /// item and stack record goes through Item.Save (ItemBundle.Save calls base).</summary>
        private static bool ItemSavePrefix(Item __instance, ES2Writer writer)
        {
            if (!Active || __instance == null) return true;
            var def = ModItems.Get(__instance.itemID);
            if (def == null) return true;
            writer.Write(def.TemplateName);
            writer.Write(__instance.needed);
            _namesSwapped++;
            return false;
        }

        // Village statistics keep a table per item name (VillageStats.Awake seeds one for
        // every registered item); a name with no item entry breaks the Reports window's
        // Items tab once the mod is gone. The entries come out for the write only.
        private static readonly List<KeyValuePair<IDictionary, KeyValuePair<object, object>>> _stashed =
            new List<KeyValuePair<IDictionary, KeyValuePair<object, object>>>();

        private static void VillageStatsSavePrefix(VillageStats __instance)
        {
            _stashed.Clear();
            if (!Active || __instance == null) return;
            try { StashModNames(__instance, depth: 1); }
            catch (Exception ex) { LiveStockMarketMod.Log.Warning($"{Tag} RemovalPrep.VillageStatsSave: {ex.Message}"); }
        }

        private static Exception VillageStatsSaveFinalizer(Exception __exception)
        {
            foreach (var e in _stashed)
            {
                try { e.Key[e.Value.Key] = e.Value.Value; } catch { }
            }
            _stashed.Clear();
            return __exception;
        }

        private static void StashModNames(object owner, int depth)
        {
            foreach (var field in owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object value;
                try { value = field.GetValue(owner); } catch { continue; }
                if (value is IDictionary table)
                {
                    foreach (var def in ModItems.All)
                    {
                        if (!table.Contains(def.Name)) continue;
                        _stashed.Add(new KeyValuePair<IDictionary, KeyValuePair<object, object>>(table, new KeyValuePair<object, object>(def.Name, table[def.Name])));
                        table.Remove(def.Name);
                    }
                }
                else if (depth > 0 && value != null && !(value is UnityEngine.Object) && !(value is string)
                         && field.FieldType.IsClass && field.FieldType.Assembly == typeof(VillageStats).Assembly)
                {
                    StashModNames(value, depth - 1);   // the per-year stat sets
                }
            }
        }
    }
}
