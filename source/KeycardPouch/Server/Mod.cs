using System.Security.Cryptography;
using System.Text.Json;
using HarmonyLib;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Eft.Insurance;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace KeycardPouch;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "local.spt.keycardpouch";
    public string Name { get; init; } = "Keycard Pouch / 钥匙卡包";
    public string Author { get; init; } = "local";
    public List<string> Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.6.0", false);
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0", false);
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range> ModDependencies { get; init; }
    public string Url { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(InjectionType.Singleton, OnLoadOrder.Preload)]
public class PouchLoader(TemplateTable templates, LocaleTable locales, SaveServer saveServer, JsonUtil jsonUtil) : IOnLoad, IOnUpdate
{
    public const string PouchId = "6a1f0c0e0a11a00000000001";
    public const string HolderGridId = "6a1f0c0e0a11a00000000002";
    public const string HolderGridName = "keycardpouch";
    public const string InventoryId = "55d7217a4bdc2d86028b456d";
    public const string KeyRootId = "543be5e94bdc2df1348b4568";
    public const string ContainerParentId = "5795f317245977243854e041";
    public const string KeybarId = "59fafd4b86f7745ca07e1232";
    public const string GridPrototype = "55d329c24bdc2d892f8b4567";

    public static readonly (string Key, string Title)[] Maps =
    {
        ("factory", "Factory"),
        ("customs", "Customs"),
        ("woods", "Woods"),
        ("shoreline", "Shoreline"),
        ("interchange", "Interchange"),
        ("reserve", "Reserve"),
        ("lighthouse", "Lighthouse"),
        ("streets", "Streets"),
        ("laboratory", "The Lab"),
        ("groundzero", "Ground Zero"),
        ("labyrinth", "Labyrinth"),
        ("terminal", "Terminal"),
        ("icebreaker", "Icebreaker"),
        ("other", "Other"),
    };

    // Item.SlotId inside a grid is the grid's legacy Name. Existing saves (and the
    // Chinese edition) store these Chinese names, so keep them stable even in the
    // English edition; the client's selector renders the English MapTitles instead.
    private static readonly string[] LegacyGridTitles =
    {
        "工厂", "海关", "森林", "海岸线", "立交桥", "储备站", "灯塔",
        "街区", "实验室", "中心区", "迷宫", "航站", "破冰船", "其他",
    };

    // Extra pouch rows after the map list. They are not flea categories: every key still
    // belongs to exactly one map group, and these rows only add more room for any key.
    public static readonly string[] ExtraAnyKeyTitles = { "Other 2", "Other 3", "Other 4", "Other 5" };
    private static readonly string[] LegacyExtraAnyKeyTitles = { "其他2", "其他3", "其他4", "其他5" };

    // SPT 5.0 ships its own key classification in the handbook (Key -> Mechanical/Electronic -> map).
    // These are the leaf category ids of that tree, mapped to the pouch's page keys.
    private static readonly Dictionary<string, string> HandbookCategoryToMap = new()
    {
        // Mechanical keys
        ["6ae9afa6101e42b73806ad5b"] = "customs",
        ["6ae9b44437a968c81e0e635d"] = "factory",
        ["6ae9b4671134978c69036adb"] = "groundzero",
        ["6ae9b491259b7ca5e4036a1c"] = "interchange",
        ["6ae9b4b1101e42b73806ad5d"] = "laboratory",
        ["6ae9b4c9d900719ac4041af8"] = "lighthouse",
        ["6ae9b4d92d7d71f04b07a6ab"] = "reserve",
        ["6ae9b50dd6396f84c10e3079"] = "shoreline",
        ["6ae9b5262f308ddd540b639b"] = "streets",
        ["6ae9b55c1134978c69036add"] = "woods",
        ["6ae9bbca6f9a7149dd064359"] = "labyrinth",
        ["6ae9bc255376091df20b76dd"] = "terminal",
        // Electronic keys
        ["6ae9b5f7d6396f84c10e307c"] = "laboratory",
        ["6ae9b611d900719ac4041afb"] = "icebreaker",
        ["6ae9b6211134978c69036ae0"] = "interchange",
        ["6ae9b673e126fc598b0c1b34"] = "factory",
        ["6ae9be7a837d3acc0606a8f0"] = "terminal",
        ["6af2f0a6f55bc796530ab145"] = "labyrinth",
        ["6af2fa08236c1ed7840cedbe"] = "streets",
    };

