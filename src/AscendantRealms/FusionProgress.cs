using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Any copy of an item brings its fusion closer to the next rank. A rank is worth twice the one before: +1 is 2 copies, +4 is 16,
    // +10 is 1024. What does not fill a rank yet is kept in the item's own quality number, so it goes wherever the item goes: bags,
    // bank, auction, trades and saves.
    //
    // The number is a flag above any stack size, the progress in copies, and the plain quality in the lowest byte. Co-op sends
    // that byte alone, so others still see the right rank.
    internal static class FusionProgress
    {
        private const int Flag = 1 << 30;

        internal static int Plain(int quality) => quality >= Flag ? quality & 0xFF : quality;
        internal static int Of(int quality) => quality >= Flag ? (quality - Flag) >> 8 : 0;
        internal static int With(int plain, int progress) => progress <= 0 ? plain : Flag + (progress << 8) + plain;

        // Copies a rank is worth, and those from it to the next: the same number.
        internal static int Copies(int rank) => 1 << Math.Max(0, rank);
        internal static int Worth(int quality) => Copies(EquipmentFusion.RankOf(quality)) + Of(quality);
        internal static int Needed(int quality) => EquipmentFusion.NextQuality(quality) < 0 ? 0 : Copies(EquipmentFusion.RankOf(quality));
        internal static float Share(int quality) => Needed(quality) is int needed && needed > 0 ? Of(quality) / (float)needed : 0f;

        // What an item becomes with more copies. Nothing is lost on the way, except what goes past the highest rank.
        internal static int Add(int quality, long copies)
        {
            int plain = Plain(quality);
            long progress = Of(quality) + Math.Max(0L, copies);
            while (Needed(plain) is int needed && needed > 0 && progress >= needed) { progress -= needed; plain = EquipmentFusion.NextQuality(plain); }
            return Needed(plain) == 0 ? plain : With(plain, (int)progress);
        }

        // Never rounded up, so that a full bar always means a new rank.
        internal static string Percent(float share) => share <= 0f ? "0%" : share < .01f ? FormattableString.Invariant($"{Mathf.Max(.1f, Mathf.Floor(share * 1000f) / 10f):0.#}%") : $"{Mathf.FloorToInt(share * 100f + .001f)}%";
        internal static string Label(int quality) => EquipmentFusion.RankLabel(quality) + (Of(quality) > 0 ? $" ({Percent(Share(quality))})" : "");

        private static (Item Item, int Quality) shown;
        internal static string TooltipLine(Item item) => item != null && shown.Item == item && Of(shown.Quality) > 0
            ? $"Fusion to +{EquipmentFusion.RankOf(shown.Quality) + 1} · {Percent(Share(shown.Quality))} ({Of(shown.Quality)} of {Needed(shown.Quality)} copies)" : "";

        // The game compares an item's quality with fixed numbers to colour, name and announce it. There it reads the plain one.
        private static readonly (Type Type, string Name)[] Readers =
        {
            (typeof(ItemIcon), "Update"), (typeof(ItemIcon), "InteractItemSlot"), (typeof(ItemIcon), "LootItemFromSlot"), (typeof(ItemIcon), "OnPointerEnter"),
            (typeof(ItemIcon), "QuickBank"), (typeof(ItemIcon), "QuickDebank"), (typeof(ItemIcon), "QuickSmith"), (typeof(ItemIcon), "QuickTrade"),
            (typeof(LootWindow), "LootAll"), (typeof(LootWindow), "UpdateLootTitles"), (typeof(PlayerControl), "CalcGearScore"),
            (typeof(TradeWindow), "CheckOfferingStones"), (typeof(Smithing), "Combine"), (typeof(BlessingAltar), "SubmitBlessing"), (typeof(ModularParts), "UpdatePlayerVisuals")
        };

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod First(string name) => new HarmonyMethod(typeof(FusionProgress), name) { priority = Priority.First };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "DisplayItem"), prefix: First(nameof(ShowPlain)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CompareEquipment), "DisplayItem"), prefix: First(nameof(ComparePlain)));
            foreach (var (type, name) in Readers)
                foreach (var method in AccessTools.GetDeclaredMethods(type).Where(one => one.Name == name))
                    harmony.Patch(method, transpiler: new HarmonyMethod(typeof(FusionProgress), nameof(ReadPlain)));
        }

        private static void ShowPlain(Item __0, ref int __2) { shown = (__0, __2); __2 = Plain(__2); }
        private static void ComparePlain(ref int __1, ref int __3) { __1 = Plain(__1); __3 = Plain(__3); }

        internal static int ReadsForTest;
        private static IEnumerable<CodeInstruction> ReadPlain(IEnumerable<CodeInstruction> instructions)
        {
            var quantity = AccessTools.Field(typeof(ItemIcon), nameof(ItemIcon.Quantity));
            var code = instructions.ToList();
            for (int i = 0; i < code.Count; i++)
            {
                yield return code[i];
                if (code[i].opcode != OpCodes.Ldfld || !Equals(code[i].operand, quantity) || i + 1 >= code.Count) continue;
                bool compared = new[] { 1, 2, 3, 10, 11, 15 }.Any(number => code[i + 1].LoadsConstant(number));
                // Amounts that are changed and written back belong to stacks.
                bool written = i + 3 < code.Count && code[i + 3].StoresField(quantity);
                if (compared && !written || code[i + 1].IsStloc())
                {
                    ReadsForTest++;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FusionProgress), nameof(Plain)));
                }
            }
        }
    }
}
