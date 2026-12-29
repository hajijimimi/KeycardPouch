using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace KeycardPouch
{
    /// <summary>
    /// Right-clicking the Keycard Pouch itself adds an "Auto-Fill Keys" entry, like StashAutoFill.
    /// It moves one copy of each loose/nested stash key into that key's map page, never a
    /// template the pouch already owns.
    /// </summary>
    public class PouchAutoFillMenuPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(ItemUiContext), nameof(ItemUiContext.GetItemContextInteractions));

        [PatchPostfix]
        public static void Postfix(ItemContext itemContext, ItemUiContext __instance, object __result)
        {
            try
            {
                if (__result is not ContextInteractions<EItemInfoButton> interactions)
                    return;

                var item = itemContext?.Item;
                if (item == null || item.StringTemplateId != Plugin.PouchTemplateId)
                    return;

                interactions.AddDynamicInteraction(
                    "KeycardPouch.AutoFillKeys",
                    PouchLocalization.T("一键填入钥匙", "Auto-Fill Keys"),
                    (Action)(() => PouchAutoFill.Start(__instance)),
                    null);
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("KeycardPouch: failed to add the Auto-Fill Keys menu item: " + exception);
            }
        }
    }

    /// <summary>
    /// Client-side inventory movement, same approach as StashAutoFill: let the game validate
    /// each simulated ItemManipulator.Move and send it through TryRunNetworkTransaction.
    /// </summary>
    internal static class PouchAutoFill
    {
        private static bool _running;

        internal sealed class Summary
        {
            public int Moved;
            public int AlreadyOwned;
            public int NoMatchingMap;
            public int NoRoom;
            public int Failed;
        }

        internal static async void Start(ItemUiContext ui)
        {
            if (_running)
            {
                Notify(PouchLocalization.T("钥匙自动填入正在进行，请稍候。", "Key auto-fill is already running. Please wait."), true);
                return;
            }

            InventoryController controller = ui != null ? ui._inventoryController : null;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (controller == null && world != null && world.MainPlayer != null)
                controller = world.MainPlayer.InventoryController;

            var inventory = controller != null ? controller.Inventory : null;
            var equipment = inventory != null ? inventory.Equipment : null;
            if (controller == null || equipment == null)
            {
                Notify(PouchLocalization.T("钥匙自动填入失败：当前物品栏不可用。", "Key auto-fill failed: inventory is not available."), true);
                return;
            }

            // The stash is only reachable in the hideout/menu. In a raid the one-click
            // button must scan carried equipment only, never the inaccessible stash.
            Stash stash = null;
            if (world == null || world is HideoutGameWorld)
                stash = inventory.Stash;

            CompoundItem pouch = null;
            foreach (var candidate in equipment.GetAllItems())
            {
                if (candidate is CompoundItem compound
                    && string.Equals(compound.StringTemplateId, Plugin.PouchTemplateId, StringComparison.OrdinalIgnoreCase))
                {
                    pouch = compound;
                    break;
                }
            }

            if (pouch == null || pouch.Grids == null || pouch.Grids.Length == 0)
            {
                Notify(PouchLocalization.T("钥匙自动填入失败：找不到钥匙卡包。", "Key auto-fill failed: key pouch not found."), true);
                return;
            }

            _running = true;
            try
            {
                var summary = await FillAsync(controller, stash, equipment, pouch);
                if (summary.Moved > 0)
                {
                    Plugin.Log.LogInfo("KeycardPouch auto-fill: moved=" + summary.Moved
                        + ", alreadyOwned=" + summary.AlreadyOwned
                        + ", noMatchingMap=" + summary.NoMatchingMap
                        + ", noRoom=" + summary.NoRoom
                        + ", failed=" + summary.Failed);
                    var message = PouchLocalization.T("钥匙自动填入完成：放入 ", "Key auto-fill complete: added ") + summary.Moved + PouchLocalization.T(" 把。", " key(s).");
                    if (summary.NoRoom > 0)
                        message += PouchLocalization.T(" 对应地图栏位已满 ", " ") + summary.NoRoom + PouchLocalization.T(" 把。", " key(s) skipped because their map page is full.");
                    Notify(message, false);
                }
                else
                {
                    Plugin.Log.LogInfo("KeycardPouch auto-fill: nothing moved; alreadyOwned=" + summary.AlreadyOwned
                        + ", noMatchingMap=" + summary.NoMatchingMap
                        + ", noRoom=" + summary.NoRoom
                        + ", failed=" + summary.Failed);
                    Notify(PouchLocalization.T("没有可自动填入的钥匙：仓库里的钥匙可能已拥有，或对应地图栏位已满。", "No keys to auto-fill: they may already be in the pouch, or their map pages are full."), true);
                }
            }
            catch (Exception exception)
            {
                Plugin.Log.LogError("Key auto-fill error: " + exception);
                Notify(PouchLocalization.T("钥匙自动填入出错，已停止。详情请看 BepInEx 日志。", "Key auto-fill failed and stopped. See the BepInEx log for details."), true);
            }
            finally
            {
                _running = false;
            }
        }

        private static async Task<Summary> FillAsync(InventoryController controller, ContainerCollection stash, ContainerCollection equipment, CompoundItem pouch)
        {
            var summary = new Summary();

            // Map pages come first in MapTitles (and in pouch.Grids): Factory...Ground Zero, Labyrinth, Terminal, Icebreaker,
            // then Other and Other 2-Other 5. Only the specific map pages are auto-fill targets.
            var mapPages = PouchMapsUi.SpecificMapCount;
            var grids = pouch.Grids;
            if (mapPages > grids.Length)
                mapPages = grids.Length;

            var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ownedItem in pouch.GetAllItemsFromCollection())
            {
                if (ownedItem != null && !string.IsNullOrEmpty(ownedItem.StringTemplateId))
                    owned.Add(ownedItem.StringTemplateId);
            }

            var candidates = new List<Item>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stashScanned = 0;
            var equipmentScanned = 0;

            void CollectCandidates(ContainerCollection source, ref int scanned)
            {
                if (source == null)
                    return;
                foreach (var item in source.GetAllItemsFromCollection())
                {
                    scanned++;
                    if (item == null || string.IsNullOrEmpty(item.StringTemplateId) || item == pouch)
                        continue;
                    if (string.Equals(item.StringTemplateId, Plugin.PouchTemplateId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (owned.Contains(item.StringTemplateId))
                        continue;
                    if (seen.Add(item.Id))
                        candidates.Add(item);
                }
            }

            // GetAllItems() only visits the top level. GetAllItemsFromCollection() walks
            // nested containers too (key tools/cases in the stash, backpacks, pockets,
            // secure containers and other equipped gear on the character).
            CollectCandidates(stash, ref stashScanned);
            CollectCandidates(equipment, ref equipmentScanned);

            Plugin.Log.LogInfo("KeycardPouch auto-fill: scanned stash=" + stashScanned
                + ", equipment=" + equipmentScanned + ", candidates=" + candidates.Count);

            foreach (var item in candidates)
            {
                // A previous copy of this template may have just been moved successfully.
                if (owned.Contains(item.StringTemplateId))
                {
                    summary.AlreadyOwned++;
                    continue;
                }

                Grid targetGrid = null;
                var targetIndex = -1;
                for (var p = 0; p < mapPages; p++)
                {
                    var grid = grids[p];
                    if (grid != null && Accepts(grid, item.StringTemplateId))
                    {
                        targetGrid = grid;
                        targetIndex = p;
                        break;
                    }
                }

                if (targetGrid == null)
                {
                    summary.NoMatchingMap++;
                    continue;
                }

                GridItemAddress address;
                try
                {
                    address = targetGrid.FindLocationForItem(item);
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogWarning("KeycardPouch auto-fill: failed to find a slot for " + item.StringTemplateId + ": " + exception.Message);
                    summary.Failed++;
                    continue;
                }

                if (address == null)
                {
                    summary.NoRoom++;
                    continue;
                }

                OperationResult<MoveResult> simulation;
                try
                {
                    simulation = ItemManipulator.Move(item, address, controller, simulate: true);
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogWarning("KeycardPouch auto-fill: simulated move failed for " + item.StringTemplateId + ": " + exception.Message);
                    summary.Failed++;
                    continue;
                }

                if (simulation.Failed)
                {
                    summary.Failed++;
                    continue;
                }

                if (simulation.Value.ItemsDestroyRequired || simulation.Value.DestroysMainItem)
                {
                    summary.NoRoom++;
                    continue;
                }

                bool succeeded;
                try
                {
                    var networkResult = await controller.TryRunNetworkTransaction(simulation);
                    succeeded = networkResult != null && networkResult.Succeed;
                    if (!succeeded)
                    {
                        Plugin.Log.LogWarning("KeycardPouch auto-fill: server rejected " + item.StringTemplateId + ": " +
                            (networkResult != null ? networkResult.Error : "no response"));
                    }
                }
                catch (Exception exception)
                {
                    Plugin.Log.LogWarning("KeycardPouch auto-fill: failed to submit move for " + item.StringTemplateId + ": " + exception.Message);
                    succeeded = false;
                }

                if (!succeeded)
                {
                    summary.Failed++;
                    continue;
                }

                owned.Add(item.StringTemplateId);
                summary.Moved++;
                Plugin.Log.LogInfo("KeycardPouch auto-fill: " + item.StringTemplateId + " -> " + PouchMapsUi.MapTitles[targetIndex]);
                PouchRaidJournal.Observe(pouch, true);
            }

            return summary;
        }

        internal static CompoundItem FindPouch(ContainerCollection equipment)
        {
            if (equipment == null)
                return null;

            foreach (var candidate in equipment.GetAllItemsFromCollection())
            {
                if (candidate is CompoundItem compound
                    && string.Equals(compound.StringTemplateId, Plugin.PouchTemplateId, StringComparison.OrdinalIgnoreCase))
                {
                    return compound;
                }
            }

            return null;
        }

        internal static bool Accepts(Grid grid, string templateId)
        {
            var filters = grid.Filters;
            if (filters == null)
                return false;

            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                var ids = filter != null ? filter.Filter : null;
                if (ids == null)
                    continue;

                for (var j = 0; j < ids.Length; j++)
                {
                    if (string.Equals(ids[j].ToString(), templateId, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }

        private static void Notify(string message, bool warning)
        {
            try
            {
                if (warning)
                    NotificationManager.DisplayWarningNotification(message, ENotificationDurationType.Long);
                else
                    NotificationManager.DisplayMessageNotification(
                        message,
                        ENotificationDurationType.Long,
                        ENotificationIconType.Default,
                        null);
            }
            catch (Exception exception)
            {
                Plugin.Log.LogWarning("KeycardPouch: notification failed: " + exception.Message);
            }
        }
    }
}