    private static readonly object Gate = new();
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        RaidJournalStore.Json = jsonUtil;
        BuildTemplates();
        Console.WriteLine("[KeycardPouch] Version 1.6.0: lossless duplicate reconciliation enabled; periodic inventory Ensure disabled.");
        var harmony = new Harmony("local.spt.keycardpouch");
        harmony.Patch(
            AccessTools.Method(typeof(SaveServer), nameof(SaveServer.LoadProfileAsync)),
            postfix: new HarmonyMethod(typeof(ProfileLoadPatch), nameof(ProfileLoadPatch.Postfix)));
        // The pouch never leaves the player. Insurance still mails a second copy after death,
        // and that copy cannot be opened. Refuse new policies and drop it from the return queue.
        harmony.Patch(
            AccessTools.Method(typeof(InsuranceController), nameof(InsuranceController.Insure)),
            prefix: new HarmonyMethod(typeof(InsuranceGuard), nameof(InsuranceGuard.DropPouchFromRequest)));
        harmony.Patch(
            AccessTools.Method(typeof(InsuranceService), nameof(InsuranceService.AddInsuranceItemToArray)),
            prefix: new HarmonyMethod(typeof(InsuranceGuard), nameof(InsuranceGuard.SkipReturnedPouch)));
        // SPT 5.0: a custom equipment-grid slot (keycardpouch) is not one of the
        // built-in slots the client knows to keep on death. The client-side
        // post-raid profile may therefore arrive without the pouch or its keys.
        // Capture the server-side pouch before HandlePostRaidPmc runs, then put
        // back any missing pouch-tree items after the normal death processing.
        try
        {
            var lifecycleType = AccessTools.TypeByName("SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService");
            var handlePostRaid = lifecycleType != null ? AccessTools.Method(lifecycleType, "HandlePostRaidPmc") : null;
            if (handlePostRaid != null)
            {
                harmony.Patch(handlePostRaid,
                    prefix: new HarmonyMethod(typeof(DeathGuard), nameof(DeathGuard.Prefix)),
                    postfix: new HarmonyMethod(typeof(DeathGuard), nameof(DeathGuard.Postfix)));
                Console.WriteLine("[KeycardPouch] Death-retention patch mounted (HandlePostRaidPmc).");
            }
            else
            {
                Console.WriteLine("[KeycardPouch] HandlePostRaidPmc not found; death-retention patch was not mounted.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[KeycardPouch] Failed to mount the death-retention patch: " + ex);
        }
        try
        {
            var inRaidHelperType = AccessTools.TypeByName("SPTarkov.Server.Core.Helpers.InRaid.InRaidHelper");
            var isItemKept = inRaidHelperType != null ? AccessTools.Method(inRaidHelperType, "IsItemKeptAfterDeath") : null;
            if (isItemKept != null)
            {
                harmony.Patch(isItemKept, prefix: new HarmonyMethod(typeof(DeathGuard), nameof(DeathGuard.KeepPouchItems)));
                Console.WriteLine("[KeycardPouch] Death item-exemption patch mounted (IsItemKeptAfterDeath).");
            }
            else
            {
                Console.WriteLine("[KeycardPouch] IsItemKeptAfterDeath not found; death item-exemption patch was not mounted.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("[KeycardPouch] Failed to mount the death item-exemption patch: " + ex);
        }
        ProfileLoadPatch.Loader = this;
        EnsureAll();
        return Task.CompletedTask;
    }

    public Task<bool> OnUpdateAsync(long time, CancellationToken cancellationToken)
    {
        // Never mutate a live inventory on a periodic tick. Startup and profile loading still
        // call EnsureAll(), and death settlement is reconciled explicitly in DeathGuard.
        return Task.FromResult(true);
    }

    private void BuildTemplates()
    {
        var items = templates.Items;
        if (!items.TryGetValue(KeybarId, out var keybar) || keybar.Properties == null)
        {
            Console.WriteLine("[KeycardPouch] Key holder template not found; the pouch was not created.");
            return;
        }

        var handbookParents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var handbookItems = templates.Handbook?.Items;
        if (handbookItems != null)
        {
            foreach (var entry in handbookItems)
            {
                handbookParents[entry.Id.ToString()] = entry.ParentId.ToString() ?? string.Empty;
            }
        }

        var keysByMap = GroupKeys(items, handbookParents);
        var pouchGrids = new List<Grid>();
        for (var i = 0; i < Maps.Length; i++)
        {
            var (key, title) = Maps[i];
            var ids = keysByMap[key];
            // The Other grid takes every key. The filter matches the base Key type id, so all
            // key subclasses (mechanical keys, keycards) pass without listing each template.
            var acceptsAnyKey = key == "other";
            if (acceptsAnyKey)
            {
                ids.Add(KeyRootId);
            }
            else if (ids.Count == 0)
            {
                ids.Add("0000000000000000000000aa");
            }

            pouchGrids.Add(MakeGrid(GridId(i), LegacyGridTitles[i], PouchId, 5, 6, ids));
            Console.WriteLine(
                $"[KeycardPouch] {title}: {(acceptsAnyKey ? "any keys" : ids.Count + " keys")}, 30 cells.");
        }

        for (var i = 0; i < ExtraAnyKeyTitles.Length; i++)
        {
            var title = ExtraAnyKeyTitles[i];
            pouchGrids.Add(MakeGrid(GridId(Maps.Length + i), LegacyExtraAnyKeyTitles[i], PouchId, 5, 6, new List<string> { KeyRootId }));
            Console.WriteLine($"[KeycardPouch] {title}: any keys, 30 cells.");
        }

        var pouchProps = keybar.Properties with
        {
            Name = "Keycard Pouch",
            ShortName = "Keycard Pouch",
            Description = "Sits after the secure container. Each map page has 30 cells for keys from that map; Other and Other 2–5 accept any keys.",
            Width = 1,
            Height = 1,
            Weight = 0.1,
            Grids = pouchGrids,
            Slots = new List<Slot>(),
            ExaminedByDefault = true,
            CanSellOnRagfair = false,
            CanRequireOnRagfair = false,
            IsUnbuyable = true,
            IsUnsaleable = true,
            IsUndiscardable = true,
            IsUngivable = true,
            IsUnRemovable = true,
            InsuranceDisabled = true,
            IsAlwaysAvailableForInsurance = false,
            DiscardingBlock = true,
            QuestItem = false,
            ItemSound = "keys",
            BackgroundColor = "blue",
        };

        items[PouchId] = keybar with
        {
            Id = PouchId,
            Name = "keycard_pouch",
            Parent = ContainerParentId,
            Properties = pouchProps,
        };

        if (items.TryGetValue(InventoryId, out var inventory) && inventory.Properties != null)
        {
            var grids = inventory.Properties.Grids?.Where(grid => grid.Id != HolderGridId).ToList() ?? new List<Grid>();
            grids.Add(MakeGrid(HolderGridId, HolderGridName, InventoryId, 1, 1, new List<string> { PouchId }));
            inventory.Properties.Grids = grids;
        }

        AddLocales();
        Console.WriteLine("[KeycardPouch] Templates written. Restart the client; the key pouch will appear after the secure container.");
    }

    private static Dictionary<string, List<string>> GroupKeys(IReadOnlyDictionary<MongoId, TemplateItem> items, IReadOnlyDictionary<string, string> handbookParents)
    {
        var parents = items.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value.Parent.ToString());
        var grouped = Maps.ToDictionary(map => map.Key, _ => new List<string>());
        foreach (var pair in items)
        {
            var id = pair.Key.ToString();
            if (pair.Value.Type == "Node" || !IsKey(id, parents))
            {
                continue;
            }

            // Prefer SPT 5.0's own handbook classification; fall back to the name
            // heuristics below for deprecated / hand-added keys that have no handbook entry.
            string map = null;
            if (handbookParents != null && handbookParents.TryGetValue(id, out var category)
                && HandbookCategoryToMap.TryGetValue(category, out var byHandbook))
            {
                map = byHandbook;
            }

            map ??= Classify(pair.Value.Name ?? string.Empty, pair.Value.Properties?.Name, pair.Value.Properties?.Description);
            grouped.TryAdd(map, new List<string>());
            grouped[map].Add(id);
        }

        return grouped;
    }

    private static bool IsKey(string id, Dictionary<string, string> parents)
    {
        for (var i = 0; i < 12 && parents.TryGetValue(id, out var parent); i++)
        {
            if (parent == KeyRootId)
            {
                return true;
            }

            id = parent;
        }

        return false;
    }

    public static string Classify(string internalName, string displayName, string description)
    {
        var name = internalName.ToLowerInvariant();
        var text = $"{displayName} {description}".ToLowerInvariant();

        // SPT 5.0 renamed key templates to item_key_<map>_... / item_keycard_<map>_...
        // Check those prefixes before the old 4.1.7-style heuristics below.
        if (name.StartsWith("item_key_reserve_")) return "reserve";
        if (name.StartsWith("item_key_streets_") || name.StartsWith("item_keycard_streets_")) return "streets";
        if (name.StartsWith("item_key_groundzero_") || name.StartsWith("item_keycard_groundzero_")) return "groundzero";
        if (name.StartsWith("item_key_lighthouse_")) return "lighthouse";
        if (name.StartsWith("item_key_interchange_") || name.StartsWith("item_keycard_interchange_")) return "interchange";
        if (name.StartsWith("item_key_labs_") || name.StartsWith("item_keycard_labs_")) return "laboratory";
        if (name.StartsWith("item_key_labyrinth_") || name.StartsWith("item_keycard_labyrinth_")) return "labyrinth";
        if (name.StartsWith("item_key_shoreline_")) return "shoreline";
        if (name.StartsWith("item_key_woods_")) return "woods";
        if (name.StartsWith("item_key_factory_") || name.StartsWith("item_keycard_factory_")) return "factory";
        if (name.StartsWith("item_key_customs_")) return "customs";

        if (name.Contains("labyrinth") || text.Contains("labyrinth") || text.Contains("knossos") || text.Contains("labrys") || text.Contains("ariadne"))
        {
            return "labyrinth";
        }

        if (name.Contains("keycard_lab") || name.Contains("item_lab_") || name == "keycard_black" || name.Contains("opara") || text.Contains("terragroup labs"))
        {
            return "laboratory";
        }

        if (name.Contains("rezbase") || text.Contains("rb-"))
        {
            return "reserve";
        }

        if (name.Contains("lighthouse") || name == "key_arss")
        {
            return "lighthouse";
        }

        if (name.Contains("shopping_mall") || name.Contains("cash_machine") || name.Contains("key_inter") || name.Contains("keycard_inter") || name.Contains("arena_interchange"))
        {
            return "interchange";
        }

        if (name.Contains("sanatorium") || name.Contains("shoreline") || name.Contains("coast") || text.Contains("health resort"))
        {
            return "shoreline";
        }

        if (name.StartsWith("city") || name.Contains("fromcity") || name.Contains("danexert"))
        {
            return "streets";
        }

        if (name.StartsWith("sand_"))
        {
            return "groundzero";
        }

        if (name.Contains("bunker2"))
        {
            return "customs";
        }

        if (name.Contains("wood") || name.Contains("shturman") || name.Contains("koj"))
        {
            return "woods";
        }

        if (name.Contains("factory") || name.Contains("exitkey") || name.Contains("pump"))
        {
            return "factory";
        }

        if (name.Contains("dorm") || name.Contains("bigmap") || name.Contains("custom") || name.Contains("dirik") || name.Contains("budka")
            || name.Contains("zapr") || name.Contains("milbase") || name.Contains("prokhod") || name.Contains("shokha")
            || name.StartsWith("mo ") || name.Contains("arena_champ"))
        {
            return "customs";
        }

        if (text.Contains("dorm"))
        {
            return "customs";
        }

        return "other";
    }

    private static Grid MakeGrid(string id, string name, string parent, int width, int height, List<string> filter)
    {
        return new Grid
        {
            Id = id,
            Name = name,
            Parent = parent,
            Prototype = GridPrototype,
            Properties = new GridProperties
            {
                CellsH = width,
                CellsV = height,
                MinCount = 0,
                MaxCount = 0,
                MaxWeight = 0,
                IsSortingTable = false,
                Filters = new List<GridFilter>
                {
                    new()
                    {
                        Filter = filter.Select(value => (MongoId)value).ToHashSet(),
                        ExcludedFilter = new HashSet<MongoId>(),
                        Locked = false,
                    },
                },
            },
        };
    }

    private static string GridId(int index)
    {
        return $"6a1f0c0e0a11a000000000{index + 16:x2}";
    }

    private void AddLocales()
    {
        if (locales.Global == null)
        {
            return;
        }

        foreach (var localization in locales.Global)
        {
            // Each language table is rebuilt when read, so direct edits are thrown away.
            // A transformer runs on every rebuild and survives. SPT's Simplified Chinese
            // locale file is "ch"; all other locales receive the English display strings.
            var normalized = (localization.Key ?? string.Empty).Trim().ToLowerInvariant();
            var chinese = normalized == "ch" || normalized == "cn" || normalized == "chs"
                || normalized.StartsWith("zh", StringComparison.Ordinal)
                || normalized.Contains("chinese");
            var lazy = localization.Value;
            lazy.AddTransformer(locale =>
            {
                if (locale == null)
                {
                    return locale;
                }

                locale[PouchId + " Name"] = chinese ? "钥匙卡包" : "Keycard Pouch";
                locale[PouchId + " ShortName"] = chinese ? "钥匙卡包" : "Keycard Pouch";
                locale[PouchId + " Description"] = chinese
                    ? "锁在安全箱后面。每个地图 30 个格子，钥匙只能放进自己地图的格子；其他、其他2 到其他5 可以放任意钥匙。"
                    : "Locked after your secure container. Each map page has 30 cells, and a key can only go into its own map's page; Other and Other 2–5 accept any key.";

                return locale;
            });
        }
    }

    public void EnsureAll()
    {
        foreach (var profile in saveServer.GetProfiles().Values)
        {
            Ensure(profile.CharacterData?.PmcData);
            Ensure(profile.CharacterData?.ScavData);
            StripPouchInsurance(profile);
        }
    }

    // Policies bought before the pouch was locked out of insurance are still on the profile.
    // Drop those, plus any return package or trader mail that already contains a pouch.
    private static void StripPouchInsurance(SptProfile profile)
    {
        var removed = 0;
        var pmc = profile.CharacterData?.PmcData;
        if (pmc?.InsuredItems != null && pmc.Inventory?.Items != null)
        {
            var pouchIds = new HashSet<string>();
            foreach (var item in pmc.Inventory.Items)
            {
                if (item.Template == PouchId)
                {
                    pouchIds.Add(item.Id.ToString());
                }
            }

            if (pouchIds.Count > 0)
            {
                removed += pmc.InsuredItems.RemoveAll(entry =>
                    entry.ItemId != null && pouchIds.Contains(entry.ItemId.Value.ToString()));
            }
        }

        if (profile.InsuranceList != null)
        {
            foreach (var package in profile.InsuranceList)
            {
                if (package.Items == null)
                {
                    continue;
                }

                removed += RemovePouchTree(package.Items);
            }

            removed += profile.InsuranceList.RemoveAll(package => package.Items == null || package.Items.Count == 0);
        }

        if (profile.DialogueRecords != null)
        {
            foreach (var dialogue in profile.DialogueRecords.Values)
            {
                if (dialogue?.Messages == null)
                {
                    continue;
                }

                foreach (var message in dialogue.Messages)
                {
                    var data = message?.Items?.Data;
                    if (data == null)
                    {
                        continue;
                    }

                    var dropped = RemovePouchTree(data);
                    if (dropped == 0)
                    {
                        continue;
                    }

                    removed += dropped;
                    if (data.Count == 0)
                    {
                        message.HasRewards = false;
                        message.RewardCollected = true;
                    }
                }
            }
        }

        if (removed > 0)
        {
            Console.WriteLine($"[KeycardPouch] Removed {removed} pouch record(s) from insurance and mail; they will no longer be returned after death.");
        }
    }

    private static int RemovePouchTree(List<Item> items)
    {
        var drop = new HashSet<string>();
        foreach (var item in items)
        {
            if (item.Template == PouchId)
            {
                drop.Add(item.Id.ToString());
            }
        }

        if (drop.Count == 0)
        {
            return 0;
        }

        bool grew;
        do
        {
            grew = false;
            foreach (var item in items)
            {
                var parent = item.ParentId?.ToString();
                if (parent != null && drop.Contains(parent) && drop.Add(item.Id.ToString()))
                {
                    grew = true;
                }
            }
        }
        while (grew);

        return items.RemoveAll(item => drop.Contains(item.Id.ToString()));
    }

    private static void Ensure(PmcData pmc)
    {
        var inventory = pmc?.Inventory;
        if (inventory?.Items == null || inventory.Equipment == null || inventory.Equipment.Value.IsEmpty)
        {
            return;
        }

        var equipmentId = inventory.Equipment.Value.ToString();

        lock (Gate)
        {
            var pouches = inventory.Items.Where(item => item.Template == PouchId).ToList();
            if (pouches.Count == 0)
            {
                inventory.Items.Add(NewPouch(equipmentId));
                return;
            }

            if (pouches.Count > 1)
            {
                // 1.5.2 kept the first seated pouch and deleted every other subtree. During death
                // settlement the first one can be a freshly generated empty replacement. Merge all
                // contents into the richest pouch and never delete until every child has a new home.
                var outcome = PouchReconciliation.Reconcile(inventory);
                if (outcome.Success)
                {
                    Console.WriteLine($"[KeycardPouch] Merged duplicate pouches safely: {outcome.Detail}.");
                }
                else
                {
                    Console.WriteLine($"[KeycardPouch] Duplicate pouches left untouched to prevent item loss: {outcome.Detail}.");
                }

                return;
            }

            // The pouch is locked to the equipment grid. If something moved it out, put it back.
            var seated = pouches.FirstOrDefault(item => item.ParentId == equipmentId && item.SlotId == HolderGridName);
            if (seated == null)
            {
                seated = pouches[0];
                seated.ParentId = equipmentId;
                seated.SlotId = HolderGridName;
                seated.Location = new ItemLocation
                {
                    X = 0,
                    Y = 0,
                    R = ItemRotation.Horizontal,
                };
                Console.WriteLine("[KeycardPouch] The pouch was moved out of its fixed slot; restored it.");
            }

        }
    }

    private static Item NewPouch(string equipmentId)
    {
        return new Item
        {
            Id = NewMongoId(),
            Template = PouchId,
            ParentId = equipmentId,
            SlotId = HolderGridName,
            Location = new ItemLocation
            {
                X = 0,
                Y = 0,
                R = ItemRotation.Horizontal,
            },
        };
    }

    private static MongoId NewMongoId()
    {
        var bytes = new byte[12];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static class InsuranceGuard
    {
        public static void DropPouchFromRequest(PmcData pmcData, InsureRequestData request)
        {
            var requested = request?.Items;
            var inventory = pmcData?.Inventory?.Items;
            if (requested == null || inventory == null || requested.Count == 0)
            {
                return;
            }

            var pouchIds = new HashSet<string>();
            foreach (var item in inventory)
            {
                if (item.Template == PouchId)
                {
                    pouchIds.Add(item.Id.ToString());
                }
            }

            if (pouchIds.Count == 0)
            {
                return;
            }

            var removed = requested.RemoveAll(id => pouchIds.Contains(id.ToString()));
            if (removed > 0)
            {
                Console.WriteLine("[KeycardPouch] The pouch cannot be insured; removed it from the insurance request.");
            }
        }

        // Lost-item mail is built from this list. Skipping the pouch keeps the return package empty of it.
        public static bool SkipReturnedPouch(Item itemToAdd)
        {
            if (itemToAdd != null && itemToAdd.Template == PouchId)
            {
                Console.WriteLine("[KeycardPouch] Pouch skipped during death settlement; insurance will not return it.");
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Client-written snapshot of the keys that were in the pouch during the raid.
    /// Used only during a death settlement: missing item IDs are rebuilt into the pouch,
    /// while transfers that survive normally are left untouched. The file is removed at
    /// every raid settlement, including successful extracts.
    /// </summary>
    private static class RaidJournalStore
    {
        internal static JsonUtil? Json;

        private static readonly JsonSerializerOptions ReadOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };

        private static string JournalPath => System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(PouchLoader).Assembly.Location) ?? ".",
            "raid-journal.json");

        internal static List<JournalKey> Read()
        {
            try
            {
                if (!File.Exists(JournalPath))
                {
                    return new List<JournalKey>();
                }

                var journal = System.Text.Json.JsonSerializer.Deserialize<JournalFile>(
                    File.ReadAllText(JournalPath), ReadOptions);
                return journal?.Items ?? new List<JournalKey>();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Raid journal could not be read: " + ex.Message);
                return new List<JournalKey>();
            }
        }

        internal static void Clear()
        {
            try
            {
                if (File.Exists(JournalPath))
                {
                    File.Delete(JournalPath);
                }
                var temporary = JournalPath + ".tmp";
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Raid journal could not be cleared: " + ex.Message);
            }
        }

        private static string? SlotName(int gridIndex)
        {
            if (gridIndex >= 0 && gridIndex < LegacyGridTitles.Length)
            {
                return LegacyGridTitles[gridIndex];
            }

            var extraIndex = gridIndex - LegacyGridTitles.Length;
            return extraIndex >= 0 && extraIndex < LegacyExtraAnyKeyTitles.Length
                ? LegacyExtraAnyKeyTitles[extraIndex]
                : null;
        }

        internal static Item? CreateItem(JournalKey entry, Item pouch, List<Item> currentItems)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Template)
                || pouch == null || Json == null)
            {
                return null;
            }

            var slotName = SlotName(entry.GridIndex);
            if (slotName == null)
            {
                Console.WriteLine($"[KeycardPouch] Raid journal item {entry.Id} has an unknown pouch page {entry.GridIndex}.");
                return null;
            }

            // Pouch grids are 5x6 and every journal entry is a one-cell key. Keep its
            // recorded cell when available; otherwise use the first free cell so a
            // restored item can never overlap a key that survived or another restore.
            const int width = 5;
            const int height = 6;
            var occupied = new bool[width, height];
            var pouchId = pouch.Id.ToString();
            foreach (var item in currentItems)
            {
                if (item == null || item.ParentId != pouchId || !string.Equals(item.SlotId, slotName, StringComparison.Ordinal))
                {
                    continue;
                }
                if (item.Location.HasValue
                    && item.Location.Value.Value is ItemLocation location
                    && location.X is int x && location.Y is int y
                    && x >= 0 && x < width && y >= 0 && y < height)
                {
                    occupied[x, y] = true;
                }
            }

            var cellX = entry.X;
            var cellY = entry.Y;
            if (cellX < 0 || cellX >= width || cellY < 0 || cellY >= height || occupied[cellX, cellY])
            {
                cellX = -1;
                cellY = -1;
                for (var y = 0; y < height && cellY < 0; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        if (!occupied[x, y])
                        {
                            cellX = x;
                            cellY = y;
                            break;
                        }
                    }
                }
            }

