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
