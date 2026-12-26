using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Reflection.Patching;
using Diz.LanguageExtensions;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Insurance;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KeycardPouch
{
    [BepInPlugin("local.spt.keycardpouch", "Keycard Pouch", "1.4.1")]
    [BepInDependency("com.sptushonka.core")]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class Plugin : BasePlugin
    {
        public const string PouchTemplateId = "6a1f0c0e0a11a00000000001";

        internal static new ManualLogSource Log;

        public override void Load()
        {
            Log = base.Log;
            // UI Fixes compatibility is intentionally disabled for this 5.0 port.
            new PatchManager(this, true).EnablePatches();
            Log.LogInfo("Loaded (SPT 5.0, UI Fixes dependency removed). The key pouch appears as a real slot between the backpack and secure container.");
        }

        // GridWindow and the inline container preview both build through ContainedGridsView.Show.
        public class ContainedGridsShowPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(ContainedGridsView), "Show", new[]
                {
                    typeof(CompoundItem), typeof(ItemContext), typeof(Il2CppReferenceArray<GridView>), typeof(Il2CppReferenceArray<SlotView>),
                    typeof(ItemController), typeof(FilterPanel), typeof(ItemUiContext), typeof(bool),
                });

            [PatchPostfix]
            public static void Postfix(ContainedGridsView __instance, CompoundItem compoundItem)
            {
                PouchMapsUi.Apply(__instance, compoundItem, __instance.GridViews);
            }
        }

        // Same moment PackNStrap uses: ContainersPanel has just built the backpack and secure-container rows.
        public class ContainersPanelPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ContainersPanel), nameof(ContainersPanel.Show));

            [PatchPostfix]
            public static void Postfix(ContainersPanel __instance)
            {
                try
                {
                    PouchSlot.Place(__instance, __instance._slotViewsContainer, __instance._slotViews);
                }
                catch (Exception exception)
                {
                    Log.LogError("Failed to create key pouch slot: " + exception);
                }
            }
        }

        // The game destroys its own slot views on close; remove the inserted slot with them.
        public class ContainersPanelClosePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ContainersPanel), nameof(ContainersPanel.Close));

            [PatchPostfix]
            public static void Postfix(ContainersPanel __instance)
            {
                try
                {
                    PouchSlot.RemoveExisting(__instance._slotViewsContainer);
                }
                catch (Exception exception)
                {
                    Log.LogError("Failed to clean up key pouch slot: " + exception);
                }
            }
        }

        // The pouch slot is not part of the real inventory, so a drag would move the item behind
        // the game's back and the server copy would come back. Block dragging it anywhere.
        public class ItemViewCanDragPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.CanDrag), new[] { typeof(PointerEventData) });

            [PatchPostfix]
            public static void Postfix(ItemView __instance, ref bool __result)
            {
                if (__result && IsPouch(__instance))
                {
                    __result = false;
                }
            }
        }

        // Click paths bypass the drag check: ctrl+click quick move, double-click open, context menu.
        public class ItemViewOnClickPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.OnClick));

            [PatchPrefix]
            public static bool Prefix(ItemView __instance)
            {
                return !IsPouch(__instance);
            }
        }

        private static bool IsPouch(ItemView view)
        {
            return view != null && view.Item != null && view.Item.StringTemplateId == PouchTemplateId;
        }

        // Nothing may be dropped onto the synthetic slot; only its grids accept items.
        public class SlotViewCanAcceptPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SlotView), nameof(SlotView.CanAccept));

            [PatchPrefix]
            public static bool Prefix(SlotView __instance, ref bool __result, out OperationResult operation)
            {
                operation = default;
                if (__instance.Slot == null || __instance.Slot.ID != PouchSlot.SlotId)
                {
                    return true;
                }

                __result = false;
                return false;
            }
        }
    }

    internal sealed class PouchSlotMarker : MonoBehaviour
    {
        public PouchSlotMarker(IntPtr pointer) : base(pointer)
        {
        }
    }

    // Keeps the locked pouch card from showing the item name line. The icon view comes from a
    // shared pool, so the guard sits on the slot view and stops once that view is reused.
    internal sealed class PouchItemViewGuard : MonoBehaviour
    {
        public PouchItemViewGuard(IntPtr pointer) : base(pointer)
        {
        }

        private GridItemView _itemView;

        public void Bind(GridItemView itemView)
        {
            _itemView = itemView;
            Apply();
        }

        private void LateUpdate()
        {
            Apply();
        }

        private void Apply()
        {
            var itemView = _itemView;
            if (itemView == null)
            {
                enabled = false;
                return;
            }

            if (itemView.Item == null || itemView.Item.StringTemplateId != Plugin.PouchTemplateId)
            {
                _itemView = null;
                enabled = false;
                return;
            }

            var caption = itemView.Caption;
            if (caption == null) return;
            if (caption.text.Length != 0) caption.text = string.Empty;
            if (caption.gameObject.activeSelf) caption.gameObject.SetActive(false);
        }
    }

    internal static class PouchSlot
    {
        public const string SlotId = "keycardpouch";

        private const string SlotObjectName = "KeycardPouchSlot";

        public static void Place(ContainersPanel panel, Transform parent, Il2CppSystem.Collections.Generic.Dictionary<EquipmentSlot, SlotView> slotViews)
        {
            Plugin.Log.LogInfo("Container panel opened; inserting key pouch slot.");
            if (panel == null || parent == null || slotViews == null
                || !slotViews.TryGetValue(EquipmentSlot.Backpack, out var backpack)
                || !slotViews.TryGetValue(EquipmentSlot.SecuredContainer, out var secure))
            {
                Plugin.Log.LogWarning("No backpack or secure container in the container panel.");
                return;
            }

            // SlotView.Show renames the object, so find previous inserts by marker and slot id too.
            RemoveExisting(parent);

            var floatingButton = parent.Find("KeycardPouchButton");
            if (floatingButton != null)
            {
                UnityEngine.Object.Destroy(floatingButton.gameObject);
            }

            if (backpack.Slot?.ParentItem is not InventoryEquipment equipment)
            {
                Plugin.Log.LogWarning("Character equipment not found.");
                return;
            }

            if (FindPouch(equipment) is not CompoundItem container)
            {
                Plugin.Log.LogWarning("No key pouch in the profile; cannot display its grid contents.");
                return;
            }

            var template = panel._defaultSlotTemplate;
            if (template == null)
            {
                Plugin.Log.LogWarning("Could not get the game equipment slot template.");
                return;
            }

            var slot = new Slot(SlotId, new ItemFilter[0], false, EParentMergeType.DontMerge);
            SetMember(slot, "ParentItem", equipment);
            SetMember(slot, "ContainedItem", container);
            if (slot.ParentItem == null || slot.ContainedItem == null)
            {
                Plugin.Log.LogWarning("Key pouch was not attached to the slot. ParentItem=" + (slot.ParentItem != null) + " ContainedItem=" + (slot.ContainedItem != null));
                return;
            }

            var view = UnityEngine.Object.Instantiate(template);
            view.name = SlotObjectName;
            view.gameObject.AddComponent<PouchSlotMarker>();
            view.gameObject.SetActive(true);
            view.transform.SetParent(parent, false);
            view.transform.SetSiblingIndex(Math.Min(backpack.transform.GetSiblingIndex(), secure.transform.GetSiblingIndex()) + 1);

            var skills = backpack.Skills;
            var insurance = backpack.InsuranceCompany;
            var controller = backpack.ItemController ?? equipment.Owner as ItemController;
            var uiContext = backpack.ItemUiContext ?? ItemUiContext.Instance;
            var context = backpack.ParentItemContext ?? new DefaultItemContext(equipment, EItemViewType.Inventory);
            if (controller == null)
            {
                Plugin.Log.LogWarning("Could not get the item controller for the backpack slot.");
                return;
            }

            view.Show(slot, context, controller, uiContext, skills, insurance, false);
            view.name = SlotObjectName;
            LockItemCard(view, container);
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)parent);
            Plugin.Log.LogInfo("Key pouch slot inserted between the backpack and secure container.");
        }

        private static void LockItemCard(SlotView view, Item pouch)
        {
            foreach (var itemView in view.GetComponentsInChildren<GridItemView>(true))
            {
                if (itemView == null || itemView.Item != pouch) continue;

                var guard = view.GetComponent<PouchItemViewGuard>();
                if (guard == null) guard = view.gameObject.AddComponent<PouchItemViewGuard>();
                guard.Bind(itemView);
                Plugin.Log.LogInfo("Key pouch locked; the pouch caption is hidden.");
                return;
            }

            Plugin.Log.LogWarning("Could not find the key pouch icon view; lock was not applied.");
        }

        public static void RemoveExisting(Transform parent)
        {
            if (parent == null) return;
            var stale = new List<GameObject>();
            foreach (var view in parent.GetComponentsInChildren<SlotView>(true))
            {
                if (view == null) continue;
                if (view.GetComponent<PouchSlotMarker>() == null
                    && view.name != SlotObjectName
                    && (view.Slot == null || view.Slot.ID != SlotId))
                {
                    continue;
                }

                stale.Add(view.gameObject);
            }

            foreach (var staleObject in stale)
            {
                if (staleObject == null) continue;
                var view = staleObject.GetComponent<SlotView>();
                if (view != null) view.Close();
                UnityEngine.Object.DestroyImmediate(staleObject);
            }
        }

        private static Item FindPouch(InventoryEquipment equipment)
        {
            foreach (var item in equipment.GetAllItems())
            {
                if (item != null && item.StringTemplateId == Plugin.PouchTemplateId)
                {
                    return item;
                }
            }

            return null;
        }

        private static void SetMember(object target, string name, object value)
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = target.GetType();
            var property = type.GetProperty(name, flags);
            if (property?.SetMethod != null)
            {
                property.SetValue(target, value);
                return;
            }

            // SPT 5.0 / IL2CPP: game fields are exposed as [FieldAccessor] properties
            // named `_<Field>_k__BackingField` instead of real FieldInfo fields.
            // Slot.ParentItem is get-only here, so write its generated backing property.
            var backing = type.GetProperty("_" + name + "_k__BackingField", flags);
            if (backing?.SetMethod != null)
            {
                backing.SetValue(target, value);
                return;
            }

            var field = type.GetField(name, flags) ?? type.GetField("<" + name + ">k__BackingField", flags);
            if (field == null)
            {
                throw new MissingFieldException(type.FullName, name);
            }

            field.SetValue(target, value);
        }

        private static T FindMember<T>(object target) where T : class
        {
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var field in target.GetType().GetFields(flags))
            {
                if (typeof(T).IsAssignableFrom(field.FieldType) && field.GetValue(target) is T value)
                {
                    return value;
                }
            }

            foreach (var property in target.GetType().GetProperties(flags))
            {
                if (property.GetMethod != null && typeof(T).IsAssignableFrom(property.PropertyType) && property.GetValue(target) is T value)
                {
                    return value;
                }
            }

            return null;
        }
    }
}
