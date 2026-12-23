using System;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class KeystoneResonanceCast
        {
            internal readonly string Key;
            internal readonly string Name;
            internal readonly float Chance;
            internal bool Spent;

            internal KeystoneResonanceCast(string key, string name, float chance)
            {
                Key = key;
                Name = name;
                Chance = chance;
            }
        }

        private KeystoneResonanceCast resonanceCast;
        private static readonly AccessTools.FieldRef<Character, int> ResonancePlayerDamage =
            AccessTools.FieldRefAccess<Character, int>("DmgFromPlayerSource");

        internal static float KeystoneResonanceChance(int resonance) => Mathf.Clamp(resonance * .005f, 0f, .15f);

        private KeystoneResonanceCast BeginKeystoneResonance(Stats player, string key, string name)
        {
            // One roll for each cast, whether it hits or heals first.
            if (resonanceCast?.Key == key) return resonanceCast;
            float chance = KeystoneResonanceChance(player.GetCurrentRes());
            return chance > 0f ? new KeystoneResonanceCast(key, name, chance) : null;
        }

        private void ConsiderKeystoneResonance(KeystoneResonanceCast cast, Character source, Character target,
            int dealt, GameData.DamageType element)
        {
            if (cast == null || cast.Spent || dealt <= 0 || source != GameData.PlayerStats?.Myself) return;
            cast.Spent = true;
#if KRAKENGARD_FIXTURE
            ResonanceRollObserved?.Invoke(cast.Key, target, dealt);
#endif
            float roll = FixtureResonanceRoll?.Invoke() ?? UnityEngine.Random.value;
            int amount = dealt / 2;
            if (roll >= cast.Chance || amount == 0 || !target.Alive || target.MyStats.CurrentHP <= 0) return;

            Schedule(source.MyStats, .12f, () => DeliverResonanceEcho(cast, source, target, amount, element));
        }

        // A keystone heal echoes like a keystone hit: half of it again.
        private void ConsiderHealingResonance(Character ally, int amount)
        {
            var cast = resonanceCast;
            var player = GameData.PlayerStats;
            if (cast == null || cast.Spent || applyingKeystoneTier || amount < 2 || player == null) return;
            cast.Spent = true;
            if ((FixtureResonanceRoll?.Invoke() ?? UnityEngine.Random.value) >= cast.Chance) return;
            Schedule(player, .12f, () =>
            {
                if (!ally || !ally.Alive || ally.MyStats == null) return;
                int before = ally.MyStats.CurrentHP;
                if (before < ally.MyStats.CurrentMaxHP) ally.MyStats.HealMe(amount / 2);
                int restored = ally.MyStats.CurrentHP - before;
                if (restored <= 0) return;
                RecordMeter(cast.Key, cast.Name, restored, true);
                ResonanceEcho?.Invoke(cast.Name, restored, true);
                ReportSpellResult(cast.Name, $"resonates and heals {ally.MyStats.MyName} for {restored} HP.");
            });
        }

        private void DeliverResonanceEcho(KeystoneResonanceCast cast, Character source, Character target,
            int amount, GameData.DamageType element)
        {
            if (!source || !source.Alive || source != GameData.PlayerStats?.Myself
                || !CanOpenAgainst(target, source) || target.Invulnerable || target.MyStats.SpellShield > 0) return;
            int dealt = Math.Min(amount, target.MyStats.CurrentHP);
            if (dealt <= 0) return;

            // The triggering hit has already been mitigated. Deliver only HP damage, without a second spell or weapon event.
            target.LastHitBy = source;
            ResonancePlayerDamage(target) += dealt;
            if (LevelSync.Drain(target, dealt, element)) target.gameObject.layer = 7;
            source.CreditDPS(dealt);
            RecordKeystoneMeterDamage(source, target, cast.Key, cast.Name, dealt, element);
            ResonanceEcho?.Invoke(cast.Name, dealt, false);
            RegisterKeystoneDps(source);
            ReportSpellResult(cast.Name, $"resonates for {dealt} damage to {target.MyStats.MyName}.", damage: true);
#if KRAKENGARD_FIXTURE
            ResonanceEchoObserved?.Invoke(cast.Key, target, dealt);
#endif
        }

        // For the tests.
        internal static Func<float> FixtureResonanceRoll;
        internal static Action<string, int, bool> ResonanceEcho;
#if KRAKENGARD_FIXTURE
        internal static Action<string, Character, int> ResonanceRollObserved;
        internal static Action<string, Character, int> ResonanceEchoObserved;
        internal static Action<string> ResonanceHitDiagnostic;
#endif
    }
}
