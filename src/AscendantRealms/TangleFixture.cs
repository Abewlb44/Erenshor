#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyTangleTiers(Stats player, Character primary, GrandAtlas atlas,
            Spell spell, SpellConstellations.Route route, Vector3 castPosition)
        {
            RequirePaladinTest(IsTangle(spell) && SpellConstellations.IsForClass(spell, player.CharacterClass), "Loaded native Druid Tangle");
            RequirePaladinTest(Enumerable.Range(0, 11).Select(TangleExtraTargets)
                .SequenceEqual(new[] { 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3 }), "Verified Tangle's target counts at all ranks");
            var caster = player.Myself;
            caster.Alive = true;
            caster.Invulnerable = true;
            caster.transform.position = castPosition;
            var center = primary.transform.position;
            var neighbors = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .Where(enemy => enemy != primary && IsCombatNpc(enemy) && enemy.Alive && !enemy.Invulnerable && !enemy.MyStats.Unstunnable)
                .OrderBy(enemy => (enemy.transform.position - center).sqrMagnitude)
                .Take(3).ToArray();
            RequirePaladinTest(neighbors.Length == 3, "Found three eligible native enemies for Tangle's spreads");
            Vector3 direction = Vector3.Cross(Vector3.up, (castPosition - center).normalized);
            var positions = new Vector3[neighbors.Length];
            for (int i = 0; i < neighbors.Length; i++)
            {
                var enemy = neighbors[i];
                Vector3 position = center + direction * (i - 1) * .8f + (castPosition - center) * .35f;
                positions[i] = NavMesh.SamplePosition(position, out var point, .9f, NavMesh.AllAreas) ? point.position : position;
                var agent = enemy.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.Warp(positions[i]) && agent.isOnNavMesh) agent.isStopped = true;
                enemy.transform.position = positions[i];
                enemy.MyNPC.CurrentAggroTarget = caster;
            }
            Physics.SyncTransforms();
            var effect = new SpellEvent(spell, caster, primary.MyStats, 0, true);
            primary.MyStats.Rooted = true;
            ApplySpellTierCore(player, effect);
            RequirePaladinTest(neighbors.All(enemy => !enemy.MyStats.Rooted)
                && !HasPoisonMarker(primary, EnemyDebuff.TangleResistance), "+10 Tangle perks stayed locked without their Atlas node");
            primary.MyStats.Rooted = false;
            RequirePaladinTest(atlas.RestoreNode(route.Branch, 0) && atlas.RestoreNode(route.Branch, route.Node),
                $"Allocated Tangle's linked Atlas node {GrandAtlas.Specs[route.Branch]} / {GrandAtlas.Name(route.Branch, route.Node)}");
            var targets = new[] { primary }.Concat(neighbors).ToArray();
            var before = targets.Select(enemy => (Armor: enemy.MyStats.GetCurrentAC(), Poison: enemy.MyStats.GetCurrentPR())).ToArray();
            player.CurrentMana = player.GetCurrentMaxMana();
            primary.MyNPC.CurrentAggroTarget = caster;
            var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
            vessel.CreateSpellChargeEffect(spell, primary.transform, primary.MyStats, caster.MySpells, 60f, false, false, 1f);
            AccessTools.Field(typeof(SpellVessel), "UseMana").SetValue(vessel, true);
            AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null);
            UnityEngine.Object.Destroy(vessel.gameObject);
            float deadline = Time.time + 1.5f;
            while (!HasPoisonMarker(primary, EnemyDebuff.TangleResistance) && Time.time < deadline)
            {
                caster.transform.position = castPosition;
                for (int i = 0; i < neighbors.Length; i++) neighbors[i].transform.position = positions[i];
                Physics.SyncTransforms();
                yield return null;
            }
            PaladinLog($"TANGLE rank {SpellRank(spell)}, linked {HasSpellTierNode(spell)}, rooted flag {spell.RootTarget}, effects {spell.StatusEffectToApply?.SpellName}, "
                + string.Join(" | ", targets.Select(enemy => $"{enemy.MyStats.MyName}: rooted {enemy.MyStats.Rooted}, immune {enemy.MyStats.Unstunnable}, "
                    + $"marked {HasPoisonMarker(enemy, EnemyDebuff.TangleResistance)}, LOS {Visible(enemy)}, distance {Vector3.Distance(center, enemy.transform.position):0.0}, "
                    + $"effects {string.Join(",", enemy.MyStats.StatusEffects.Where(status => status?.Effect != null).Select(status => status.Effect.SpellName))}")));
            RequirePaladinTest(targets.All(enemy => enemy.MyStats.Rooted && HasPoisonMarker(enemy, EnemyDebuff.TangleResistance)),
                "A native +10 Tangle rooted all four enemies and placed poison-resistance debuffs");
            PaladinLog($"NATIVE Tangle AC {spell.AC}; "
                + string.Join(" | ", targets.Select((enemy, index) => $"{enemy.MyStats.MyName}: AC {before[index].Armor} → {enemy.MyStats.GetCurrentAC()}, "
                    + $"poison resist {before[index].Poison} → {enemy.MyStats.GetCurrentPR()}")));
            RequirePaladinTest(targets.Select((enemy, index) => enemy.MyStats.GetCurrentAC() == before[index].Armor
                && enemy.MyStats.GetCurrentPR() == Math.Max(0, before[index].Poison - TangleResistanceLoss)).All(matches => matches),
                "Tangle lowered actual poison resistance while leaving enemy armor at its original value");
            MarkEnemyDebuff(primary, EnemyDebuff.BrambleResistance, 2f, announce: false);
            RequirePaladinTest(primary.MyStats.GetCurrentPR() == Math.Max(0, before[0].Poison - BrambleResistanceLoss),
                "Tangle and Bramble used the stronger reduction without stacking");
        }
    }
}
#endif
