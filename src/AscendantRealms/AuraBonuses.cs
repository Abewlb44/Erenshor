using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class WorldrootGameplay
    {
        private static readonly string[] AuraAttributes =
        {
            nameof(Spell.HP), nameof(Spell.Mana), nameof(Spell.AC), nameof(Spell.Str), nameof(Spell.Dex),
            nameof(Spell.End), nameof(Spell.Agi), nameof(Spell.Wis), nameof(Spell.Int), nameof(Spell.Cha)
        };
        private Action<Stats> recalculateAuraStats;

        private void InstallAuraHooks()
        {
            var status = AccessTools.DeclaredMethod(typeof(Stats), "CountStatusEffects", Type.EmptyTypes);
            if (status == null) throw new MissingMethodException("CountStatusEffects");
            recalculateAuraStats = (Action<Stats>)Delegate.CreateDelegate(typeof(Action<Stats>), status);
            Patch(status, transpiler: nameof(PatchAuraStats));
            var meleeChecks = AccessTools.GetDeclaredMethods(typeof(Stats)).Where(method => method.Name == "CheckProc").ToArray();
            if (meleeChecks.Length == 0) throw new MissingMethodException("CheckProc");
            foreach (var check in meleeChecks) Patch(check, transpiler: nameof(PatchAuraProc));
            Patch(AccessTools.DeclaredMethod(typeof(Stats), "CheckSEProcsOnly", Type.EmptyTypes), transpiler: nameof(PatchAuraProc));
        }

        private static IEnumerable<CodeInstruction> PatchAuraProc(IEnumerable<CodeInstruction> instructions) =>
            PatchAuraFields(instructions, new[] { nameof(Spell.AddProcChance) }, nameof(ApplyAuraProc));

        private static IEnumerable<CodeInstruction> PatchAuraFields(IEnumerable<CodeInstruction> instructions,
            IEnumerable<string> names, string helper)
        {
            var code = instructions.ToList();
            foreach (string name in names)
            {
                var field = AccessTools.Field(typeof(Spell), name);
                if (field == null || field.FieldType != typeof(int))
                    throw new InvalidOperationException("Unexpected aura field " + name + ".");
                var reads = Enumerable.Range(0, code.Count).Where(index => code[index].LoadsField(field)).Reverse().ToArray();
                if (reads.Length == 0) throw new InvalidOperationException("Could not locate aura field " + name + ".");
                foreach (int read in reads)
                {
                    InsertAt(code, read, new CodeInstruction(OpCodes.Dup));
                    code.InsertRange(read + 2, new[] { new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Call, OwnMethod(helper)) });
                }
            }
            return code;
        }

        internal static Spell EquippedAura(Stats player)
        {
            if (player == null || player != GameData.PlayerStats) return null;
            var slot = GameData.PlayerInv?.AuraSlot;
            return slot != null && slot.MyItem != null ? slot.MyItem.Aura : null;
        }

        private static int ApplyAuraStat(Spell aura, int amount, Stats player) => amount <= 0 || !IsEquippedAura(aura, player)
            ? amount : BoostAuraStat(FusionGameplay.AuraMasteryStat(EquippedAura(player), amount, player), Bonus(player, AtlasStat.AuraPotency));

        private static int ApplyAuraProc(Spell aura, int chance, Stats player) => chance <= 0 || !IsEquippedAura(aura, player)
            ? chance : BoostAuraProc(chance, Bonus(player, AtlasStat.AuraPotency) + FusionGameplay.AuraMasteryProcPotency(EquippedAura(player), player));

        internal static bool IsEquippedAura(Spell aura, Stats player)
        {
            var equipped = EquippedAura(player);
            return aura != null && equipped != null
                && (aura == equipped || aura == equipped.StatusEffectToApply
                    || !string.IsNullOrEmpty(aura.Id) && (aura.Id == equipped.Id || aura.Id == equipped.StatusEffectToApply?.Id));
        }

        internal static int PreviewStatusStat(Spell spell, Spell effect, int amount, Stats player, int rank) =>
            IsEquippedAura(effect, player) ? ApplyAuraStat(effect, amount, player)
                : StrengthenRankedBuff(spell, amount, player, rank);

        // Same order as the game's on-hit roll: dungeon gear points, then the equipped aura's mastery and Aura Potency, then rebirths.
        internal static int RolledStatusProc(Spell effect, Stats player) => Mathf.RoundToInt(RebirthBonuses.ProcChance(
            ApplyAuraProc(effect, Mathf.RoundToInt(DungeonGearBonuses.AdjustProcChance(effect.AddProcChance, player)), player),
            RebirthBonuses.Progress(player)));

        internal static int PreviewStatusProc(Spell effect, Stats player) => Mathf.RoundToInt(
            RebirthBonuses.ProcChance(ApplyAuraProc(effect, effect.AddProcChance, player), RebirthBonuses.Progress(player)));

        // The stats an aura item gives at its current mastery level (plus Atlas Aura Potency), equipped or not.
        internal static IEnumerable<string> LevelledAuraStats(Spell aura, Stats player)
        {
            if (aura == null) yield break;
            var effect = HasBoostableAuraEffect(aura) || aura.StatusEffectToApply == null ? aura : aura.StatusEffectToApply;
            int potency = Bonus(player, AtlasStat.AuraPotency);
            foreach (var (amount, label) in new[]
            {
                (effect.HP, "HP"), (effect.Mana, "mana"), (effect.AC, "AC"), (effect.Str, "Str"), (effect.End, "End"),
                (effect.Dex, "Dex"), (effect.Agi, "Agi"), (effect.Wis, "Wis"), (effect.Int, "Int"), (effect.Cha, "Cha"),
                (effect.MR, "magic resist"), (effect.ER, "elemental resist"), (effect.PR, "poison resist"), (effect.VR, "void resist"),
                (effect.AtkRollModifier, "attack"), (effect.DamageShield, "thorns")
            })
            {
                if (amount <= 0) continue;
                int levelled = BoostAuraStat(FusionGameplay.AuraMasteryStat(aura, amount, player), potency);
                yield return levelled == amount ? $"+{amount} {label}" : $"+{levelled} {label} (base {amount})";
            }
            foreach (var (rate, label) in new[] { (effect.Haste, "haste"), (effect.percentLifesteal, "lifesteal") })
            {
                if (rate <= 0f) continue;
                float levelled = LevelledAuraRate(aura, rate, player);
                yield return levelled == rate ? $"+{rate:0.#}% {label}" : $"+{levelled:0.#}% {label} (base {rate:0.#}%)";
            }
            if (effect.AddProc != null && effect.AddProcChance > 0)
            {
                int geared = player == null ? effect.AddProcChance : Mathf.RoundToInt(DungeonGearBonuses.AdjustProcChance(effect.AddProcChance, player));
                float chance = Mathf.RoundToInt(RebirthBonuses.ProcChance(BoostAuraProc(geared,
                    potency + FusionGameplay.AuraMasteryProcPotency(aura, player)), RebirthBonuses.Progress(player)));
                chance = Mathf.Min(100f, chance * ProcChanceDisplay.StanceRate(player));
                yield return $"{ProcChanceDisplay.Format(effect.AddProcChance, chance)} chance: {effect.AddProc.SpellName}";
            }
        }

        // One aura stat at the item's current mastery plus Atlas Aura Potency.
        internal static int LevelledAuraAmount(Spell aura, int amount, Stats player) => amount <= 0 ? amount
            : BoostAuraStat(FusionGameplay.AuraMasteryStat(aura, amount, player), Bonus(player, AtlasStat.AuraPotency));

        // Haste or lifesteal at the item's current mastery plus Atlas Aura Potency, to one decimal like the game shows it.
        internal static float LevelledAuraRate(Spell aura, float amount, Stats player) => amount <= 0f ? amount
            : (float)Math.Round(FusionGameplay.AuraMasteryRate(aura, amount, player) * (1f + Bonus(player, AtlasStat.AuraPotency) / 100f), 1);

        private static float ApplyAuraRate(float amount, StatusEffect status, Stats recipient) =>
            FusionGameplay.LinkedBuff(status, out _, out _, out _) ? ApplyLinkedRate(amount, status)
            : status != null && IsEquippedAura(status.Effect, recipient) ? LevelledAuraRate(status.Effect, amount, recipient) : amount;

        internal static int BoostAuraStat(int amount, int potency) => amount <= 0 || potency <= 0 ? amount
            : amount + Math.Max(1, (int)Math.Round(amount * potency / 100.0, MidpointRounding.AwayFromZero));

        internal static int BoostAuraProc(int chance, int potency) => chance <= 0 || chance >= 100 || potency <= 0 ? chance
            : Math.Min(100, chance + Math.Max(1, (int)Math.Round(chance * potency / 100.0, MidpointRounding.AwayFromZero)));

        private static int AuraReserveMana(Stats player, int potency)
        {
            if (potency <= 0) return 0;
            var aura = ActiveEquippedAura(player);
            return aura != null && !HasBoostableAuraEffect(aura) ? Math.Max(1, potency / 5) : 0;
        }

        private static Spell ActiveEquippedAura(Stats player) =>
            player?.StatusEffects?.FirstOrDefault(status => status != null && status.Duration > 0
                && IsEquippedAura(status.Effect, player))?.Effect;

        private static bool HasBoostableAuraEffect(Spell aura) => aura.HP > 0 || aura.Mana > 0 || aura.AC > 0
            || aura.Str > 0 || aura.Dex > 0 || aura.End > 0 || aura.Agi > 0 || aura.Wis > 0 || aura.Int > 0 || aura.Cha > 0
            || aura.MR > 0 || aura.ER > 0 || aura.PR > 0 || aura.VR > 0 || aura.AtkRollModifier > 0 || aura.DamageShield > 0
            || aura.AddProc != null && aura.AddProcChance > 0 && aura.AddProcChance < 100;

        internal string CurrentAuraBonus()
        {
            var player = GameData.PlayerStats;
            int potency = Bonus(player, AtlasStat.AuraPotency);
            if (potency <= 0) return null;
            var aura = ActiveEquippedAura(player);
            if (aura == null) return null;
            var changes = new List<string>();
            void Show(int value, string name)
            {
                int bonus = BoostAuraStat(value, potency) - value;
                if (bonus > 0) changes.Add($"+{bonus} {name}");
            }
            Show(aura.HP, "HP");
            Show(aura.Mana, "mana regeneration");
            Show(aura.AC, "armor");
            Show(aura.Str, "strength");
            Show(aura.Dex, "dexterity");
            Show(aura.End, "endurance");
            Show(aura.Agi, "agility");
            Show(aura.Wis, "wisdom");
            Show(aura.Int, "intelligence");
            Show(aura.Cha, "charisma");
            Show(aura.MR, "magic resistance");
            Show(aura.ER, "elemental resistance");
            Show(aura.PR, "poison resistance");
            Show(aura.VR, "void resistance");
            Show(aura.AtkRollModifier, "attack bonus");
            Show(aura.DamageShield, "thorns");
            int proc = PreviewStatusProc(aura, player) - Mathf.RoundToInt(
                RebirthBonuses.ProcChance(aura.AddProcChance, RebirthBonuses.Progress(player)));
            if (aura.AddProc != null && proc > 0)
                changes.Add($"+{proc} percentage point{(proc == 1 ? "" : "s")} proc chance");
            int mana = AuraReserveMana(player, potency);
            if (mana > 0) changes.Add($"+{mana} maximum mana");
            return changes.Count > 0 ? $"Equipped aura · {string.Join(", ", changes)}" : null;
        }
    }
}
