#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace KeycardPouch;

internal sealed record PouchMergeOutcome(
    bool HadDuplicates,
    bool Success,
    string? CanonicalPouchId,
    int RemovedPouches,
    int AdoptedTopLevelItems,
    string Detail);

/// <summary>
/// Reconciles duplicate Keycard Pouches without discarding their contents. A losing
/// pouch is removed only after every direct child has a valid free cell in the winner.
/// </summary>
internal static class PouchReconciliation
{
    internal const string PouchTemplateId = "6a1f0c0e0a11a00000000001";
    internal const string SlotId = "keycardpouch";
    private const int GridWidth = 5;
    private const int GridHeight = 6;

    internal static PouchMergeOutcome Reconcile(BotBaseInventory? inventory)
    {
        var items = inventory?.Items;
        if (items is null)
        {
            return new(false, false, null, 0, 0, "inventory or item list is null");
        }

        var pouches = items
            .Select((item, index) => (item, index))
            .Where(entry => IsPouch(entry.item))
            .ToList();

        if (pouches.Count <= 1)
        {
            return new(false, true, pouches.FirstOrDefault().item?.Id.ToString(), 0, 0, "no duplicate pouches");
        }

        var equipmentId = inventory!.Equipment?.ToString();
        if (string.IsNullOrWhiteSpace(equipmentId))
        {
            return new(true, false, null, 0, 0, "equipment root id is missing");
        }

        var pouchIds = pouches.Select(entry => entry.item.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (pouchIds.Count != pouches.Count)
        {
            return new(true, false, null, 0, 0, "duplicate pouch ids make the inventory tree ambiguous");
        }

        var itemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item is null || !itemIds.Add(item.Id.ToString()))
            {
                return new(true, false, null, 0, 0, "the inventory contains an item with a duplicate or empty id");
            }
        }

        var children = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (string.IsNullOrEmpty(item.ParentId))
            {
                continue;
            }

            if (!children.TryGetValue(item.ParentId, out var list))
            {
                list = new List<Item>();
                children[item.ParentId] = list;
            }

