using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float AncientShellBurstRadius = 6f;
        private const int AncientShellBurstPercent = 125;
        private const string AncientShellBurstName = "Ancient Shell shatter";
        private static readonly AccessTools.FieldRef<ItemIcon, Item.SlotType> EquipmentSlotType =
            AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
        private static readonly AccessTools.FieldRef<Stats, int> WeaponDamageModifier =
            AccessTools.FieldRefAccess<Stats, int>("WeaponDmgMod");

        private static float PhysicalSpellFlat(Stats caster, bool periodic)
        {
            if (IsPaladin(caster)) return PaladinWeaponDamageContribution(caster) * (periodic ? .2f : .6f);
            var inventory = GameData.PlayerInv;
            var primary = inventory?.EquipmentSlots.FirstOrDefault(slot =>
                slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary);
            float weaponDamage = 0f;
            if (HeroicSlots.EffectiveItem(primary) is Item weapon && weapon != inventory.Empty && !weapon.IsWand && !weapon.Shield && weapon.WeaponDmg > 0)
                weaponDamage = Math.Max(0f, weapon.CalcDmg(weapon.WeaponDmg, primary.Quantity) + WeaponDamageModifier(caster)
                    + EquipmentEnchantments.Bonus(caster, EquipmentEnchantments.Kind.Striking));

            float flat = .6f * Math.Max(0, caster.GetCurrentStr()) + 1.5f * weaponDamage;
            return periodic ? flat / 3f : flat;
        }

        // Use the ordinary full-strength, non-critical swing before enemy armor and dodge.
        // The spell applies its own physical multipliers and mitigation after adding this contribution.
        private static float PaladinWeaponDamageContribution(Stats caster)
        {
            var primary = caster.MyInv?.MH;
            if (HeroicSlots.EffectiveItem(primary) is not Item weapon || weapon.WeaponDmg <= 0
                || weapon.ThisWeaponType is not (Item.WeaponType.OneHandMelee or Item.WeaponType.TwoHandMelee)) return 0f;
            float weaponDamage = weapon.CalcDmg(weapon.WeaponDmg, primary.Quantity) + WeaponDamageModifier(caster);
            float strength = caster.GetCurrentStr() * caster.StrScaleMod / 100f;
            if (weapon.ThisWeaponType == Item.WeaponType.TwoHandMelee) strength *= 1.2f;
            float dexterity = caster.GetCurrentDex() * caster.DexScaleMod / 200f;
            float stance = (caster.CombatStance ?? GameData.SkillDatabase?.NormalStance)?.DamageMod ?? 1f;
            float swing = (1f + .4f * (weaponDamage - 1f)) * (strength + dexterity + .25f * caster.Level) * stance
                * MeleeShare(caster, weapon.ThisWeaponType == Item.WeaponType.TwoHandMelee);
            return Math.Max(0f, swing + EquipmentEnchantments.Bonus(caster, EquipmentEnchantments.Kind.Striking));
        }

        // Strength and Dexterity multiply weapon damage in a swing, and tiered gear brings hundreds of both. Each counts in full
        // up to SwingFullValue, about what vanilla gear reaches, and by its square root above it: more always helps, but less.
        internal const float SwingFullValue = 200f;

        private static float SwingValue(float attribute) => attribute <= SwingFullValue ? attribute : Mathf.Sqrt(attribute * SwingFullValue);

        private static float SwingShare(Stats stats, float strengthWeight, float dexterityWeight)
        {
            if (stats == null || !FusionTestSession.IsActive(stats)) return 1f;
            float strength = Mathf.Max(0, stats.GetCurrentStr()), dexterity = Mathf.Max(0, stats.GetCurrentDex());
            if (strength <= SwingFullValue && dexterity <= SwingFullValue) return 1f;
            strengthWeight *= stats.StrScaleMod / 100f;
            dexterityWeight *= stats.DexScaleMod / 100f;
            float level = .25f * stats.Level, whole = strength * strengthWeight + dexterity * dexterityWeight + level;
            return whole <= 0f ? 1f : (SwingValue(strength) * strengthWeight + SwingValue(dexterity) * dexterityWeight + level) / whole;
        }

        private static float MeleeShare(Stats stats, bool twoHanded) => SwingShare(stats, twoHanded ? 1.2f : 1f, .5f);
        private static float BowShare(Stats stats) => SwingShare(stats, 1.5f, .4f);

        private static void EaseMeleeSwing(Stats __instance, ref int __result) => __result = Eased(__result,
            MeleeShare(__instance, __instance != null && __instance.MyInv != null && __instance.MyInv.TwoHandPrimary));
        private static void EaseBowShot(Stats __instance, ref int __result) => __result = Eased(__result, BowShare(__instance));
        private static int Eased(int swing, float share) => swing <= 0 ? swing : Math.Max(1, Mathf.RoundToInt(swing * share));

        // The damage per second an item's tooltip promises.
        private static void EaseMeleeTooltip(ref float __result) => __result = (float)Math.Round(__result * MeleeShare(GameData.PlayerStats, false), 2);
        private static void EaseBowTooltip(ref float __result) => __result = (float)Math.Round(__result * BowShare(GameData.PlayerStats), 2);

        private int AncientShellBurstDamage(Stats caster, int wardCapacity) =>
            Mathf.RoundToInt((wardCapacity * (AncientShellBurstPercent / 100f) + PhysicalSpellFlat(caster, periodic: false))
                * (1f + WorldrootGameplay.PhysicalDamagePercent(caster) / 100f)
                * (1f + KeystoneSpellDamageBonus(6, 19, caster, periodic: false) / 100f)
                * (1f + RebirthBonuses.DamagePercent(caster) / 100f));

        private void ScheduleAncientShellBurst(Stats player, Character recipient, int wardCapacity, int rank)
        {
            var center = recipient.transform.position;
            int amount = AncientShellBurstDamage(player, wardCapacity);
            Schedule(player, 0f, () =>
            {
                var caster = player.Myself;
                if (caster == null || !caster.Alive || recipient == null || !recipient.Alive) return;
                var targets = EnemiesNear(caster, center, AncientShellBurstRadius).ToArray();
                KeystoneVisuals.Wave(center, AncientShellBurstRadius, new Color(.93f, .75f, .39f), .09f, .45f);
                PlayKeystoneAccent(Technique.Quake, center, charge: false);
                foreach (var target in targets)
                    Hit(caster, target, amount, canOpen: true, type: GameData.DamageType.Physical, spellName: AncientShellBurstName,
                        masteryScaled: false);
            }, (6, 19, rank));
        }
    }
}
