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
            PaladinArt.Syzygy, PaladinArt.RadiantArsenal, PaladinArt.LightForTheWounded, PaladinArt.ShelterOfSoluna
        };
        private enum CelestialMark { None, Sun, Moon }
        private (Character Owner, int Scene, int Sun, int Moon, float Expires, float NextGain) conviction;
        private int candleConvictionSpent;
        // The orbs the last combo spent, so a Conviction spender released in the same cast still gets them.
        private (PaladinArt Art, int Count, float Time) comboSpent = (default, 0, -1f);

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
            if (!ConvictionSpenders.Contains(art)) return 0;
            if (comboSpent.Count > 0 && comboSpent.Art == art && Time.time - comboSpent.Time < 1f)
            {
                int paid = comboSpent.Count;
                comboSpent = (default, 0, -1f);
                return Math.Min(paid, MaxConviction);
            }
            if (!CurrentConvictionOwner(owner) || conviction.Expires <= Time.time) return 0;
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


        private static int ConvictionDamagePercent(PaladinArt art, int spent) =>
            spent * (art == PaladinArt.Verdict ? 7 : art == PaladinArt.Syzygy ? WhirlOrbPercent : 8);

        private static string ConvictionDescription(PaladinArt art, int rank)
        {
            string spend = art switch
            {
                PaladinArt.Verdict => $"Spends your Conviction for {ConvictionDamagePercent(art, 1)}% more damage per orb, up to 5 orbs."
                    + (rank >= 8 ? " Each spent stack also adds 5 percentage points to critical damage." : "")
                    + (rank >= 10 ? " Spending at least 3 on a sundered target releases the shockwave even if it survives." : ""),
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