            list.Add(item);
        }

        var trees = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (pouch, _) in pouches)
        {
            var id = pouch.Id.ToString();
            var tree = new List<Item>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<Item>();
            pending.Push(pouch);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (!seen.Add(current.Id.ToString()))
                {
                    return new(true, false, null, 0, 0, $"cycle detected below pouch {id}");
                }

                tree.Add(current);
                if (children.TryGetValue(current.Id.ToString(), out var descendants))
                {
                    foreach (var descendant in descendants)
                    {
                        pending.Push(descendant);
                    }
                }
            }

            trees[id] = tree;
        }

        // A pouch nested in another pouch would belong to two trees. Refuse to guess rather than delete it.
        var pouchOwners = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in trees)
        {
            foreach (var item in entry.Value.Where(IsPouch))
            {
                var id = item.Id.ToString();
                pouchOwners[id] = pouchOwners.GetValueOrDefault(id) + 1;
                if (pouchOwners[id] > 1)
                {
                    return new(true, false, null, 0, 0, $"pouch {id} is nested inside another pouch");
                }
            }
        }

        // Keep the pouch that already owns the most items. Seating and original list order break ties.
        var canonicalEntry = pouches
            .OrderByDescending(entry => trees[entry.item.Id.ToString()].Count)
            .ThenByDescending(entry => IsSeated(entry.item, equipmentId))
            .ThenBy(entry => entry.index)
            .First();
        var canonical = canonicalEntry.item;
        var canonicalId = canonical.Id.ToString();
        var losers = pouches.Where(entry => !ReferenceEquals(entry.item, canonical)).ToList();

        // Plan every adoption first. No item is re-parented or removed unless the complete merge fits.
        var occupied = new Dictionary<string, HashSet<(int X, int Y)>>(StringComparer.Ordinal);
        if (children.TryGetValue(canonicalId, out var canonicalChildren))
        {
            foreach (var child in canonicalChildren)
            {
                if (TryGridPosition(child, out var slot, out var x, out var y) && IsInsideGrid(x, y))
                {
                    Occupancy(occupied, slot).Add((x, y));
                }
            }
        }

        var plans = new List<(Item Item, string Slot, int X, int Y, ItemRotation Rotation)>();
        foreach (var loserEntry in losers)
        {
            var loserId = loserEntry.item.Id.ToString();
            if (!children.TryGetValue(loserId, out var directChildren) || directChildren.Count == 0)
            {
                continue;
            }

            foreach (var child in directChildren)
            {
                if (string.IsNullOrWhiteSpace(child.SlotId))
                {
                    return new(true, false, null, 0, 0, $"item {child.Id} in pouch {loserId} has no slot id");
                }

                var slot = child.SlotId;
                var cells = Occupancy(occupied, slot);
                var rotation = TryGetLocation(child, out var source) ? source.R : default;
                var x = -1;
                var y = -1;

                if (TryGridPosition(child, out _, out var sourceX, out var sourceY) &&
                    IsInsideGrid(sourceX, sourceY) && cells.Add((sourceX, sourceY)))
                {
                    x = sourceX;
                    y = sourceY;
                }
                else
                {
                    for (var candidateY = 0; candidateY < GridHeight && x < 0; candidateY++)
                    {
                        for (var candidateX = 0; candidateX < GridWidth; candidateX++)
                        {
                            if (cells.Add((candidateX, candidateY)))
                            {
                                x = candidateX;
                                y = candidateY;
                                break;
                            }
                        }
                    }
                }

                if (x < 0)
                {
                    return new(true, false, null, 0, 0,
                        $"pouch {loserId} cannot be merged: page '{slot}' has no free cell for item {child.Id}");
                }

                plans.Add((child, slot, x, y, rotation));
            }
        }

        // The plan is known to fit. Put the winner into the one real equipment slot, then adopt contents.
        canonical.ParentId = equipmentId;
        canonical.SlotId = SlotId;
        canonical.Location = GridLocation(0, 0, default);
        foreach (var plan in plans)
        {
            plan.Item.ParentId = canonicalId;
            plan.Item.Location = GridLocation(plan.X, plan.Y, plan.Rotation);
        }

        var removedIds = losers.Select(entry => entry.item.Id.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = items.RemoveAll(item => item is not null && removedIds.Contains(item.Id.ToString()));
        var detail =
            $"kept {canonicalId} ({trees[canonicalId].Count - 1} existing item(s)); " +
            $"adopted {plans.Count} top-level item(s) from {removed} duplicate shell(s); no contained item was removed";
        return new(true, true, canonicalId, removed, plans.Count, detail);
    }

    private static bool IsPouch(Item? item) => item is not null && item.Template.ToString() == PouchTemplateId;

    private static bool IsSeated(Item pouch, string equipmentId) =>
        string.Equals(pouch.ParentId, equipmentId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(pouch.SlotId, SlotId, StringComparison.Ordinal);

    private static bool TryGetLocation(Item item, out ItemLocation location)
    {
        if (item.Location?.Value is ItemLocation value)
        {
            location = value;
            return true;
        }

        location = null!;
        return false;
    }

    private static bool TryGridPosition(Item item, out string slot, out int x, out int y)
    {
        slot = item.SlotId ?? string.Empty;
        x = -1;
        y = -1;
        if (slot.Length == 0 || !TryGetLocation(item, out var location) || !location.X.HasValue || !location.Y.HasValue)
        {
            return false;
        }

        x = location.X.Value;
        y = location.Y.Value;
        return true;
    }

    private static bool IsInsideGrid(int x, int y) => x >= 0 && x < GridWidth && y >= 0 && y < GridHeight;

    private static HashSet<(int X, int Y)> Occupancy(
        Dictionary<string, HashSet<(int X, int Y)>> all, string slot)
    {
        if (!all.TryGetValue(slot, out var cells))
        {
            cells = new HashSet<(int X, int Y)>();
            all[slot] = cells;
        }

        return cells;
    }

    private static ItemLocationOrIndex GridLocation(int x, int y, ItemRotation rotation) =>
        new(new ItemLocation { X = x, Y = y, R = rotation });
}
