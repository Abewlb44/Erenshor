using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Moonlit Oath: a strike, and an oath against that one enemy. The next three weapon hits on it carry moonlight, the third
    // the most, and that one builds a second Moon orb. All of it together is as strong as one cast of its place in the class.
    internal sealed partial class FusionGameplay
    {
        private const float MoonlitOathStrike = .5f, MoonlitOathHit = .13f, MoonlitOathLast = .24f, MoonlitOathPause = .3f;
        private const int MoonlitOathHits = 3;
        private (Character Enemy, int Power, int Tier, int Mana, int Landed, float Ends, float Next, int Scene) moonlitOath;

        private static float MoonlitOathSeconds(int tier) => tier >= 1 ? 10f : 8f;
        private static float MoonlitOathShare(int landed, int tier) => landed < MoonlitOathHits - 1 ? MoonlitOathHit : MoonlitOathLast * (tier >= 3 ? 1.28f : 1f);

        private static string MoonlitOathDescription(int power, int tier) =>
            $"Strike for {Pct(power, 50):N0} magic damage before resistance and swear an oath against that enemy for {MoonlitOathSeconds(tier):0}s. Your next two weapon hits on it deal {Mathf.RoundToInt(power * MoonlitOathShare(0, tier)):N0} more each, and the third {Mathf.RoundToInt(power * MoonlitOathShare(2, tier)):N0}. The third hit builds a second Moon orb.";
        private static readonly string[] MoonlitOathMilestones =
        {
            "The oath lasts 10s.", "If the sworn enemy falls, the oath passes to the next enemy you hit.", "The third hit deals 28% more damage.",
            "The third hit restores 12% of this cast’s mana.", "The third hit slows by 25% for 4s."
        };

        private void SwearMoonlitOath(Character enemy, int power, int tier, int mana)
        {
            if (moonlitOath.Enemy != null) ClearEnemyDebuff(moonlitOath.Enemy, EnemyDebuff.MoonlitOath);
            // A blow that killed leaves the oath only when it can pass on.
            if (!PaladinTargetSurvives(enemy) && tier < 2) { moonlitOath = default; return; }
            float seconds = MoonlitOathSeconds(tier);
            moonlitOath = (enemy, power, tier, mana, 0, Time.time + seconds, 0f, SceneManager.GetActiveScene().handle);
            MarkEnemyDebuff(enemy, EnemyDebuff.MoonlitOath, seconds, PaladinArtName(PaladinArt.MoonlitOath));
        }

        // A weapon hit of the player's has landed.
        private void TriggerMoonlitOath(Character owner, Character enemy)
        {
            var oath = moonlitOath;
            if (oath.Power <= 0) return;
            var player = GameData.PlayerStats;
            if (player == null || owner != player.Myself || Time.time > oath.Ends || oath.Scene != SceneManager.GetActiveScene().handle)
            {
                if (Time.time > oath.Ends) moonlitOath = default;
                return;
            }
            if (Time.time < oath.Next || !PaladinTargetSurvives(enemy)) return;
            if (oath.Enemy != enemy)
            {
                if (oath.Tier < 2 || PaladinTargetSurvives(oath.Enemy)) return;
                moonlitOath.Enemy = enemy;
                MarkEnemyDebuff(enemy, EnemyDebuff.MoonlitOath, oath.Ends - Time.time, PaladinArtName(PaladinArt.MoonlitOath));
            }
            const PaladinArt art = PaladinArt.MoonlitOath;
            bool last = oath.Landed == MoonlitOathHits - 1;
            moonlitOath.Next = Time.time + MoonlitOathPause;
            int dealt = ExpansionHit(player, enemy, art, Mathf.Max(1, Mathf.RoundToInt(oath.Power * MoonlitOathShare(oath.Landed, oath.Tier))), award: false);
            // One that was resisted is not spent.
            if (dealt <= 0) return;
            moonlitOath.Landed++;
            KeystoneVisuals.PaladinImpact(art, enemy.transform.position, last ? 1f : .55f, secondary: !last);
            if (!last) return;
            moonlitOath = default;
            ClearEnemyDebuff(enemy, EnemyDebuff.MoonlitOath);
            GainConviction(owner, inCombat: true, CelestialMark.Moon);
            if (oath.Tier >= 4) RestoreMana(player, Pct(oath.Mana, 12), PaladinArtName(art));
            if (oath.Tier >= 5 && PaladinTargetSurvives(enemy)) ApplyShortSlow(enemy, 25, 4f);
        }
    }
}
