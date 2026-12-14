#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<object> VerifySpellLines(Stats player, Character[] enemies, string path, Action<string> log)
        {
            void Check(bool success, string message)
            {
                if (!success) throw new InvalidOperationException(message);
                log("PASS " + message);
            }

            var game = active;
            Spell Find(string id) => SpellConstellations.FromKey("spell_" + id)
                ?? throw new InvalidOperationException("Missing native spell " + id);
            var poison = new[] { Find("4259300"), Find("1802112"), Find("18271806") };
            var thunder = new[] { Find("81868324"), Find("70424464"), Find("24045294") };
            var heals = new[] { Find("15096861"), Find("22661712"), Find("29107089") };
            var sidegrade = Find("27243775");
            Check(poison.Select(SpellLineProgression.Step).SequenceEqual(new[] { 0, 1, 2 })
                && thunder.Select(SpellLineProgression.Step).SequenceEqual(new[] { 0, 1, 2 }),
                "The native poison and lightning lines follow acquisition order.");
            Check(SpellLineProgression.Step(sidegrade) == 0
                && SpellLineProgression.Step(game.KeystoneSpell(3, 18)) == 0
                && SpellLineProgression.Step(Find("55369075")) == SpellLineProgression.Step(thunder[1]),
                "Unrelated spells and keystones retain their rank curve. Equal-level lightning variants share a step.");
            for (int rank = 1; rank <= FusionLedger.MaxRank; rank++)
            {
                foreach (var line in new[] { poison, thunder })
                {
                    var damage = line.Select(spell => ScaleNativeSpellDamage(100, 30, rank, player, spell,
                        periodic: line == poison) / ScaleNativeSpellDamage(100, 30, 0, player, spell, periodic: line == poison)).ToArray();
                    var multipliers = line.Select(spell => SpellLineProgression.DamagePercent(spell, rank)).ToArray();
                    if (!(damage[0] < damage[1] && damage[1] < damage[2]
                        && damage.Select((ratio, i) => Mathf.Abs(ratio - (1f + multipliers[i] / 100f)) < .001f).All(ok => ok)))
                        throw new InvalidOperationException($"Spell line fell behind at rank {rank}: {string.Join(", ", damage)}");
                }
            }
            Check(SpellLineProgression.HealingPercent(heals[0], 10) < SpellLineProgression.HealingPercent(heals[1], 10)
                && SpellLineProgression.HealingPercent(heals[1], 10) < SpellLineProgression.HealingPercent(heals[2], 10)
                && SpellLineProgression.HealingPercent(heals[2], 0) == 0,
                "The direct heal line has stronger fusion healing and keeps base healing unchanged.");
            log("PASS All ten fusion ranks reward successors at equal base damage and flat mastery.");
            log(string.Join(" | ", poison.Select(spell => $"{spell.SpellName} +{SpellLineProgression.DamagePercent(spell, 10):0.#}% at +10")));

            var oldLedger = game.GetLedger(player);
            var atlas = game.worldroot.CurrentAtlas;
            var route = SpellConstellations.For(poison[1]);
            bool nodeOwned = atlas.Owned[route.Branch, route.Node];
            var caster = player.Myself;
            bool immunity = caster.Invulnerable;
            int mana = player.CurrentMana;
            int level = player.Level;
            var enemy = enemies[0];
            var stats = enemy.MyStats;
            var resistance = AccessTools.FieldRefAccess<Stats, int>("CurrentPR");
            int hp = stats.CurrentHP, maxHP = stats.CurrentMaxHP, pr = resistance(stats);
            try
            {
                game.ledger = new FusionLedger(path + "." + Guid.NewGuid().ToString("N") + ".fusion");
                foreach (var spell in poison.Concat(heals))
                {
                    string key = SpellKey(spell);
                    if (!game.ledger.AddCopies(key, FusionLedger.MaxCopies) || !game.ledger.UpgradeAll(key))
                        throw new InvalidOperationException("Could not fill the scratch fusion ledger.");
                }
                Check(SpellPower(heals[2], player) == SpellLineProgression.HealingPercent(heals[2], 10)
                    && NativeSpellValues(heals[2], 10, player).First() == $"Healing {SpellHealingValue(NativeHealBeforeAtlas(heals[2], player),
                        game.MasteryPower(MasteryKey(heals[2])), 10, player, false, heals[2])}",
                    "The native heal and spellbook preview use the same upgraded multiplier.");

                player.Level = 35;
                caster.Invulnerable = true;
                stats.CurrentHP = stats.CurrentMaxHP = 100000;
                atlas.Owned[route.Branch, route.Node] = false;
                var testStatus = new StatusEffect(poison[1], true, true, caster);
                ApplySelectedDotMilestones(testStatus, caster, stats, 100);
                Check(!game.HasPoisonMarker(enemy, EnemyDebuff.ToxicityResistance), "Toxicity tier perks stay locked without the linked Atlas node.");
                atlas.Owned[route.Branch, route.Node] = true;

                if (!KrakengardFixture.StandForSpellLineTest(caster, enemy))
                    throw new InvalidOperationException("Could not get line of sight to the native test target.");
                GameData.PlayerControl.CurrentTarget = enemy;
                enemy.MyNPC.ForceAggroOn(caster);
                player.CurrentMana = player.GetCurrentMaxMana();
                for (int attempt = 0; attempt < 4 && !game.HasPoisonMarker(enemy, EnemyDebuff.ToxicityResistance); attempt++)
                {
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    vessel.CreateSpellChargeEffect(poison[1], enemy.transform, stats, caster.MySpells, 60f, false, false, 1f);
                    AccessTools.Field(typeof(SpellVessel), "UseMana").SetValue(vessel, true);
                    AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null);
                    UnityEngine.Object.Destroy(vessel.gameObject);
                    float deadline = Time.time + 8f;
                    while (Time.time < deadline && !game.HasPoisonMarker(enemy, EnemyDebuff.ToxicityResistance)) yield return null;
                }
                Check(stats.CurrentHP < 100000 && game.HasPoisonMarker(enemy, EnemyDebuff.ToxicityResistance),
                    $"A real Toxicity +10 cast damaged {stats.MyName} and applied its poison exposure.");
                resistance(stats) = 20;
                Check(stats.GetCurrentPR() == 20 - ToxicityResistanceLoss, "Toxicity lowers actual poison resistance.");
                game.MarkEnemyDebuff(enemy, EnemyDebuff.MeltingBonesResistance, 2f, announce: false);
                Check(stats.GetCurrentPR() == 20 - MeltingBonesResistanceLoss, "The stronger Melting Bones exposure replaces Toxicity's reduction.");
            }
            finally
            {
                game.ledger = oldLedger;
                atlas.Owned[route.Branch, route.Node] = nodeOwned;
                game.ClearEnemyDebuff(enemy, EnemyDebuff.ToxicityResistance);
                game.ClearEnemyDebuff(enemy, EnemyDebuff.MeltingBonesResistance);
                resistance(stats) = pr;
                stats.CurrentHP = hp;
                stats.CurrentMaxHP = maxHP;
                caster.Invulnerable = immunity;
                player.Level = level;
                player.CurrentMana = mana;
            }
        }
    }

    internal static partial class KrakengardFixture
    {
        internal static bool StandForSpellLineTest(Character caster, Character enemy) =>
            PartyStand(caster, enemy.transform.position, enemy, 4f);
    }
}
#endif
