using System;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal const int MaxConviction = 5;
        private const float ConvictionLifetime = 30f;
        private const float ConvictionGainInterval = .6f;
        private static readonly PaladinArt[] ConvictionSpenders =
        {
            PaladinArt.Verdict, PaladinArt.IronVigil, PaladinArt.FaithAegis, PaladinArt.MeasuredMercy,
            PaladinArt.Syzygy, PaladinArt.RadiantArsenal, PaladinArt.LightForTheWounded
        };
        private enum CelestialMark { None, Sun, Moon }
        private (Character Owner, int Scene, int Sun, int Moon, float Expires, float NextGain) conviction;
        private int candleConvictionSpent;

        private bool CurrentConvictionOwner(Character owner) => conviction.Owner == owner && owner != null
            && owner.Alive && conviction.Scene == SceneManager.GetActiveScene().handle;

        internal (int Sun, int Moon) ConvictionOrbs => CurrentConvictionOwner(GameData.PlayerStats?.Myself) && conviction.Expires > Time.time
            ? (conviction.Sun, conviction.Moon) : (0, 0);

        internal int ConvictionStacks => ConvictionOrbs.Sun + ConvictionOrbs.Moon;

        private void GainConviction(Character owner, bool inCombat, CelestialMark aspect = CelestialMark.Sun, int gained = 1)
        {
            if (!inCombat || owner != GameData.PlayerStats?.Myself || owner == null || !owner.Alive
                || GameData.Zoning || !PaladinPrototypeActive) return;
            bool sameOwner = CurrentConvictionOwner(owner);
            if (sameOwner && conviction.NextGain > Time.time) return;
            var (sun, moon) = sameOwner && conviction.Expires > Time.time ? (conviction.Sun, conviction.Moon) : (0, 0);
            // Sun and Moon orbs each cap at MaxConviction, so a full pool is 5 Sun and 5 Moon.
            if (aspect == CelestialMark.Moon) moon = Math.Min(MaxConviction, moon + gained);
            else sun = Math.Min(MaxConviction, sun + gained);
            conviction = (owner, SceneManager.GetActiveScene().handle, sun, moon,
                Time.time + ConvictionLifetime, Time.time + ConvictionGainInterval);
        }

        private int SpendConviction(Character owner, PaladinArt art)
        {
            if (!ConvictionSpenders.Contains(art) || !CurrentConvictionOwner(owner) || conviction.Expires <= Time.time) return 0;
            int spent = conviction.Sun + conviction.Moon;
            conviction.Sun = conviction.Moon = 0;
            if (spent > 0) ReportSpellResult(PaladinArtName(art), $"spends {spent} Conviction.");
            return Math.Min(spent, MaxConviction);
        }

        private static CelestialMark NativePaladinAspect(string name) => name switch
        {
            "Moon Bolt" or "Moon Bolt II" or "Moonburst" or "Lunar Madness" => CelestialMark.Moon,
            "Sunburst" or "Glare of Soluna" or "Soluna's Touch" or "Solar Winds" => CelestialMark.Sun,
            _ => CelestialMark.None
        };


        private static AtlasTextSection PaladinNativeSpellMilestones(SpellNature nature, int rank, bool nodeOwned)
        {
            string[] perks = nature switch
            {
                SpellNature.Direct => new[]
                {
                    "A successful hit refreshes stored Conviction. Eligible Paladin strikes build it at Base.",
                    "A landed hit echoes for 8% of its damage before the echo’s mitigation.",
                    "Lunar and solar spells mark for judgment. Other hits Sunder for Verdict. Both last 10s.",
                    "Echo rises to 12%. The mark or Sunder lasts 12s.",
                    "Echo rises to 16% and jumps to a nearby marked or Sundered enemy when available."
                },
                SpellNature.Heal or SpellNature.GroupHeal => new[]
                {
                    "An effective combat heal refreshes your Conviction timer. Heals build it at Base.",
                    "Ward the healed ally for 12% of the health restored for 5s.",
                    "The ward lasts 7s and grants +5 Magic, Elemental and Poison resistance.",
                    "Ward rises to 18% of the health restored.",
                    "Ward rises to 22%. At 3 or more Conviction, the ward also reaches one nearby injured ally."
                },
                _ => null
            };
            return perks == null ? null : KeystoneMilestoneRows(perks, rank, nodeOwned);
        }

        private bool ApplyPaladinNativeSpellTier(Stats player, SpellEvent effect, SpellNature nature, int rank)
        {
            bool healing = nature is SpellNature.Heal or SpellNature.GroupHeal;
            if (!healing && nature != SpellNature.Direct) return false;
            var caster = player.Myself;
            var target = effect.Target.Myself;
            if (effect.Periodic || effect.Amount <= 0 || effect.Healing != healing || target == null) return true;
            if (healing ? !GameData.InCombat || !Friendly(target, caster) || Time.time < nextSupportTier
                : !Engaged(target, caster) || !PaladinTargetSurvives(target) || Time.time < nextOffensiveTier) return true;

            if (ConvictionStacks > 0) conviction.Expires = Mathf.Max(conviction.Expires, Time.time + ConvictionLifetime);
            string name = effect.Spell.SpellName;
            if (healing)
            {
                nextSupportTier = Time.time + SupportTierCooldown;
                ObserveNativeGuardian(effect.Spell);
                if (rank < 4) return true;
                int amount = Pct(effect.Amount, rank >= 10 ? 22 : rank >= 8 ? 18 : 12);
                float duration = rank >= 6 ? 7f : 5f;
                Ward(target, amount, duration);
                if (rank >= 6) GrantRankResists(target, 5, 5, 5, duration, name);
                if (rank >= 10 && ConvictionStacks >= 3 && Allies(caster).FirstOrDefault(other => other != target
                    && Friendly(other, caster) && Near(target, other, 8f) && other.MyStats.CurrentHP < other.MyStats.CurrentMaxHP) is Character ally)
                    Ward(ally, amount, duration);
                return true;
            }

            nextOffensiveTier = Time.time + OffensiveTierCooldown;
            if (rank >= 6)
            {
                float duration = rank >= 8 ? 12f : 10f;
                var aspect = NativePaladinAspect(name);
                if (aspect != CelestialMark.None) ApplyPaladinMark(target, aspect == CelestialMark.Moon, duration, name);
                else ApplyPaladinSunder(target, duration, name);
            }
            if (rank >= 4)
            {
                var recipient = rank >= 10 ? EnemiesNear(caster, target.transform.position, 7f)
                    .FirstOrDefault(other => other != target && (HasPaladinMark(other) || HasSunder(other))) ?? target : target;
                KeystoneVisuals.Bolt(Elevated(caster), Elevated(recipient), PaladinGold, .13f);
                Hit(caster, recipient, Pct(effect.Amount, rank >= 10 ? 16 : rank >= 8 ? 12 : 8),
                    type: effect.Spell.MyDamageType, spellName: name + " conviction echo", masteryScaled: false);
            }
            return true;
        }

        private static int ConvictionDamagePercent(PaladinArt art, int spent) =>
            spent * (art == PaladinArt.Verdict ? 7 : art == PaladinArt.Syzygy ? 6 : 8);

        private static string ConvictionDescription(PaladinArt art, int rank)
        {
            string spend = art switch
            {
                PaladinArt.Verdict => $"Spends your Conviction for {ConvictionDamagePercent(art, 1)}% more damage per orb, up to 5 orbs."
                    + (rank >= 8 ? " Each spent stack also adds 5 percentage points to critical damage." : "")
                    + (rank >= 10 ? " Spending at least 3 on a sundered target releases the shockwave even if it survives." : ""),
                PaladinArt.Syzygy => $"Spends your Conviction for {ConvictionDamagePercent(art, 1)}% more damage per orb, up to 5 orbs."
                    + (rank >= 6 ? " Spending at least 2 on a marked target echoes to one nearby marked enemy." : "")
                    + (rank >= 10 ? " Spending at least 3 allows the echo to reach two marked enemies." : ""),
                PaladinArt.GuardiansResolve => "Spends your Conviction for a 12% larger initial ward per orb, up to 5 orbs."
                    + (rank >= 4 ? " Spending at least 2 adds a counterattack." : "")
                    + (rank >= 10 ? " Spending at least 3 exposes enemies struck by your counters." : ""),
                PaladinArt.RadiantArsenal => "Spends your Conviction for 8% more fire damage per orb, up to 5 orbs."
                    + (rank >= 6 ? " Spending at least 2 adds one fire charge." : "")
                    + (rank >= 10 ? " Spending at least 3 gives its final charge a second target for the cinder." : ""),
                PaladinArt.KeepTheCandle => "Spends your Conviction for 8% more direct healing per orb, up to 5 orbs."
                    + (rank >= 4 ? " Spending at least 2 adds a healing tick after 2 seconds, based on 25% of the spell’s base heal." : "")
                    + (rank >= 10 ? " Spending at least 3 sends the echo to the most injured nearby ally if one needs healing." : ""),
                PaladinArt.MoonfallCleave or PaladinArt.IronVigil or PaladinArt.Daybreak or PaladinArt.Judgment
                    => "A landed opening hit builds 1 Conviction.",
                PaladinArt.Rampart => "Bracing a hit builds 1 Conviction.",
                PaladinArt.Dawnseal => "Its first absorption builds 1 Conviction.",
                _ => ""
            };
            return spend.Length == 0 ? "" : "\n\n" + spend;
        }

        private void EchoSyzygy(Stats player, Character primary, int amount, int targets)
        {
            var caster = player.Myself;
            foreach (var target in EnemiesNear(caster, primary.transform.position, 7f)
                .Where(enemy => enemy != primary && HasPaladinMark(enemy)).Take(targets))
            {
                KeystoneVisuals.PaladinTransfer(PaladinArt.Syzygy, primary.transform, target.transform);
                ExpansionHit(player, target, PaladinArt.Syzygy, amount, award: false);
            }
        }

        private void ScheduleConvictionHeal(Stats player, Character ally, int spent, int rank)
        {
            if (spent < 2 || rank < 4) return;
            Schedule(player, 2f, () =>
            {
                if (!OwnPaladinArt(PaladinArt.KeepTheCandle) || !player.Myself.Alive || ally == null || !ally.Alive
                    || !Near(player.Myself, ally, 32f)) return;
                var target = spent >= 3 && rank >= 10 ? Allies(player.Myself).Where(other => other != ally
                    && Friendly(other, player.Myself) && Near(ally, other, 8f) && other.MyStats.CurrentHP < other.MyStats.CurrentMaxHP)
                    .OrderBy(other => (float)other.MyStats.CurrentHP / other.MyStats.CurrentMaxHP).FirstOrDefault() ?? ally : ally;
                const PaladinArt art = PaladinArt.KeepTheCandle;
                string key = PaladinKey(art);
                int amount = SpellHealingValue(Pct(CapstoneHealBase(player, target, art, rank), 25), MasteryPower(key), rank, player, true);
                if (ExpansionHeal(target, art, amount, periodic: true)) AddMasteryExperience(player.Myself, key);
            });
        }
    }
}
