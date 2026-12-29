using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace KeycardPouch
{
    /// <summary>
    /// Writes a snapshot of the keys currently in the pouch while a raid is active.
    /// The server reads this file only during a death settlement and restores journaled
    /// keys only if their item IDs are completely missing after the normal cleanup.
    /// Hideout/stash inventory changes are never written.
    /// </summary>
    internal static class PouchRaidJournal
    {
        private static readonly string JournalPath = ResolveJournalPath();
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };
        private static int _worldId;
        private static bool _initialized;
        private static string _lastSignature = "";
        private static float _nextObserve;

        private static string ResolveJournalPath()
        {
            try
            {
                var pluginDirectory = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
                if (string.IsNullOrEmpty(pluginDirectory))
                    return "";

                var gameRoot = Path.GetFullPath(Path.Combine(pluginDirectory, "..", "..", ".."));
                return Path.Combine(gameRoot, "SPT_Runtime", "user", "mods", "KeycardPouch", "raid-journal.json");
            }
            catch
            {
                return "";
            }
        }

        /// <summary>Remove a journal left by an earlier game process. Called once from Plugin.Load.</summary>
        internal static void ClearOnGameStart()
        {
            if (string.IsNullOrEmpty(JournalPath))
                return;
            try
            {
                if (File.Exists(JournalPath))
                    File.Delete(JournalPath);
            }
            catch (Exception exception)
            {
                Plugin.Log.LogWarning("KeycardPouch raid journal: could not clear old journal: " + exception.Message);
            }
        }

        /// <summary>
        /// Called while the pouch UI is present (and right after a successful auto-fill move).
        /// The file contains only the current in-raid pouch snapshot, so a key deliberately
        /// removed before death is dropped from the journal as well.
        /// </summary>
        internal static void Observe(CompoundItem pouch, bool force = false)
        {
            if (pouch == null || string.IsNullOrEmpty(JournalPath))
                return;
            if (!force && Time.unscaledTime < _nextObserve)
                return;
            _nextObserve = Time.unscaledTime + 0.2f;

            if (!TryGetRaid(out var worldId))
                return;
            if (!_initialized || _worldId != worldId)
            {
                _worldId = worldId;
                _initialized = true;
                _lastSignature = "";
            }

            try
            {
                var entries = new List<JournalKey>();
                foreach (var candidate in pouch.GetAllItemsFromCollection())
                {
                    var key = candidate as Key;
                    if (key == null || string.IsNullOrEmpty(key.Id))
                        continue;
                    if (key.CurrentAddress is not GridItemAddress address || address.Grid == null)
                        continue;

                    var gridIndex = -1;
                    for (var i = 0; i < pouch.Grids.Length; i++)
                    {
                        var grid = pouch.Grids[i];
                        if (grid != null && string.Equals(grid.ID, address.Grid.ID, StringComparison.OrdinalIgnoreCase))
                        {
                            gridIndex = i;
                            break;
                        }
                    }
                    if (gridIndex < 0)
                        continue;

                    var location = address.LocationInGrid;
                    var component = key.GetItemComponent<KeyComponent>();
                    entries.Add(new JournalKey
                    {
                        Id = key.Id,
                        Template = key.StringTemplateId,
                        GridIndex = gridIndex,
                        X = location != null ? location.x : 0,
                        Y = location != null ? location.y : 0,
                        R = location != null ? Convert.ToInt32(location.r) : 0,
                        SpawnedInSession = key.SpawnedInSession,
                        Uses = component != null ? component.NumberOfUsages : 0,
                    });
                }

                entries.Sort((a, b) =>
                {
                    var result = a.GridIndex.CompareTo(b.GridIndex);
                    if (result != 0) return result;
                    result = a.Y.CompareTo(b.Y);
                    if (result != 0) return result;
                    result = a.X.CompareTo(b.X);
                    if (result != 0) return result;
                    return string.CompareOrdinal(a.Id, b.Id);
                });

                var signatureBuilder = new System.Text.StringBuilder();
                foreach (var entry in entries)
                {
                    signatureBuilder.Append(entry.Id).Append('|').Append(entry.Template).Append('|')
                        .Append(entry.GridIndex).Append('|').Append(entry.X).Append('|').Append(entry.Y).Append('|')
                        .Append(entry.R).Append('|').Append(entry.SpawnedInSession ? '1' : '0').Append('|')
                        .Append(entry.Uses).Append(';');
                }
                var signature = signatureBuilder.ToString();
                if (signature == _lastSignature && File.Exists(JournalPath))
                    return;

                var journal = new JournalFile
                {
                    Version = 1,
                    WorldId = worldId,
                    SavedAtUtc = DateTime.UtcNow.ToString("O"),
                    Items = entries,
                };

                Directory.CreateDirectory(Path.GetDirectoryName(JournalPath));
                var temporary = JournalPath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(journal, JsonOptions));
                File.Move(temporary, JournalPath, true);
                _lastSignature = signature;
                Plugin.Log.LogInfo("KeycardPouch raid journal: recorded " + entries.Count + " key(s).");
            }
            catch (Exception exception)
            {
                Plugin.Log.LogWarning("KeycardPouch raid journal write failed: " + exception.Message);
            }
        }

        private static bool TryGetRaid(out int worldId)
        {
            worldId = 0;
            if (!Singleton<GameWorld>.Instantiated)
                return false;
            var world = Singleton<GameWorld>.Instance;
            if (world == null || world is HideoutGameWorld)
                return false;
            worldId = world.GetInstanceID();
            return worldId != 0;
        }

        internal sealed class JournalFile
        {
            public int Version { get; set; }
            public int WorldId { get; set; }
            public string SavedAtUtc { get; set; }
            public List<JournalKey> Items { get; set; }
        }

        internal sealed class JournalKey
        {
            public string Id { get; set; }
            public string Template { get; set; }
            public int GridIndex { get; set; }
            public int X { get; set; }
            public int Y { get; set; }
            public int R { get; set; }
            public bool SpawnedInSession { get; set; }
            public int Uses { get; set; }
        }
    }
}
