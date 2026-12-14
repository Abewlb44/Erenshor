using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum Boon { Barkskin, Primal, Blood, Sun, Lunar, Lucid, Cosmic, CosmicPartner, Veil, Starlight, TwinTether, RebirthRecovery, SpiritReturn }
        private readonly Dictionary<(Character Target, Boon Kind), (float End, float Length, int Potency)> boons =
            new Dictionary<(Character, Boon), (float, float, int)>();
        private int druidEffectScene = int.MinValue;

        private void Grant(Character target, Boon boon, float seconds, int potency = 0)
        {
            if (target == null || !target.Alive) return;
            boons[(target, boon)] = (Time.time + seconds, seconds, potency);
            string effect = boon switch
            {
                Boon.Barkskin => "Barkskin",
                Boon.Primal => "Primal Avatar",
                Boon.Blood => "Blood Pact",
                Boon.Sun => "Flame Crown",
                Boon.Lunar => "a mana-refund charge",
                Boon.Lucid => $"+{LucidDamageBonus}% damage, offensive cast haste and an Arcane Echo charge",
                Boon.Cosmic => "a mana pulse",
                Boon.CosmicPartner => "a mana link",
                Boon.Veil => potency > 0 ? $"Veil protection and +{potency} AC" : "Veil protection",
                Boon.Starlight => "a mana-refund charge",
                Boon.RebirthRecovery => "rescue healing",
                Boon.SpiritReturn => $"+{potency} magic and elemental resistance",
                _ => "Twin Venom's tether"
            };
            ReportSpellResult(CombatSpellName(), $"grants {target.MyStats.MyName} {effect} for {seconds:0.##}s.");
        }

        private bool HasBoon(Character target, Boon kind) =>
            target != null && target.Alive && boons.TryGetValue((target, kind), out var boon) && boon.End > Time.time;

        private void RefreshDruidEffects(Stats player)
        {
            int scene = player != null && player.Myself != null && player.Myself.Alive
                ? player.gameObject.scene.handle : int.MinValue;
            if (scene != druidEffectScene)
            {
                ResetDruidEffects();
                barriers.Clear();
                exposures.Clear();
                ClearKeystoneStuns();
                druidEffectScene = scene;
                return;
            }
            if (boons.Count != 0)
                foreach (var key in boons.Where(p => p.Key.Target == null || !p.Key.Target.Alive || p.Value.End <= Time.time)
                    .Select(p => p.Key).ToArray())
                {
                    boons.Remove(key);
                    if (key.Kind == Boon.SpiritReturn && key.Target != null && key.Target.Alive) key.Target.MyStats.CalcStats();
                }
            if (dreamPrisons.Count != 0)
                foreach (var target in dreamPrisons.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value.End <= Time.time)
                    .Select(entry => entry.Key).ToArray()) dreamPrisons.Remove(target);
                foreach (var target in dreamPrisonSlows.Keys.Where(target => DreamPrisonSlowFor(target) == 0).ToArray())
                    dreamPrisonSlows.Remove(target);
            if (gearSlows.Count != 0)
                foreach (var target in gearSlows.Where(p => p.Key == null || p.Value.End <= Time.time)
                    .Select(p => p.Key).ToArray()) gearSlows.Remove(target);
            TrimTierAfflictions();
        }

        private void ResetDruidEffects()
        {
            nextHitVisual.Clear();
            nextHitSound = 0;
            var spiritRecipients = boons.Keys.Where(key => key.Kind == Boon.SpiritReturn).Select(key => key.Target).ToArray();
            boons.Clear();
            foreach (var recipient in spiritRecipients)
                if (recipient != null && recipient.Alive) recipient.MyStats.CalcStats();
            rebirthObservedPlayer = null;
            rebirthRescueSequence++;
            ClearAncientTotems();
            dreamPrisons.Clear();
            dreamPrisonSlows.Clear();
            foreach (var mark in enemyDebuffs.Keys.Where(key => key.Kind is EnemyDebuff.ThunderMark or EnemyDebuff.DreamPrison
                or EnemyDebuff.DreamBond or EnemyDebuff.ConvergenceBind or EnemyDebuff.StarlightPin).ToArray())
                ClearEnemyDebuff(mark.Target, mark.Kind);
            flameCrown = null;
            lunarCycle = default;
            lucidMind = default;
            packBond = default;
            bondRecovery = default;
            alphaStrike = default;
            primalAvatar = default;
            ClearKeystoneRoots();
            bloodPact = default;
            twinVenomCast++;
            twinTether = null;
            gearSlows.Clear();
            armorCracks.Clear();
            stonebreakMomentum = default;
            glacialField = default;
            livingFortress = default;
            ClearMountainCover();
            veilGuard = veilSpeed = veilDodge = 0;
            veilPhaseReady = false;
            veilAlly = null;
            ClearEclipse();
            sentinelCover = default;
            starlightRefundRank = 0;
            ResetSpellTiers();
        }

    }
}
