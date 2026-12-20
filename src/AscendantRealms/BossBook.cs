using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Remembers the bosses met in each dungeon (for every character on this computer), so the boss journal can
    // list them for dungeons without tiered loot.
    internal static class BossBook
    {
        private static readonly Dictionary<string, SortedSet<string>> seen = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        private static string path;
        private static float scanAt;

        internal static IEnumerable<string> Seen(string scene)
        {
            EnsureLoaded();
            return scene != null && seen.TryGetValue(scene, out var names) ? names.ToArray() : Array.Empty<string>();
        }

        internal static void Tick()
        {
            if (Time.unscaledTime < scanAt || GameData.Zoning || GameData.PlayerStats == null) return;
            scanAt = Time.unscaledTime + 5f;
            var scene = SceneManager.GetActiveScene();
            if (!DungeonClear.IsDungeon(scene.name)) return;
            EnsureLoaded();
            bool added = false;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc == null || npc.gameObject.scene != scene || !DungeonClear.Combatant(npc) || !DungeonClear.Boss(npc, scene.name)) continue;
                string name = DungeonClear.BossName(npc);
                if (string.IsNullOrEmpty(name) || name.IndexOf('|') >= 0) continue;
                if (!seen.TryGetValue(scene.name, out var names)) seen[scene.name] = names = new SortedSet<string>(StringComparer.Ordinal);
                added |= names.Add(name);
            }
            if (added) Save();
        }

        private static void EnsureLoaded()
        {
            string profile = FusionTestSession.StoragePath(GameData.PlayerStats);
            string file = profile == null ? null : Path.Combine(Path.GetDirectoryName(profile) ?? "", "boss-journal-v1.txt");
            if (file == null || file == path) return;
            path = file;
            seen.Clear();
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path))
                {
                    var fields = line.Split(new[] { '|' });
                    if (fields.Length != 2 || fields[0].Length == 0 || fields[1].Length == 0) continue;
                    if (!seen.TryGetValue(fields[0], out var names)) seen[fields[0]] = names = new SortedSet<string>(StringComparer.Ordinal);
                    names.Add(fields[1]);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Boss journal. " + ex.Message);
            }
        }

        private static void Save()
        {
            if (path == null) return;
            try
            {
                var text = new StringBuilder();
                foreach (var entry in seen) foreach (var name in entry.Value) text.Append(entry.Key).Append('|').Append(name).Append('\n');
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogWarning("[AscendantRealms] Boss journal. " + ex.Message);
            }
        }
    }
}
