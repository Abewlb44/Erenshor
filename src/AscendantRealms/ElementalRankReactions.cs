using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly Dictionary<Stats, (float End, int Frame, Spell Primer)> coldHits =
            new Dictionary<Stats, (float, int, Spell)>();
        private readonly Dictionary<Stats, float> ignitionReady = new Dictionary<Stats, float>();
        private const float IgnitionCooldown = 9f;
        private const float IgnitionDuration = 3.2f;
        private static string IgnitionDescription =>
            $"A damaging fire hit or tick ignites each enemy for two burn ticks. Ignition has a {IgnitionCooldown:0}s cooldown per enemy.";

        private static bool IsColdElement(Spell spell, int branch) => branch == 12
            || HasTierName(spell.SpellName, "frost", "glacial", "winter", "chill", "hail");

        private static bool IsFireElement(Spell spell, int branch) => branch == 5
            || HasTierName(spell.SpellName, "fire", "flame", "inferno", "ember", "burn", "blaze", "scorch", "phoenix");

        private bool IsChilled(Character target)
        {
            var stats = target.MyStats;
            return coldHits.TryGetValue(stats, out var hit) && hit.Frame != Time.frameCount && hit.End > Time.time;
        }

        private void ObserveColdHit(Character target, Spell primer = null)
        {
            if (primer == null && coldHits.TryGetValue(target.MyStats, out var previous) && previous.End > Time.time)
                primer = previous.Primer;
            coldHits[target.MyStats] = (Time.time + 5f, Time.frameCount, primer);
            ApplyShortSlow(target, 6, 5f, showMarker: false);
            MarkEnemyDebuff(target, EnemyDebuff.Chill, 5f);
        }

        private void ObserveElementalRankHit(Stats player, Character enemy, Spell spell, int branch, int damage, bool canFreeze)
        {
            if (IsColdElement(spell, branch))
            {
                ObserveColdSpellHit(player, enemy, spell, canFreeze);
            }
            else if (IsFireElement(spell, branch))
                Ignite(player, enemy, spell, damage);
        }

        private void ObserveColdSpellHit(Stats player, Character enemy, Spell spell, bool canFreeze)
        {
            if (!Engaged(enemy, player.Myself) || !Visible(enemy)) return;
            bool chilled = IsChilled(enemy);
            bool canCombine = canFreeze || chilled && OwnTierSource(coldHits[enemy.MyStats].Primer);
            if (!chilled || !canCombine || !TryRankFreeze(player.Myself, enemy))
                ObserveColdHit(enemy, canFreeze ? spell : null);
        }

        internal static void IgniteFromNativeTick(StatusEffect status, Character caster, Character enemy, int dealt)
        {
            var game = active;
            if (game == null || game.addedDamage || dealt <= 0 || caster == null
                || caster != GameData.PlayerStats?.Myself || status?.Effect == null || status.Effect.WornEffect) return;
            var save = game.GetLedger(caster.MyStats);
            if (save == null) return;
            var spell = game.OriginOf(status, save);
            if (IsNativeFire(spell)) game.Ignite(caster.MyStats, enemy, spell, dealt);
            else if (IsNativeFire(status.Effect)) game.Ignite(caster.MyStats, enemy, status.Effect, dealt);
        }

        private void Ignite(Stats player, Character enemy, Spell spell, int damage)
        {
            if (damage <= 0 || enemy == null || enemy.MyStats.CurrentHP <= 0
                || !CanOpenAgainst(enemy, player.Myself) || !Visible(enemy)) return;
            var stats = enemy.MyStats;
            if (ignitionReady.TryGetValue(stats, out float ready) && ready > Time.time) return;
            ignitionReady[stats] = Time.time + IgnitionCooldown;
            MarkEnemyDebuff(enemy, EnemyDebuff.Ignition, IgnitionDuration, spell.SpellName);
            bool phoenix = keystoneRankSource is { Branch: 16, Node: 19 };
            int cap = 4 + player.Level / 4;
            if (keystoneRankSource is { } keystone)
                cap = Mathf.RoundToInt(cap * KeystoneDamageScale(keystone.Branch, keystone.Node));
            int budget = System.Math.Max(2, System.Math.Min(cap, Pct(damage, 8)));
            // This reaction is separate from scroll perks and uses only damage already dealt by the triggering spell.
            for (int i = 0; i < 2; i++)
            {
                int amount = phoenix ? PhoenixBurnBase(player.Level) : SplitTierPayload(budget, 2, i);
                Schedule(player, 1f + i * 2f, () =>
                {
                    if (!Near(enemy, player.Myself, 22f)) return;
                    bool wasApplying = applyingKeystoneTier;
                    applyingKeystoneTier |= phoenix;
                    try
                    {
                        Hit(player.Myself, enemy, amount, type: GameData.DamageType.Elemental,
                            spellName: spell.SpellName + " Ignition Burn", periodic: true, masteryScaled: phoenix);
                    }
                    finally { applyingKeystoneTier = wasApplying; }
                });
            }
        }

        private void TrimElementalReactions()
        {
            foreach (var target in coldHits.Where(e => e.Key == null || e.Value.End <= Time.time).Select(e => e.Key).ToArray())
                coldHits.Remove(target);
            foreach (var target in ignitionReady.Where(e => e.Key == null || e.Value <= Time.time)
                .Select(e => e.Key).ToArray())
                ignitionReady.Remove(target);
        }
    }
}
