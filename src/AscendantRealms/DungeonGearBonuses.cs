using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class DungeonGearBonuses
    {
        internal enum Kind { ProcChance, CriticalChance, CriticalDamage }
        private static readonly Dictionary<string, (Kind Stat, int Value)> Bonuses =
            new Dictionary<string, (Kind Stat, int Value)>(StringComparer.Ordinal);

        internal static void Install(Harmony harmony)
        {
            var transpiler = new HarmonyMethod(typeof(DungeonGearBonuses), nameof(ProcChanceReads));
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Stats)))
                if (method.Name is "CheckProc" or "CheckSEProcsOnly") harmony.Patch(method, transpiler: transpiler);
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(PlayerCombat)))
                if (method.Name is "DoBowAttack" or "DoWandAttack") harmony.Patch(method, transpiler: transpiler);
        }

        internal static void Apply(Item item, KrakengardRelicProfile profile)
        {
            if (!profile.Boss || profile.Basis is not (11 or 12 or 13 or 15)
                || (profile.Tier + profile.Family + profile.Entry) % 3 == 0) return;
            var stat = (Kind)((profile.Family + profile.Entry + profile.Tier) / 2 % 3);
            int amount = stat switch
            {
                Kind.ProcChance => 1 + profile.Tier / 4,
                Kind.CriticalChance => 1 + profile.Tier / 4,
                _ => 3 + profile.Tier / 2
            };
            amount = EquipmentEffectScaling.Scale(amount, EquipmentEffectScaling.TierMultiplier(profile.Tier));
            Bonuses[item.Id] = (stat, amount);
            item.Lore += $"\nWorn · {Describe(stat, amount)}";
        }

        internal static bool Has(Item item) => item?.Id != null && Bonuses.ContainsKey(EquipmentEnchantments.OriginalId(item));

        private static string Describe(Kind kind, int amount) => kind switch
        {
            Kind.ProcChance => $"+{amount} percentage points to on-hit proc chance",
            Kind.CriticalChance => $"+{amount}% weapon and spell critical chance",
            _ => $"+{amount}% critical damage"
        };

        private static string MasteryKey(Kind kind) => "spell_gear_bonus_" + (int)kind;

        private static int Amount(Stats wearer, Kind kind, int basis, int rank) =>
            EquipmentEffectScaling.Scale(basis, EquipmentEffectScaling.ProgressMultiplier(
                Mathf.Max(0, rank), FusionGameplay.ItemEffectMasteryPower(MasteryKey(kind), wearer)));

        internal static string DescribeForGear(string lore, Item item, int rank, Stats player)
        {
            if (!Bonuses.TryGetValue(EquipmentEnchantments.OriginalId(item), out var bonus)) return lore;
            return lore.Replace(Describe(bonus.Stat, bonus.Value),
                $"{Describe(bonus.Stat, Amount(player, bonus.Stat, bonus.Value, rank))} · Mastery "
                + $"{FusionGameplay.ItemEffectMasteryLevel(MasteryKey(bonus.Stat), player)}/50");
        }

        internal static void Train(Character wearer)
        {
            if (wearer != GameData.PlayerStats?.Myself || wearer.MyStats?.MyInv?.EquipmentSlots == null) return;
            int seen = 0;
            foreach (var slot in wearer.MyStats.MyInv.EquipmentSlots)
            {
                if (slot?.MyItem?.Id == null || !Bonuses.TryGetValue(EquipmentEnchantments.OriginalId(slot.MyItem), out var bonus)) continue;
                int bit = 1 << (int)bonus.Stat;
                if ((seen & bit) != 0) continue;
                seen |= bit;
                FusionGameplay.TrainItemEffect(wearer, MasteryKey(bonus.Stat));
            }
        }

        internal static int Bonus(Stats stats, Kind kind)
        {
            if (stats?.MyInv?.EquipmentSlots == null) return 0;
            int total = 0;
            foreach (var slot in stats.MyInv.EquipmentSlots)
            {
                var item = slot?.MyItem;
                if (item?.Id != null && Bonuses.TryGetValue(EquipmentEnchantments.OriginalId(item), out var bonus) && bonus.Stat == kind)
                    total += Amount(stats, kind, bonus.Value, EquipmentFusion.RankOf(slot.Quantity));
            }
            // Critical damage multiplies every critical hit, so a set of it counts in full up to 25% and stays under 60%.
            return kind == Kind.CriticalDamage ? Mathf.RoundToInt(AtlasPassives.Taper(total, 25f, 35f)) : total;
        }

#if KRAKENGARD_FIXTURE
        internal static bool Has(Item item, Kind kind) => Bonuses.TryGetValue(item.Id, out var value) && value.Stat == kind;
#endif

        internal static float AdjustProcChance(float chance, Stats stats)
        {
            int bonus = Bonus(stats, Kind.ProcChance);
            chance *= 1f + EquipmentEnchantments.Bonus(stats, EquipmentEnchantments.Kind.Fateful) / 100f;
            if (chance > 100f) return 100f;
            return chance <= 0f || bonus == 0 ? chance : Mathf.Min(100f, chance + Mathf.Min(8, bonus));
        }

        private static int AdjustStatusProcChance(int chance, Stats stats) => Mathf.RoundToInt(AdjustProcChance(chance, stats));

        private static IEnumerable<CodeInstruction> ProcChanceReads(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            FieldInfo playerStats = AccessTools.Field(typeof(PlayerCombat), "myStats");
            var adjust = AccessTools.DeclaredMethod(typeof(DungeonGearBonuses), nameof(AdjustProcChance));
            var adjustStatus = AccessTools.DeclaredMethod(typeof(DungeonGearBonuses), nameof(AdjustStatusProcChance));
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.opcode != OpCodes.Ldfld || instruction.operand is not FieldInfo field) continue;
                bool statusProc = field.DeclaringType == typeof(Spell) && field.Name == nameof(Spell.AddProcChance);
                bool weaponProc = field.DeclaringType == typeof(Item) && field.Name is
                    nameof(Item.WeaponProcChance) or nameof(Item.BowProcChance) or nameof(Item.WandProcChance);
                if (!statusProc && !weaponProc) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                if (original.DeclaringType == typeof(PlayerCombat))
                    yield return new CodeInstruction(OpCodes.Ldfld, playerStats);
                yield return new CodeInstruction(OpCodes.Call, statusProc ? adjustStatus : adjust);
            }
        }
    }
}
