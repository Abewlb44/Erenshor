using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AscendantRealms
{
    // One-time loot preview. It runs only while "ascendant-loot-preview.flag" sits in the game folder, once a character
    // is in the world. It builds every dungeon item for tiers 1-10 and writes a report plus icon sheets. It gives nothing
    // to the character and deletes the flag when it is done.
    internal static partial class DungeonLoot
    {
        private const string PreviewFlag = "ascendant-loot-preview.flag";
        private const int Cell = 96;
        private static bool previewChecked;

        internal static void TickPreview()
        {
            if (previewChecked || GameData.InCharSelect || GameData.Zoning || GameData.PlayerStats?.Myself == null
                || GameData.ItemDB?.ItemDB == null || GameData.ItemDB.ItemDB.Length == 0 || GameData.SpellDatabase == null) return;
            previewChecked = true;
            string root = Directory.GetParent(Application.dataPath).FullName;
            string flag = Path.Combine(root, PreviewFlag);
            if (!File.Exists(flag)) return;
            string folder = Path.Combine(root, "ascendant-loot-preview");
            try
            {
                Directory.CreateDirectory(folder);
                WritePreview(folder);
                File.Delete(flag);
                Debug.Log("[AscendantRealms] Loot preview written to " + folder);
            }
            catch (Exception exception)
            {
                File.WriteAllText(Path.Combine(folder, "error.txt"), exception.ToString());
                Debug.LogError("[AscendantRealms] Loot preview failed: " + exception);
            }
        }

        private static void WritePreview(string folder)
        {
            var report = new StringBuilder();
            report.AppendLine("Ascendant Realms loot preview · " + DateTime.Now.ToString("u"));
            // Make sure the template cache exists before naming the new bases' vanilla templates.
            Drop(Tables[0], 0, 1, 0);
            report.AppendLine("Templates for the new gear kinds:");
            for (int gear = 16; gear < Bases.Length; gear++)
            {
                var template = TemplateFor(gear);
                report.AppendLine($"  {gear} {Bases[gear].Name}: {template?.ItemName ?? "NONE FOUND"} (level {template?.ItemLevel}, slot {template?.RequiredSlot}, "
                    + $"type {template?.ThisWeaponType}, icon pool {(template == null ? 0 : IconPool(gear, template).Length)})");
            }
            foreach (var table in Tables)
            {
                report.AppendLine();
                report.AppendLine("==== " + table.Name);
                var gearSheet = new Color32[Bases.Length * Cell * 10 * Cell];
                var procSheet = new Color32[16 * Cell * 10 * Cell];
                for (int tier = 1; tier <= 10; tier++)
                {
                    report.AppendLine($"-- Tier {tier} ({table.Tiers[tier - 1]}) · art: "
                        + (table.PaintedStyles[tier - 1] >= 0 ? "painted sheet " + table.PaintedStyles[tier - 1] : "vanilla icons"));
                    var shown = new HashSet<int>();
                    var procs = new List<Spell>();
                    for (int family = 0; family < table.Families.Length; family++)
                    {
                        int entries = table.Families[family].Boss ? 4 : 2;
                        for (int entry = 0; entry < entries; entry++)
                        {
                            var item = Drop(table, family, tier, entry);
                            int gear = BaseIndex(table, family, tier, entry);
                            if (item == null)
                            {
                                report.AppendLine($"   MISSING {table.Families[family].Name} entry {entry} gear {gear}");
                                continue;
                            }
                            report.AppendLine("   " + Describe(item, table.Families[family], gear));
                            if (shown.Add(gear)) Paste(gearSheet, Bases.Length, gear, 10 - tier, item.ItemIcon);
                            var proc = ProcOf(item);
                            if (proc != null && procs.Count < 16 && procs.All(known => known.SpellIcon != proc.SpellIcon || known.SpellName != proc.SpellName))
                            {
                                Paste(procSheet, 16, procs.Count, 10 - tier, proc.SpellIcon);
                                procs.Add(proc);
                            }
                        }
                    }
                    var missingKinds = Enumerable.Range(0, Bases.Length).Where(gear => !shown.Contains(gear)).Select(gear => Bases[gear].Name).ToArray();
                    if (missingKinds.Length > 0) report.AppendLine("   Not generated this tier: " + string.Join(", ", missingKinds));
                }
                string name = table.Name.Replace(" ", "");
                Save(Path.Combine(folder, name + "-gear.png"), gearSheet, Bases.Length * Cell, 10 * Cell);
                Save(Path.Combine(folder, name + "-procs.png"), procSheet, 16 * Cell, 10 * Cell);
            }
            WriteAttunedPreview(folder);
            report.AppendLine();
            report.AppendLine("Sheets: one row per tier (Tier 1 at the top); gear sheet columns are gear kinds 0-20 in this order:");
            report.AppendLine("  " + string.Join(", ", Enumerable.Range(0, Bases.Length).Select(gear => $"{gear} {Bases[gear].Name}")));
            File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        }


        // Attuned pieces: per dungeon, every boss's three pieces at every tier, with stats, bonuses and worn look.
        // Sheet: one row per tier (Tier 1 at the top), three columns per boss.
        private static void WriteAttunedPreview(string folder)
        {
            var report = new StringBuilder();
            report.AppendLine("Attuned boss pieces · " + DateTime.Now.ToString("u"));
            foreach (var table in Tables)
            {
                var bosses = Enumerable.Range(0, table.Families.Length).Where(family => table.Families[family].Boss).ToArray();
                int columns = bosses.Length * AttunedPieces;
                var sheet = new Color32[columns * Cell * 10 * Cell];
                report.AppendLine();
                report.AppendLine("==== " + table.Name);
                for (int tier = 1; tier <= 10; tier++)
                {
                    report.AppendLine($"-- Tier {tier} ({table.Tiers[tier - 1]})");
                    for (int b = 0; b < bosses.Length; b++)
                    {
                        var entries = AttunedEntries(table, bosses[b], tier);
                        for (int piece = 0; piece < entries.Length; piece++)
                        {
                            var item = Drop(table, bosses[b], tier, entries[piece]);
                            int gear = BaseIndex(table, bosses[b], tier, entries[piece]);
                            if (item == null) { report.AppendLine($"   MISSING {table.Families[bosses[b]].Name} piece {piece}"); continue; }
                            report.AppendLine("   " + Describe(item, table.Families[bosses[b]], gear) + " ·" + AttunedLore(entries[piece], tier).Replace("\n", " "));
                            Paste(sheet, columns, b * AttunedPieces + piece, 10 - tier, item.ItemIcon);
                        }
                    }
                }
                Save(Path.Combine(folder, table.Name.Replace(" ", "").Replace("'", "") + "-attuned.png"), sheet, columns * Cell, 10 * Cell);
            }
            File.WriteAllText(Path.Combine(folder, "attuned.txt"), report.ToString());
        }

        private static Spell ProcOf(Item item) => item.IsWand ? item.WandEffect : item.IsBow ? item.BowEffect : item.WeaponProcOnHit;

        private static string Describe(Item item, Family family, int gear)
        {
            var proc = ProcOf(item);
            float chance = item.IsWand ? item.WandProcChance : item.IsBow ? item.BowProcChance : item.WeaponProcChance;
            var parts = new List<string>
            {
                $"[{gear} {(family.Boss ? "boss" : "trash")} {family.Name}] {item.ItemName}",
                $"{item.RequiredSlot}/{item.ThisWeaponType}{(item.Shield ? "/shield" : "")}",
                $"icon {item.ItemIcon?.name ?? "none"}"
            };
            if (item.WeaponDmg > 0) parts.Add($"dmg {item.WeaponDmg} delay {item.WeaponDly:0.##}");
            parts.Add($"AC {item.AC} HP {item.HP} MP {item.Mana} STR {item.Str} END {item.End} DEX {item.Dex} AGI {item.Agi} INT {item.Int} WIS {item.Wis} CHA {item.Cha}");
            if (proc != null) parts.Add($"proc {proc.SpellName} {chance:0.#}% icon {proc.SpellIcon?.name}: {proc.SpellDesc}");
            if (item.WornEffect != null) parts.Add("worn " + item.WornEffect.SpellName + " icon " + item.WornEffect.SpellIcon?.name);
            parts.Add($"look {item.EquipmentToActivate} · trims {item.ShoulderTrimL}/{item.ElbowTrimL}/{item.KneeTrimL} · colour #{ColorUtility.ToHtmlStringRGB(item.ItemPrimaryColor)}");
            if (item.ItemEffectOnClick != null) parts.Add("click " + item.ItemEffectOnClick.SpellName);
            parts.Add("classes " + string.Join("/", item.Classes?.Where(kind => kind != null).Select(kind => kind.DisplayName) ?? new string[0]));
            return string.Join(" · ", parts);
        }

        private static void Paste(Color32[] sheet, int columns, int column, int row, Sprite icon)
        {
            var pixels = icon == null ? null : KrakengardArt.ReadSprite(icon);
            int width = columns * Cell;
            for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                var color = pixels?[y * Cell + x] ?? new Color32(200, 0, 200, 255);
                bool frame = x == 0 || y == 0;
                sheet[(row * Cell + y) * width + column * Cell + x] = frame ? new Color32(40, 40, 40, 255) : color;
            }
        }

        private static void Save(string path, Color32[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false);
                File.WriteAllBytes(path, ImageConversion.EncodeToPNG(texture));
            }
            finally { UnityEngine.Object.Destroy(texture); }
        }
    }
}