            if (cellX < 0 || cellY < 0)
            {
                Console.WriteLine($"[KeycardPouch] No free pouch cell for journaled key {entry.Id} on page {slotName}.");
                return null;
            }

            var json =
                "{\"_id\":" + System.Text.Json.JsonSerializer.Serialize(entry.Id)
                + ",\"_tpl\":" + System.Text.Json.JsonSerializer.Serialize(entry.Template)
                + ",\"parentId\":" + System.Text.Json.JsonSerializer.Serialize(pouchId)
                + ",\"slotId\":" + System.Text.Json.JsonSerializer.Serialize(slotName)
                + ",\"location\":{\"x\":" + cellX
                + ",\"y\":" + cellY
                + ",\"r\":" + (entry.R != 0 ? 1 : 0) + "}"
                + ",\"upd\":{\"SpawnedInSession\":false,\"Key\":{\"NumberOfUsages\":" + Math.Max(0, entry.Uses) + "}}}";

            try
            {
                return Json.Deserialize<Item>(json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[KeycardPouch] Raid journal item {entry.Id} could not be rebuilt: " + ex.Message);
                return null;
            }
        }

        internal sealed class JournalFile
        {
            public int Version { get; set; }
            public int WorldId { get; set; }
            public string? SavedAtUtc { get; set; }
            public List<JournalKey>? Items { get; set; }
        }

