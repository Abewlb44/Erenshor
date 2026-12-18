using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Stat bonuses for everyone (you, group members and pets) standing inside a Paladin aura's area:
    //   Aura of Dawn          -> more Holy, Fire (elemental) and Physical damage, and spell critical chance.
    //   Silver Vigil          -> more healing, spell haste, attack haste and attack bonus.
    //   Banner of Conviction  -> auto-attack critical chance, critical damage and Resonance.
    // Each value rises with the aura's tier and is multiplied by its mastery (current level plus the permanent bank),
    // like the aura's other effects.
    internal sealed partial class FusionGameplay
    {
        internal enum AuraStat { Damage, SpellCrit, Healing, CastHaste, AttackHaste, AttackBonus, CritChance, CritDamage, Resonance }

        private static float AuraStatBase(AuraStat stat, int tier) => stat switch
        {
            // Base values at tiers 1–5, before the aura's mastery multiplier.
            AuraStat.Damage => 9f + 2f * tier,         // 11–19%
            AuraStat.SpellCrit => 3f + .75f * tier,    // 3.75–6.75%
            AuraStat.Healing => 9f + 2f * tier,        // 11–19%
            AuraStat.CastHaste => 7f + 1.5f * tier,    // 8.5–14.5%
            AuraStat.AttackHaste => 7f + 1.5f * tier,  // 8.5–14.5%
            AuraStat.AttackBonus => 3f + 1.5f * tier,  // +4.5–10.5
            AuraStat.CritChance => 4f + .75f * tier,   // 4.75–7.75% (melee, bow and wand auto-attacks)
            AuraStat.CritDamage => 18f + 4f * tier,    // 22–38%
            _ => 1.5f + .75f * tier                    // Resonance +2.25–5.25
        };

        private static PaladinArt AuraStatArt(AuraStat stat) => stat switch
        {
            AuraStat.Damage or AuraStat.SpellCrit => DawnAuraArt,
            AuraStat.Healing or AuraStat.CastHaste or AuraStat.AttackHaste or AuraStat.AttackBonus => VigilAuraArt,
            _ => BannerArt
        };

        private float AuraStatValue(AuraStat stat, int tier) => AuraStatBase(stat, tier) * AuraScale(AuraStatArt(stat));

        // The bonus a character gets right now: zero unless it is friendly to you and inside the matching aura.
        internal static float AuraStatFor(Stats stats, AuraStat stat)
        {
            var game = active;
            var member = stats?.Myself;
            // A co-op player's stand-in: their own game applies the bonus (from the aura marker below), never this one.
            if (game == null || member == null || CoopRoster.IsRemote(member)) return 0f;
            float linked = LinkedAuraStat(stats, stat); // an aura shared by a co-op Paladin
            if (game.paladinAuras.Count == 0) return linked;
            var art = AuraStatArt(stat);
            if (!game.AuraActive(art, out int tier)) return linked;
            var caster = GameData.PlayerStats?.Myself;
            if (caster == null || !caster.Alive || !game.InAura(art, caster, member) || !Friendly(member, caster)) return linked;
            return Mathf.Max(linked, game.AuraStatValue(stat, tier));
        }

        internal static int AuraStatPoints(Stats stats, AuraStat stat) => Mathf.RoundToInt(AuraStatFor(stats, stat));

        private string AuraStatText(PaladinArt art, int tier)
        {
            string V(AuraStat stat, string format = "0.#") => AuraStatValue(stat, tier).ToString(format);
            return art switch
            {
                DawnAuraArt => $"\nAllies inside deal +{V(AuraStat.Damage)}% Holy, Fire and Physical damage (Fire counts all elemental damage) "
                    + $"and gain +{V(AuraStat.SpellCrit)}% spell critical chance.",
                VigilAuraArt => $"\nAllies inside gain +{V(AuraStat.Healing)}% healing, +{V(AuraStat.CastHaste)}% spell haste, "
                    + $"+{V(AuraStat.AttackHaste)}% attack haste and +{V(AuraStat.AttackBonus, "0")} attack bonus.",
                _ => $"\nAllies inside gain +{V(AuraStat.CritChance)}% auto-attack critical chance (melee, bow and wand), +{V(AuraStat.CritDamage, "0")}% critical damage "
                    + $"and +{V(AuraStat.Resonance, "0")} Resonance."
            };
        }

        // Short line for the buff-bar hover.
        private string AuraStatSummary(PaladinArt art, int tier)
        {
            string V(AuraStat stat, string format = "0.#") => AuraStatValue(stat, tier).ToString(format);
            return art switch
            {
                DawnAuraArt => $"+{V(AuraStat.Damage)}% Holy/Fire/Physical damage, +{V(AuraStat.SpellCrit)}% spell crit",
                VigilAuraArt => $"+{V(AuraStat.Healing)}% healing, +{V(AuraStat.CastHaste)}% spell haste, +{V(AuraStat.AttackHaste)}% attack haste, +{V(AuraStat.AttackBonus, "0")} attack",
                _ => $"+{V(AuraStat.CritChance)}% crit chance, +{V(AuraStat.CritDamage, "0")}% crit damage, +{V(AuraStat.Resonance, "0")} Resonance"
            };
        }

        // Aura of Dawn: scales every Holy (magic), Fire (elemental) and Physical hit dealt by a friendly attacker inside it.
        private static void BoostAuraDamage(Character __instance, ref int __0, GameData.DamageType __2, Character __3)
        {
            var game = active;
            // Keystone and other mod hits arrive here too (flagged as added damage); only Dawn's own Holy share is skipped.
            if (game == null || __0 <= 0 || __3 == null || game.dawnShareHit || game.paladinAuras.Count == 0) return;
            if (__2 != GameData.DamageType.Physical && __2 != GameData.DamageType.Magic && __2 != GameData.DamageType.Elemental) return;
            var caster = GameData.PlayerStats?.Myself;
            if (caster == null || Friendly(__instance, caster)) return;
            float percent = AuraStatFor(__3.MyStats, AuraStat.Damage);
            if (percent > 0f) __0 = Mathf.RoundToInt(__0 * (1f + percent / 100f));
        }

        // Stats that are read when stats are recalculated (attack bonus, Resonance, attack haste) need a refresh as
        // allies walk in and out of the area and when an aura starts or ends.
        private bool dawnShareHit;
        private float nextAuraStatRefresh;
        private bool auraStatsDirty;

        private void RefreshAuraStats(Character caster)
        {
            nextAuraStatRefresh = Time.time + 1f;
            auraStatsDirty = false;
            if (caster == null) return;
            ShareAurasWithCoop(caster);
            foreach (var ally in Allies(caster).Append(caster).Distinct())
            {
                if (ally == null || ally.MyStats == null) continue;
                recalculateStatusEffects?.Invoke(ally.MyStats);
                ally.MyStats.CalcStats();
            }
        }
    }
}
