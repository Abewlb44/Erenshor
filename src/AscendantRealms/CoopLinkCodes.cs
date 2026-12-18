using System;
using UnityEngine;

namespace AscendantRealms
{
    // The number ErenshorCoop sends with every status effect (its "damage bonus") carries this mod's bonuses to a
    // co-op player's game. Kept free of game state so it can be checked outside the game.
    //   Aura marker:  T,SSSSS    -> aura tier T, mastery scale SSSSS / 1000 (1.155 = +15.5%)
    //   Spell buff:   7,PPP,DDD  -> +PPP% stats, +DDD% duration
    //   Aura item:    8,PPP,RRR  -> +PPP% stats, +RRR% haste and lifesteal
    internal static class CoopLinkCodes
    {
        internal const string AuraLinkPrefix = "ascendant_aura_link_";
        internal const int AuraTierUnit = 100000, BuffCode = 7000000, AuraItemCode = 8000000;
        private const int MaxPercent = 999;

        internal static int Aura(int tier, float scale) =>
            Mathf.Clamp(tier, 0, 20) * AuraTierUnit + Mathf.Clamp(Mathf.RoundToInt(scale * 1000f), 0, AuraTierUnit - 1);

        internal static bool TryAura(float code, out int tier, out float scale)
        {
            int value = Mathf.RoundToInt(code);
            tier = value / AuraTierUnit;
            scale = value % AuraTierUnit / 1000f;
            return value > 0 && value < BuffCode && tier > 0 && scale > 0f;
        }

        internal static int Buff(float statPercent, float durationPercent) => Pack(BuffCode, statPercent, durationPercent);
        internal static int AuraItem(float statPercent, float ratePercent) => Pack(AuraItemCode, statPercent, ratePercent);

        private static int Pack(int kind, float stats, float extra)
        {
            int s = Mathf.Clamp(Mathf.RoundToInt(stats), 0, MaxPercent), e = Mathf.Clamp(Mathf.RoundToInt(extra), 0, MaxPercent);
            return s == 0 && e == 0 ? 0 : kind + s * 1000 + e;
        }

        // A buff tagged by another player's game. castByYou: never read your own tag back (you already applied it).
        internal static bool TryBuff(float code, bool castByYou, out bool auraItem, out int stats, out int extra)
        {
            auraItem = false; stats = extra = 0;
            if (castByYou || code < BuffCode || code >= AuraItemCode + 1000000) return false;
            int value = Mathf.RoundToInt(code);
            auraItem = value >= AuraItemCode;
            value -= auraItem ? AuraItemCode : BuffCode;
            stats = value / 1000;
            extra = value % 1000;
            return true;
        }

        // Only plain stat buffs may carry a tag: the game reads the number as a damage, healing or (bard songs) duration bonus.
        internal static bool Taggable(Spell spell) => spell != null && !spell.BardSong && spell.TargetDamage <= 0
            && spell.TargetHealing <= 0 && spell.DamageShield <= 0 && spell.AddProc == null
            && (spell.Id == null || !spell.Id.StartsWith(AuraLinkPrefix, StringComparison.Ordinal));

        internal static int Stat(int amount, int percent) => amount <= 0 || percent <= 0 ? amount
            : amount + Mathf.RoundToInt(amount * percent / 100f);

        internal static float Rate(float amount, int percent) => amount <= 0f || percent <= 0 ? amount
            : (float)Math.Round(amount * (1f + percent / 100f), 1);

        // Extends a just-applied buff once, from the spell's own length; a refresh gets the same extended length.
        internal static float Duration(float duration, int spellTicks, int percent) =>
            percent <= 0 || duration > Mathf.Max(1, spellTicks) + .01f ? duration : Mathf.Round(duration * (1f + percent / 100f));
    }

    // The base stat values of the three Paladin aura keystones, before the aura's mastery multiplier.
    internal static class PaladinAuraTable
    {
        internal static float Base(FusionGameplay.AuraStat stat, int tier) => stat switch
        {
            FusionGameplay.AuraStat.Damage => 9f + 2f * tier,         // 11–19%
            FusionGameplay.AuraStat.SpellCrit => 3f + .75f * tier,    // 3.75–6.75%
            FusionGameplay.AuraStat.Healing => 9f + 2f * tier,        // 11–19%
            FusionGameplay.AuraStat.CastHaste => 7f + 1.5f * tier,    // 8.5–14.5%
            FusionGameplay.AuraStat.AttackHaste => 7f + 1.5f * tier,  // 8.5–14.5%
            FusionGameplay.AuraStat.AttackBonus => 3f + 1.5f * tier,  // +4.5–10.5
            FusionGameplay.AuraStat.CritChance => 4f + .75f * tier,   // 4.75–7.75% (melee, bow and wand auto-attacks)
            FusionGameplay.AuraStat.CritDamage => 18f + 4f * tier,    // 22–38%
            _ => 1.5f + .75f * tier                                   // Resonance +2.25–5.25
        };
    }
}