        internal sealed class JournalKey
        {
            public string? Id { get; set; }
            public string? Template { get; set; }
            public int GridIndex { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int R { get; set; }
            public bool SpawnedInSession { get; set; }
            public int Uses { get; set; }
        }
    }

    /// <summary>
    /// SPT 5.0 death guard: save the pouch subtree from the server profile before
    /// HandlePostRaidPmc, and merge it back after the original method if the
    /// client's post-raid profile (and therefore SetInventory/DeleteInventory)
    /// did not carry the custom-slot pouch through the death transition.
    /// </summary>
    private static class DeathGuard
    {
        [ThreadStatic]
        private static List<Item> _preRaidPouch;
        [ThreadStatic]
        private static List<Item> _clientPouch;
        [ThreadStatic]
        private static HashSet<string> _keepPouchIds;
        [ThreadStatic]
        private static List<RaidJournalStore.JournalKey>? _journalKeys;

        public static void Prefix(SptProfile fullServerProfile, bool isDead, EndLocalRaidRequestData request)
        {
            _preRaidPouch = null;
            _clientPouch = null;
            _keepPouchIds = null;
            _journalKeys = null;
            if (!isDead)
            {
                return;
            }

            _journalKeys = RaidJournalStore.Read();

            try
            {
                _preRaidPouch = CapturePouchTree(fullServerProfile?.CharacterData?.PmcData);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Failed to save the pre-death pouch snapshot: " + ex);
            }

            // Capture the client's post-raid pouch BEFORE the original method copies the
            // inventory into the server profile and DeleteInventory mutates/removes items.
            try
            {
                _clientPouch = CapturePouchTree(request?.Results?.Profile);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Failed to capture the pre-settlement client pouch: " + ex.Message);
            }

            var keep = new HashSet<string>();
            if (_preRaidPouch != null)
            {
                foreach (var item in _preRaidPouch)
                {
                    keep.Add(item.Id.ToString());
                }
            }
            if (_clientPouch != null)
            {
                foreach (var item in _clientPouch)
                {
                    keep.Add(item.Id.ToString());
                }
            }
            // Also exempt keys that the client journal says were in the pouch during
            // this raid, even if the pre-raid/server or client snapshot missed one.
            if (_journalKeys.Count > 0)
            {
                foreach (var entry in _journalKeys)
                {
                    if (!string.IsNullOrWhiteSpace(entry?.Id))
                    {
                        keep.Add(entry.Id);
                    }
                }
            }
            _keepPouchIds = keep;
            Console.WriteLine($"[KeycardPouch] Death precheck captured {_preRaidPouch?.Count ?? 0} pre-raid, {_clientPouch?.Count ?? 0} client post-raid pouch item(s), and {_journalKeys.Count} journaled key(s).");
        }

