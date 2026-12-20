using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Invoke Storm's own damage: for 15s, lightning strikes up to 4 enemies around the caster every 3s.
    // Only enemies already fighting you (or your current target) are struck, so the storm never pulls
    // bystanders. The tier perks in WeatherSpellTiers stack on top of this, unchanged.
    internal sealed partial class FusionGameplay
    {
        private const float StormStrikeRadius = 10f, StormStrikeInterval = 3f;
        private const int StormStrikes = 5, StormStrikeTargets = 4;
        internal const string InvokeStormSpellId = "5279617";

        internal static void BeginInvokedStorm(Stats player, Spell spell) => active?.StartInvokedStorm(player, spell);

        private void StartInvokedStorm(Stats player, Spell spell)
        {
            if (player == null || spell == null) return;
            for (int i = 0; i < StormStrikes; i++)
                Schedule(player, .6f + i * StormStrikeInterval, () => InvokedStormStrike(player, spell));
        }

        private void InvokedStormStrike(Stats player, Spell spell)
        {
            var caster = player ? player.Myself : null;
            if (caster == null || !caster.Alive) return;
            var target = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            var foes = EnemiesNear(caster, caster.transform.position, StormStrikeRadius)
                .Where(foe => foe == target || Engaged(foe, caster)).Take(StormStrikeTargets).ToArray();
            if (foes.Length == 0) return;
            int damage = InvokedStormDamage(player, spell);
            var color = KeystoneVisuals.ColorFor("Thunder");
            int landed = 0;
            foreach (var foe in foes)
            {
                var at = foe.transform.position;
                KeystoneVisuals.Bolt(at + Vector3.up * 14f + Random.insideUnitSphere, at + Vector3.up * .6f, color, .14f);
                KeystoneVisuals.GroundPulse(at, color, 1.4f, KeystoneParticles.Motion.Stars);
                // Already scaled above (mastery and Rebirth), so the hit must not scale it again.
                if (Hit(caster, foe, damage, canOpen: true, type: GameData.DamageType.Elemental,
                    spellName: spell.SpellName, masteryScaled: false, spellSource: spell) > 0) landed++;
            }
            // Each strike that lands trains Invoke Storm, like any other damaging spell's hits.
            AddMasteryExperience(caster, MasteryKey(spell), landed);
            KeystoneSpellEffects.PlayNativeSound(spell.CompleteSound, foes[0].transform.position, .7f);
        }

        // Per strike: 26 at level 1, 230 at level 35, before spell damage bonuses and the spell's fusion rank.
        internal static int InvokedStormDamage(Stats player, Spell spell)
        {
            // Plus the flat damage per mastery level that every damaging spell gets.
            float amount = 20f + 6f * Mathf.Max(1, player.Level)
                + MasteryBonus(active?.MasteryPower(MasteryKey(spell)) ?? 0f, healing: false, periodic: false);
            amount = RankedDamage(amount, active?.Rank(SpellKey(spell)) ?? 0, spell);
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, spell, false);
            return Mathf.Max(1, Mathf.RoundToInt(amount * (1f + general / 100f) * (1f + specific / 100f)
                * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }
    }
}
