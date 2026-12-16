#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyDungeonTooltips(Stats player, string path, Action<string> log)
        {
            string directory = Path.GetDirectoryName(path);
            var window = GameData.ItemInfoWindow;
            var close = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");
            var panel = (GameObject)AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow").GetValue(window);
            var title = (TMP_Text)AccessTools.Field(typeof(ItemInfoWindow), "ItemName").GetValue(window);
            var position = new Vector2(Screen.width * .4f, Screen.height * .6f);
            foreach (string file in new[] { "Island-Tomb-loot.csv", "Bonepits-loot.csv", "krakengard-fixture.csv" })
            {
                var ids = File.ReadLines(Path.Combine(directory, file)).Skip(1)
                    .Select(line => line.Substring(line.LastIndexOf(',') + 1).Trim('"'))
                    .Where(id => id.StartsWith("ar_", StringComparison.Ordinal)).Distinct().ToArray();
                if (ids.Length == 0) throw new InvalidOperationException("No dungeon loot rows in " + file);
                for (int i = 0; i < ids.Length; i++)
                {
                    var item = GameData.ItemDB.GetItemByID(ids[i]);
                    if (!DungeonLoot.IsDungeonGear(item)) throw new InvalidOperationException("Missing loot item " + ids[i]);
                    close.Invoke(window, null);
                    window.DisplayItem(item, position, 1, player.MyInv);
                    Canvas.ForceUpdateCanvases();
                    var body = panel.GetComponentsInChildren<TMP_Text>().Single(label => label.name == "Item description text");
                    title.ForceMeshUpdate();
                    body.ForceMeshUpdate();
                    if (!title.text.Contains(item.ItemName) || title.isTextTruncated && !body.text.Contains(title.text)
                        || !body.text.Contains("Dungeon Tier ") || body.isTextOverflowing)
                        throw new InvalidOperationException("Missing or clipped tooltip text for " + item.ItemName);
                    if (item.WornEffect != null && !body.text.Contains(item.WornEffect.SpellDesc))
                        throw new InvalidOperationException("Missing worn effect for " + item.ItemName);
                    var proc = item.IsWand ? item.WandEffect : item.IsBow ? item.BowEffect : item.WeaponProcOnHit;
                    if (DungeonLoot.IsProc(proc) && (!body.text.Contains(proc.SpellName) || !body.text.Contains(proc.SpellDesc)))
                        throw new InvalidOperationException("Missing proc details for " + item.ItemName);
                    if (i % 40 == 39) yield return null;
                }
                log($"PASS {file}: {ids.Length} generated item tooltips across all ten tiers.");
            }
            close.Invoke(window, null);
        }
    }
}
#endif