        // IsItemKeptAfterDeath is called by SPT's DeleteInventory for every item. Exempt the
        // pouch and everything inside it so keys obtained during this raid are not stripped by
        // the normal death cleanup before our postfix can restore anything.
        public static bool KeepPouchItems(PmcData pmcData, Item itemToCheck, ref bool __result)
        {
            var keep = _keepPouchIds;
            if (keep != null && itemToCheck != null && keep.Contains(itemToCheck.Id.ToString()))
            {
                __result = true;
                return false;
            }

            return true;
        }

        public static void Postfix(SptProfile fullServerProfile, bool isDead, EndLocalRaidRequestData request)
        {
            try
            {
                RestoreAfterDeath(fullServerProfile, isDead, request);
            }
            finally
            {
                // The server may have produced a fresh replacement before the original pouch was
                // restored. Merge both trees before the next request can persist this profile.
                ReconcileAfterDeath(fullServerProfile);
            }
        }

        private static void ReconcileAfterDeath(SptProfile fullServerProfile)
        {
            try
            {
                var outcome = PouchReconciliation.Reconcile(fullServerProfile?.CharacterData?.PmcData?.Inventory);
                if (!outcome.HadDuplicates)
                {
                    return;
                }

                if (outcome.Success)
                {
                    Console.WriteLine($"[KeycardPouch] Death settlement merged duplicate pouches safely: {outcome.Detail}.");
                }
                else
                {
                    Console.WriteLine($"[KeycardPouch] Death settlement left duplicate pouches untouched to prevent item loss: {outcome.Detail}.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Death settlement duplicate reconciliation failed without deleting items: " + ex.Message);
            }
        }

        private static void RestoreAfterDeath(SptProfile fullServerProfile, bool isDead, EndLocalRaidRequestData request)
        {
            var preRaidPouch = _preRaidPouch;
            var clientPouch = _clientPouch;
            var journalKeys = _journalKeys;
            _preRaidPouch = null;
            _clientPouch = null;
            _keepPouchIds = null;
            _journalKeys = null;
            // The journal covers exactly one raid. Clear it for successful extracts too,
            // so a later death can never restore stale keys from an earlier raid.
            RaidJournalStore.Clear();
            if (!isDead)
            {
                return;
            }

            try
            {
                var pmc = fullServerProfile?.CharacterData?.PmcData;
                var items = pmc?.Inventory?.Items;
                if (items == null)
                {
                    return;
                }

                var ids = new HashSet<string>();
                foreach (var item in items)
                {
                    ids.Add(item.Id.ToString());
                }

                var candidates = new List<Item>();
                if (clientPouch != null)
                {
                    candidates.AddRange(clientPouch);
                }
                else
                {
                    try
                    {
                        candidates.AddRange(CapturePouchTree(request?.Results?.Profile));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("[KeycardPouch] Failed to read the client post-raid pouch: " + ex.Message);
                    }
                }

                if (preRaidPouch != null)
                {
                    candidates.AddRange(preRaidPouch);
                }

                var added = 0;
                foreach (var item in candidates)
                {
                    var id = item.Id.ToString();
                    if (ids.Add(id))
                    {
                        items.Add(item);
                        added++;
                    }
                }

                RestoreJournalKeys(items, ids, journalKeys, ref added);

                if (added > 0)
                {
                    Console.WriteLine($"[KeycardPouch] Restored {added} pouch-related item(s) after death settlement (pre-raid snapshot + client post-raid pouch).");
                }
                else
                {
                    Console.WriteLine("[KeycardPouch] Pouch items are still present after death settlement; nothing to restore.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[KeycardPouch] Death-retention pouch patch error: " + ex);
            }
        }

        private static int RestoreJournalKeys(
            List<Item> items,
            HashSet<string> ids,
            List<RaidJournalStore.JournalKey>? journalKeys,
            ref int added)
        {
            if (journalKeys == null || journalKeys.Count == 0)
            {
                return 0;
            }

            var pouch = items.FirstOrDefault(item => item != null && item.Template == PouchId);
            if (pouch == null)
            {
                Console.WriteLine("[KeycardPouch] Raid journal found no pouch in the post-raid profile; skipped restoration.");
                return 0;
            }

            var restored = 0;
            foreach (var entry in journalKeys)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || ids.Contains(entry.Id))
                {
                    continue;
                }

                var rebuilt = RaidJournalStore.CreateItem(entry, pouch, items);
                if (rebuilt == null)
                {
                    continue;
                }

                items.Add(rebuilt);
                ids.Add(entry.Id);
                added++;
                restored++;
            }

            if (restored > 0)
            {
                Console.WriteLine($"[KeycardPouch] Raid journal restored {restored} lost key(s).");
            }
            else
            {
                Console.WriteLine("[KeycardPouch] Raid journal keys are all still present; nothing to restore.");
            }

            return restored;
        }

