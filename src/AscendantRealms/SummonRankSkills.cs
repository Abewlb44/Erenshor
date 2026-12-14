using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum SummonRole { Guardian, Hunter, Venom, Ember, Frost, Storm }
        private readonly Dictionary<Character, float> summonRankSkillReady = new Dictionary<Character, float>();

        private static SummonRole RankSummonRole(Spell spell, bool guardian)
        {
            if (spell == null) return guardian ? SummonRole.Guardian : SummonRole.Storm;
            string name = spell.SpellName;
            if (HasTierName(name, "fawn", "venom", "spider", "serpent", "plague")) return SummonRole.Venom;
            if (HasTierName(name, "flame", "ember", "fire", "phoenix")) return SummonRole.Ember;
            if (HasTierName(name, "frost", "ice", "winter")) return SummonRole.Frost;
            if (HasTierName(name, "storm", "thunder", "lightning", "sprite")) return SummonRole.Storm;
            return HasTierName(name, "brute", "golem", "sentinel", "guard", "earth", "stone")
                ? SummonRole.Guardian : SummonRole.Hunter;
        }

        private static (string AtFour, string AtTen) DescribeSummonSkills(SummonRole role, string key)
        {
            switch (role)
            {
                case SummonRole.Guardian: return ($"Barkguard grants the companion +{ArmorBuffPreview(DefensiveRankArmor(6, 14), key)} AC for 10s after a landed attack.",
                    "Rootguard also wards the owner for 3% maximum health for 10s if within 12m.");
                case SummonRole.Venom: return ("Toxic Bite adds poison damage after 2s.",
                    "Venom Trail releases a weaker poison hit on another engaged enemy nearby.");
                case SummonRole.Ember: return ("Kindling Strike adds a delayed elemental burn.",
                    "Ember Burst sends a weaker ember to another engaged enemy nearby.");
                case SummonRole.Frost: return ("Rime Claw slows the enemy by 12% for 4s.",
                    "Flash Freeze can stun an already chilled enemy for 0.75s and reduce its armor by 8% until thawed.");
                case SummonRole.Storm: return ("Static Needle strikes the target for extra elemental damage.",
                    "Static Lock attempts to interrupt an eligible cast. If none is interrupted, slow the target by 10% for 4s.");
                default: return ("Raking Claw opens a short physical bleed.",
                    "Hamstringing Pounce also slows the enemy by 12% and cracks armor by 4% for 4s.");
            }
        }

        private void ObserveSummonRankSkill(Stats player, Character pet, Character enemy, int dealt)
        {
            if (player == null || pet == null || pet.Master != player.Myself || dealt <= 0
                || !Engaged(enemy, player.Myself) || !Visible(enemy)) return;
            var summon = GroveState(pet);
            bool grove = summon != null;
            var native = grove ? null : CompanionFusion(pet.MyStats);
            bool guardian = summon?.Guardian == true;
            int rank = grove ? summon.Rank : native?.Rank ?? 0;
            if (rank < 4 || !(grove ? OwnAbility(18, guardian ? 18 : 19) : HasSpellTierNode(native.Spell))
                || summonRankSkillReady.TryGetValue(pet, out float ready) && Time.time < ready) return;
            foreach (var previous in summonRankSkillReady.Keys.Where(previous => previous == null || !CurrentCompanion(previous, player.Myself)).ToArray())
                summonRankSkillReady.Remove(previous);
            summonRankSkillReady[pet] = Time.time + 14f;

            var role = RankSummonRole(native?.Spell, guardian);
            int cap = 4 + player.Level / 2;
            if (grove) cap = Mathf.RoundToInt(cap * SummonKeystoneDamageMultiplier(guardian));
            int power = Math.Max(1, Math.Min(cap, Pct(dealt, 20)));
            bool capstone = rank >= 10;
            switch (role)
            {
                case SummonRole.Guardian:
                    FortifyRank(pet, 0, 10f, DefensiveRankArmor(6, 14), armorMasteryKey: CompanionMasteryKey(pet));
                    if (capstone && Near(player.Myself, pet, 12f)) GrantTierWard(player.Myself, 3, 10f);
                    break;
                case SummonRole.Frost:
                    if (!capstone || !IsChilled(enemy) || !TryRankFreeze(player.Myself, enemy))
                    {
                        ObserveColdHit(enemy);
                        ApplyShortSlow(enemy, 12, 4f);
                    }
                    break;
                case SummonRole.Storm:
                    Hit(pet, enemy, power, type: GameData.DamageType.Elemental, spellName: "Static Needle", masteryScaled: false);
                    if (capstone && enemy.Alive && !TryTierInterrupt(player.Myself, enemy)) ApplyShortSlow(enemy, 10, 4f);
                    break;
                default:
                    bool poison = role == SummonRole.Venom;
                    bool ember = role == SummonRole.Ember;
                    var type = poison ? GameData.DamageType.Poison : ember ? GameData.DamageType.Elemental : GameData.DamageType.Physical;
                    string name = poison ? "Toxic Bite" : ember ? "Kindling Strike" : "Raking Claw";
                    var center = enemy.transform.position;
                    Schedule(player, 2f, () =>
                    {
                        if (!CurrentCompanion(pet, player.Myself)
                            || !(grove ? OwnAbility(18, guardian ? 18 : 19) : HasSpellTierNode(native.Spell))) return;
                        if (Near(enemy, pet, 18f))
                            Hit(pet, enemy, power, type: type, spellName: name, periodic: true, masteryScaled: false);
                        if (!capstone) return;
                        if (poison || ember)
                        {
                            var other = TierEnemies(player.Myself, center, enemy, 1).FirstOrDefault();
                            if (other != null) Hit(pet, other, Pct(power, 50), type: type,
                                spellName: poison ? "Venom Trail" : "Ember Burst", periodic: true, masteryScaled: false);
                        }
                        else if (Engaged(enemy, player.Myself) && Near(enemy, pet, 8f))
                        {
                            ApplyShortSlow(enemy, 12, 4f);
                            ArmorCrack(enemy, 4, 4f);
                        }
                    });
                    break;
            }
        }
    }
}
