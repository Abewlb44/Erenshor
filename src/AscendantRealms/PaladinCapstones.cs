using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using School = GameData.DamageType;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum CapstoneAction { Ward, Heal, Restore, Arsenal, Retaliate }
        private enum CapstonePerk
        {
            Slow, ArmorBreak, Ward, Armor, MagicResist, ElementalResist, PoisonResist,
            Heal, Mana, ExtraAlly, Duration, WardCaster, Charge, Cinder, Threat
        }

        private sealed class Capstone
        {
            internal readonly CapstoneAction Action;
            internal readonly int Power;
            internal readonly School Element;
            internal readonly bool Area;
            internal readonly (CapstonePerk Effect, int Value)[] Perks;

            internal Capstone(CapstoneAction action, int power, School element, bool area,
                params (CapstonePerk Effect, int Value)[] perks)
            {
                (Action, Power, Element, Area, Perks) = (action, power, element, area, perks);
            }
        }

        private static readonly Dictionary<PaladinArt, Capstone> PaladinCapstones = new Dictionary<PaladinArt, Capstone>
        {
            [PaladinArt.BulwarkUnbroken] = new Capstone(CapstoneAction.Ward, 14, School.Magic, false, (CapstonePerk.Armor, 12), (CapstonePerk.Duration, 2),
                (CapstonePerk.MagicResist, 12), (CapstonePerk.Ward, 5), (CapstonePerk.ExtraAlly, 1)),
            [PaladinArt.GuardiansResolve] = new Capstone(CapstoneAction.Retaliate, 850, School.Physical, false, (CapstonePerk.Armor, 14), (CapstonePerk.Slow, 18),
                (CapstonePerk.Charge, 1), (CapstonePerk.Threat, 40), (CapstonePerk.ArmorBreak, 6)),
            [PaladinArt.ShelterOfSoluna] = new Capstone(CapstoneAction.Ward, 0, School.Magic, false, (CapstonePerk.MagicResist, 10), (CapstonePerk.ElementalResist, 12),
                (CapstonePerk.WardCaster, 7), (CapstonePerk.PoisonResist, 14), (CapstonePerk.ExtraAlly, 1)),
            [PaladinArt.KeepTheCandle] = new Capstone(CapstoneAction.Heal, 1000, School.Magic, false, (CapstonePerk.Ward, 5), (CapstonePerk.PoisonResist, 12),
                (CapstonePerk.Mana, 4), (CapstonePerk.ExtraAlly, 1), (CapstonePerk.WardCaster, 6)),
            [PaladinArt.SharedSanctuary] = new Capstone(CapstoneAction.Ward, 10, School.Magic, true, (CapstonePerk.WardCaster, 5), (CapstonePerk.ExtraAlly, 1),
                (CapstonePerk.MagicResist, 12), (CapstonePerk.Heal, 4), (CapstonePerk.Duration, 4)),
            [PaladinArt.RadiantArsenal] = new Capstone(CapstoneAction.Arsenal, 1120, School.Elemental, false, (CapstonePerk.Cinder, 26), (CapstonePerk.Charge, 1),
                (CapstonePerk.ArmorBreak, 5), (CapstonePerk.Duration, 4), (CapstonePerk.Charge, 1)),
            [PaladinArt.UnbrokenPromise] = new Capstone(CapstoneAction.Ward, 11, School.Magic, false, (CapstonePerk.Armor, 14), (CapstonePerk.WardCaster, 6),
                (CapstonePerk.Duration, 3), (CapstonePerk.ElementalResist, 12), (CapstonePerk.Heal, 6)),
            [PaladinArt.EverlastingLight] = new Capstone(CapstoneAction.Restore, 0, School.Magic, true, (CapstonePerk.Duration, 2), (CapstonePerk.PoisonResist, 10),
                (CapstonePerk.ExtraAlly, 1), (CapstonePerk.Mana, 3), (CapstonePerk.Ward, 7))
        };

        private (PaladinArt Art, Character Owner, int Rank, int Charges, float Expires, float Next, int Scene, int Spent) capstoneStance;

        private static Capstone CapstoneOf(PaladinArt art) => PaladinCapstones[art];
        private static bool CapstoneAttack(PaladinArt art) =>
            CapstoneOf(art).Action is CapstoneAction.Arsenal or CapstoneAction.Retaliate;
        private static bool CapstoneWard(PaladinArt art) =>
            CapstoneOf(art).Action == CapstoneAction.Ward && CapstoneOf(art).Power > 0
            || CapstoneOf(art).Action == CapstoneAction.Retaliate
            || CapstoneBonus(art, 10, CapstonePerk.Ward) + CapstoneBonus(art, 10, CapstonePerk.WardCaster) > 0;
        private static bool CapstoneHeals(PaladinArt art) =>
            CapstoneOf(art).Action == CapstoneAction.Heal || CapstoneBonus(art, 10, CapstonePerk.Heal) > 0;
        private static int CapstoneBonus(PaladinArt art, int rank, CapstonePerk perk) =>
            CapstoneOf(art).Perks.Take(PaladinTier(rank)).Where(entry => entry.Effect == perk).Sum(entry => entry.Value);

        private static string PaladinWeaponRequirement(PaladinArt art) => art switch
        {
            PaladinArt.Verdict or PaladinArt.BladeOfConviction or PaladinArt.Daybreak or PaladinArt.RadiantArsenal
                => "a two-handed melee weapon",
            PaladinArt.IronVigil or PaladinArt.GuardiansResolve => "a one-handed melee weapon and shield",
            PaladinArt.Rampart or PaladinArt.BulwarkUnbroken => "a shield",
            _ => null
        };

        private static bool HasPaladinWeaponFor(PaladinArt art) => art switch
        {
            PaladinArt.Verdict or PaladinArt.BladeOfConviction or PaladinArt.Daybreak or PaladinArt.RadiantArsenal
                => HasPaladinTwoHander,
            PaladinArt.IronVigil or PaladinArt.GuardiansResolve => HasPaladinShield
                && PaladinPrimary is Item weapon && weapon.ThisWeaponType == Item.WeaponType.OneHandMelee && weapon.WeaponDmg > 0,
            PaladinArt.Rampart or PaladinArt.BulwarkUnbroken => HasPaladinShield,
            _ => true
        };

        private static float PaladinShieldArmor()
        {
            var shield = GameData.PlayerInv?.EquipmentSlots?.FirstOrDefault(slot => slot != null
                && EquipmentSlotType(slot) == Item.SlotType.Secondary && slot.MyItem != null && slot.MyItem.Shield);
            var item = HeroicSlots.EffectiveItem(shield);
            return item == null ? 0f : Mathf.Max(0, item.CalcAC(item.AC, shield.Quantity));
        }

        private static bool CapstoneTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            target = player.Myself;
            if (PaladinArts[(int)art].Range <= 0f) return true;
            if (!Friendly(choice, target)) return true;
            target = choice;
            return target != null && target.Alive
                && Near(player.Myself, target, PaladinRange(art, player)) && Visible(target);
        }

        private int CapstoneDamage(Stats player, PaladinArt art, int rank, float share = 1f)
        {
            var spec = CapstoneOf(art);
            float flat = MasteryBonus(MasteryPower(PaladinKey(art)), healing: false, periodic: false);
            if (spec.Element == School.Physical) flat += PhysicalSpellFlat(player, false);
            if (art == PaladinArt.RadiantArsenal) flat += .5f * PhysicalSpellFlat(player, false);
            if (art == PaladinArt.GuardiansResolve) flat += 2.2f * PaladinShieldArmor() + .6f * player.GetCurrentEnd();
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, PaladinSpell(art), periodic: false);
            float physical = spec.Element == School.Physical ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            float amount = spec.Power * Mathf.Clamp(player.Level, 1, 35) / 35f + flat;
            return Mathf.Max(1, Mathf.RoundToInt(RankedDamage(amount, rank) * share * (1f + general / 100f)
                * (1f + specific / 100f) * (1f + physical / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        private void ReleasePaladinCapstone(Stats player, Character target, PaladinArt art, int rank, int mana, int spent)
        {
            var caster = player.Myself;
            var spec = CapstoneOf(art);
            if (art == PaladinArt.KeepTheCandle) candleConvictionSpent = spent;
            if (spec.Action is CapstoneAction.Arsenal or CapstoneAction.Retaliate)
            {
                int charges = 2 + CapstoneBonus(art, rank, CapstonePerk.Charge);
                if (spent >= 2 && rank >= (art == PaladinArt.GuardiansResolve ? 4 : 6)) charges++;
                capstoneStance = (art, caster, rank, charges, Time.time + ExtendBuff(CapstoneDuration(art, rank)),
                    0f, UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle, spent);
                if (spec.Action == CapstoneAction.Arsenal)
                {
                    KeystoneVisuals.Ring(caster.transform.position, 2.2f, PaladinGold);
                    return;
                }
            }

            int limit = (spec.Area ? 2 : 1) + CapstoneBonus(art, rank, CapstonePerk.ExtraAlly);
            var allies = Allies(caster).Append(target).Distinct()
                .Where(ally => ally != null && ally.Alive && ally.MyStats != null && Near(ally, target, 8f)
                    && (ally == target || Visible(ally)))
                .OrderBy(ally => art != PaladinArt.SharedSanctuary && ally == target ? -1f
                    : (float)ally.MyStats.CurrentHP / ally.MyStats.CurrentMaxHP).Take(limit).ToArray();
            string key = PaladinKey(art), name = PaladinArtName(art);
            if (art == PaladinArt.EverlastingLight) ScheduleEverlastingLight(player, target, allies, rank);
            float duration = CapstoneDuration(art, rank);
            bool used = false;
            foreach (var ally in allies)
            {
                KeystoneVisuals.RecipientBloom(ally.transform);
                int ward = CapstoneWardPercent(art, rank);
                float convictionWard = art == PaladinArt.GuardiansResolve ? 1f + .12f * spent : 1f;
                if (art == PaladinArt.SharedSanctuary && ally.MyStats.CurrentHP * 2L <= ally.MyStats.CurrentMaxHP)
                    convictionWard *= 1.30f;
                if (ward > 0) Ward(ally, Mathf.RoundToInt(Pct(ally.MyStats.CurrentMaxHP, ward) * CapstoneWardScale(rank) * convictionWard),
                    duration, defenseKey: key, spellName: name);

                int armor = CapstoneBonus(art, rank, CapstonePerk.Armor);
                if (armor > 0) FortifyRank(ally, 0, duration, armor, defenseKey: key, armorMasteryKey: key);
                int magic = CapstoneBonus(art, rank, CapstonePerk.MagicResist) + (art == PaladinArt.ShelterOfSoluna ? 18 : 0);
                int elemental = CapstoneBonus(art, rank, CapstonePerk.ElementalResist) + (art == PaladinArt.ShelterOfSoluna ? 12 : 0);
                int poison = CapstoneBonus(art, rank, CapstonePerk.PoisonResist);
                if (magic + elemental + poison > 0) GrantRankResists(ally, magic, elemental, poison, duration, name);

                if (spec.Action == CapstoneAction.Heal || CapstoneBonus(art, rank, CapstonePerk.Heal) > 0)
                {
                    int amount = CapstoneHealing(player, ally, art, rank);
                    if (art == PaladinArt.KeepTheCandle) amount = Scale(amount, 8 * spent);
                    if (ExpansionHeal(ally, art, amount))
                    {
                        used = true;
                        if (ally == target && art == PaladinArt.KeepTheCandle)
                            ScheduleConvictionHeal(player, ally, spent, rank);
                    }
                }

                int manaPercent = CapstoneBonus(art, rank, CapstonePerk.Mana) + (spec.Action == CapstoneAction.Restore ? spec.Power : 0);
                if (manaPercent > 0)
                {
                    int recovered = Math.Min(Pct(ally.MyStats.GetCurrentMaxMana(), manaPercent), 35 + 9 * player.Level + 9 * rank);
                    if (ally == caster) recovered = Math.Min(recovered, Pct(mana, 60));
                    used |= RestoreMana(ally.MyStats, recovered, name) > 0;
                }
            }
            if (art == PaladinArt.UnbrokenPromise && paladinSeal.Art == PaladinArt.SealOfDawn && paladinSeal.Expires > Time.time
                && paladinSeal.Scene == caster.gameObject.scene.handle && OwnPaladinArt(PaladinArt.SealOfDawn))
            {
                paladinSeal.Charges = Math.Min(PaladinSealCharges(paladinSeal.Rank), paladinSeal.Charges + (rank >= 6 ? 2 : 1));
                paladinSeal.Expires = Mathf.Max(paladinSeal.Expires, Time.time + 8f);
            }
            GrantCapstoneCasterWard(player, art, rank);
            if (used) AddMasteryExperience(caster, key);
            PlayKeystoneAccent(Technique.Grove, target.transform.position, charge: false);
        }

        private static float CapstoneDuration(PaladinArt art, int rank) =>
            (art == PaladinArt.ShelterOfSoluna ? 12f : 8f) + CapstoneBonus(art, rank, CapstonePerk.Duration);

        private void ScheduleEverlastingLight(Stats player, Character anchor, Character[] allies, int rank)
        {
            const PaladinArt art = PaladinArt.EverlastingLight;
            string key = PaladinKey(art);
            float interval = rank >= 2 ? 1.6f : 2f;
            int heal = SpellHealingValue(11 * Mathf.Clamp(player.Level, 1, 35), MasteryPower(key), rank, player, true);
            for (int pulse = 0; pulse < 3; pulse++)
                Schedule(player, .25f + interval * pulse, () =>
                {
                    if (!player.Myself.Alive || !OwnPaladinArt(art)) return;
                    bool restored = false;
                    foreach (var ally in allies.Where(ally => ally != null && ally.Alive && Near(ally, anchor, 8f)))
                        restored |= ExpansionHeal(ally, art, heal, periodic: true);
                    if (restored) AddMasteryExperience(player.Myself, key);
                });
        }
        private static float CapstoneWardScale(int rank) => 1f + .025f * rank;

        private static int CapstoneWardPercent(PaladinArt art, int rank) =>
            CapstoneBonus(art, rank, CapstonePerk.Ward) + (CapstoneOf(art).Action switch
            {
                CapstoneAction.Ward => CapstoneOf(art).Power,
                CapstoneAction.Retaliate => 9,
                _ => 0
            });

        private int CapstoneHealing(Stats player, Character ally, PaladinArt art, int rank)
            => SpellHealingValue(CapstoneHealBase(player, ally, art, rank), MasteryPower(PaladinKey(art)), rank, player, false);

        private static int CapstoneHealBase(Stats player, Character ally, PaladinArt art, int rank)
        {
            var spec = CapstoneOf(art);
            int heal = spec.Action == CapstoneAction.Heal ? spec.Power * Mathf.Clamp(player.Level, 1, 35) / 35
                + Mathf.Max(0, player.GetCurrentWis()) / 2 : 0;
            heal += Math.Min(Pct(ally.MyStats.CurrentMaxHP, CapstoneBonus(art, rank, CapstonePerk.Heal)), 20 * player.Level);
            return heal;
        }

        private void GrantCapstoneCasterWard(Stats player, PaladinArt art, int rank)
        {
            int ward = CapstoneBonus(art, rank, CapstonePerk.WardCaster);
            if (ward > 0) Ward(player.Myself, Pct(player.CurrentMaxHP, ward), 6f,
                defenseKey: PaladinKey(art), spellName: PaladinArtName(art));
        }

        private void CapstoneSplash(Stats player, Character origin, PaladinArt art, int amount, int targets, School? school = null)
        {
            var nearby = TierEnemies(player.Myself, origin.transform.position, origin, targets, 5f).ToArray();
            if (nearby.Length == 0) return;
            KeystoneVisuals.Wave(origin.transform.position, 5f, PaladinGold, .09f, .55f);
            foreach (var foe in nearby) ExpansionHit(player, foe, art, Math.Max(1, amount), award: false, school: school);
        }

        private void ApplyCapstoneEnemyPerks(Stats player, Character target, PaladinArt art, int rank, int dealt)
        {
            if (!PaladinTargetSurvives(target)) return;
            int slow = CapstoneBonus(art, rank, CapstonePerk.Slow);
            if (slow > 0) ApplyShortSlow(target, slow, 4f);
            int armor = CapstoneBonus(art, rank, CapstonePerk.ArmorBreak);
            if (armor > 0) ArmorCrack(target, armor, 6f);
            int threat = CapstoneBonus(art, rank, CapstonePerk.Threat);
            if (threat > 0) target.MyNPC?.ManageAggro(Pct(dealt, threat), player.Myself);
        }

        private void TriggerCapstoneStance(Character owner, Character enemy, bool retaliating)
        {
            var stance = capstoneStance;
            if (stance.Charges <= 0 || stance.Owner != owner || !owner.Alive || stance.Expires <= Time.time
                || stance.Next > Time.time || stance.Scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle
                || retaliating != (stance.Art == PaladinArt.GuardiansResolve) || !OwnPaladinArt(stance.Art)
                || !HasPaladinWeaponFor(stance.Art) || !CanOpenAgainst(enemy, owner) || !Near(owner, enemy, 6f)) return;
            capstoneStance.Charges--;
            capstoneStance.Next = Time.time + 1.3f;
            int amount = CapstoneDamage(owner.MyStats, stance.Art, stance.Rank);
            if (!retaliating) amount = Scale(amount, ConvictionDamagePercent(stance.Art, stance.Spent));
            int dealt = ExpansionHit(owner.MyStats, enemy, stance.Art, amount);
            if (dealt <= 0) return;
            ApplyCapstoneEnemyPerks(owner.MyStats, enemy, stance.Art, stance.Rank, dealt);
            if (retaliating && stance.Spent == 3 && stance.Rank >= 10 && enemy.Alive) MarkTierExposure(enemy, 8);
            int cinder = CapstoneBonus(stance.Art, stance.Rank, CapstonePerk.Cinder);
            if (cinder > 0)
                CapstoneSplash(owner.MyStats, enemy, stance.Art, Pct(dealt, cinder), stance.Spent == 3 && stance.Rank >= 10 && stance.Charges == 1 ? 2 : 1);
        }

        private string CapstoneDescription(PaladinArt art, int rank, Stats player)
        {
            var spec = CapstoneOf(art);
            int allies = (spec.Area ? 2 : 1) + CapstoneBonus(art, rank, CapstonePerk.ExtraAlly);
            int charges = 2 + CapstoneBonus(art, rank, CapstonePerk.Charge);
            float duration = ExtendBuff(CapstoneDuration(art, rank));
            string requirement = PaladinWeaponRequirement(art);
            string effect = spec.Action switch
            {
                _ when art == PaladinArt.EverlastingLight => $"Heal up to {allies} allies near the chosen target for "
                    + $"{SpellHealingValue(11 * Mathf.Clamp(player.Level, 1, 35), MasteryPower(PaladinKey(art)), rank, player, true):N0} HP per pulse before criticals. Pulses three times.",
                _ when art == PaladinArt.ShelterOfSoluna => $"Shelter up to {allies} allies for {duration:0.##}s, granting +{18 + CapstoneBonus(art, rank, CapstonePerk.MagicResist)} Magic and +{12 + CapstoneBonus(art, rank, CapstonePerk.ElementalResist)} Elemental resistance before buff potency.",
                CapstoneAction.Ward => $"Ward up to {allies} allies for {CapstoneWardPercent(art, rank) * CapstoneWardScale(rank):0.##}% maximum HP for {duration:0.##}s before buff potency and mastery.",
                CapstoneAction.Heal => $"Heal up to {allies} allies for {CapstoneHealing(player, player.Myself, art, rank):N0} HP each before criticals.",
                CapstoneAction.Restore => $"Restore up to {spec.Power + CapstoneBonus(art, rank, CapstonePerk.Mana)}% maximum mana to up to {allies} allies. Level and fusion rank limit the restore. Self-casts return at most 60% of the mana cost.",
                CapstoneAction.Arsenal => $"Empower up to {charges} landed melee swings on surviving enemies for {duration:0.##}s. Each charge adds {CapstoneDamage(player, art, rank):N0} fire damage before resists. Charges can trigger once every 1.3s.",
                _ => $"Ward yourself for {CapstoneWardPercent(art, rank) * CapstoneWardScale(rank):0.##}% maximum HP for {duration:0.##}s before buff potency and mastery. Up to {charges} attackers that damage you in melee take {CapstoneDamage(player, art, rank):N0} physical damage in return, once every 1.3s."
            };
            if (art == PaladinArt.SharedSanctuary) effect += " Prioritizes the lowest-health allies. Allies at or below half health receive 30% more absorption.";
            if (art == PaladinArt.UnbrokenPromise) effect += $" Replenishes up to {(rank >= 6 ? 2 : 1)} charges of your active Seal of the Dawn and leaves at least 8s on its timer.";
            if (requirement != null) effect = $"Requires {requirement}.\n{effect}";
            var perks = CapstoneMilestones(art).Take(PaladinTier(rank)).ToArray();
            return perks.Length == 0 ? effect : effect + "\n\n" + string.Join("\n", perks);
        }

        private static string[] CapstoneMilestones(PaladinArt art) =>
            CapstoneOf(art).Perks.Select(perk => perk.Effect switch
            {
                CapstonePerk.Slow => $"Slow the struck enemy by {perk.Value}% for 4s.",
                CapstonePerk.ArmorBreak => $"Reduce enemy armor by {perk.Value}% for 6s.",
                CapstonePerk.Ward => $"Add a ward for {perk.Value}% maximum HP for the spell’s duration before scaling.",
                CapstonePerk.Armor => $"Add {perk.Value} flat AC for the spell’s duration before buffs and mastery.",
                CapstonePerk.MagicResist => $"Add {perk.Value} Magic resistance for the spell’s duration.",
                CapstonePerk.ElementalResist => $"Add {perk.Value} Elemental resistance for the spell’s duration.",
                CapstonePerk.PoisonResist => $"Add {perk.Value} Poison resistance for the spell’s duration.",
                CapstonePerk.Heal => $"Also heal for {perk.Value}% of the recipient’s maximum HP, limited by caster level before modifiers.",
                CapstonePerk.Mana => $"Add up to {perk.Value}% maximum mana restoration, subject to the level and mana limits.",
                CapstonePerk.ExtraAlly => "Reach one more nearby ally, prioritizing lower health.",
                CapstonePerk.Duration when art == PaladinArt.EverlastingLight => "The healing pulses are 1.6s apart.",
                CapstonePerk.Duration when art == PaladinArt.UnbrokenPromise => $"Extend the ward by {perk.Value}s and replenish up to two Seal of the Dawn charges.",
                CapstonePerk.Duration => $"Extend the effect by {perk.Value}s.",
                CapstonePerk.WardCaster => $"Ward yourself for {perk.Value}% maximum HP for 6s.",
                CapstonePerk.Charge => "Gain one more charge.",
                CapstonePerk.Cinder => $"Scatter {perk.Value}% of landed fire damage to one nearby engaged enemy.",
                _ => $"Generate additional threat equal to {perk.Value}% of the landed damage."
            }).ToArray();
    }
}