        private static List<Item> CapturePouchTree(PmcData? pmc)
        {
            var result = new List<Item>();
            var items = pmc?.Inventory?.Items;
            if (items == null || items.Count == 0)
            {
                return result;
            }

            var ids = new HashSet<string>();
            foreach (var item in items)
            {
                if (item.Template == PouchId)
                {
                    ids.Add(item.Id.ToString());
                }
            }

            if (ids.Count == 0)
            {
                return result;
            }

            var grew = true;
            while (grew)
            {
                grew = false;
                foreach (var item in items)
                {
                    if (item.ParentId == null)
                    {
                        continue;
                    }

                    var id = item.Id.ToString();
                    if (ids.Contains(id))
                    {
                        continue;
                    }

                    if (ids.Contains(item.ParentId.ToString()))
                    {
                        ids.Add(id);
                        grew = true;
                    }
                }
            }

            foreach (var item in items)
            {
                if (ids.Contains(item.Id.ToString()))
                {
                    result.Add(item);
                }
            }

            return result;
        }
    }

    private sealed class ProfileLoadPatch
    {
        public static PouchLoader Loader;

        public static void Postfix(ref Task __result)
        {
            __result = Wrap(__result);
        }

        private static async Task Wrap(Task original)
        {
            await original;
            Loader?.EnsureAll();
        }
    }
}
