using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Curse = AscendantRealms.DungeonTrials.Curse;

namespace AscendantRealms
{
    // What the curses do. A dungeon contract puts them on every enemy of its run, and an elite out in the world can carry one of
    // its own. In co-op the zone owner runs them; explosions and lightning are shown to and felt by everyone in the zone.
    internal static class EnemyCurses
    {
        internal const float EscalatingStep = .04f, EscalatingMost = .6f, StalwartAbove = .7f, StalwartDamage = .65f, MercilessBelow = .4f, MercilessDamage = 1.4f,
            VengefulHeal = .2f, Near = 15f, ThornsCost = .02f, ThornsFloor = .1f, ThornsPause = .5f, VolatileRadius = 5f, VolatileDelay = 2.5f, AdaptiveStep = .06f,
            PackStep = .1f, PackRadius = 10f, GrudgeStep = .1f, GrudgeMost = .5f, WitheredHealing = .6f, WitherSeconds = 6f, ManaShare = .03f, UndyingBelow = .3f, UndyingHeal = .25f,
            NumbedDelay = 1.25f, NumbSeconds = 5f, AmbushDamage = 1.8f, MendingRest = 4f, MendingShare = .04f, StormRadius = 3.5f, StormDelay = 2.5f, StormEvery = 9f, StormGap = 3f;
        internal const int VolatilePercent = 20, StormPercent = 15, FlickerEvery = 5, AdaptiveMost = 5, PackMost = 4;

        // How it reads for every enemy of a run, and for a single elite.
        private static readonly (Curse Curse, string All, string One)[] Table =
        {
            (Curse.Escalating, "Enemies hit 4% harder for every minute on the clock.", ""),
            (Curse.Stalwart, "Enemies above 70% health take 35% less damage.", "It takes 35% less damage above 70% health."),
            (Curse.Merciless, "Enemies hit 40% harder while their target is below 40% health.", "It hits 40% harder while its target is below 40% health."),
            (Curse.Vengeful, "A dying enemy heals the others near it for 20% of their health.", "Its death heals the enemies near it for 20% of their health."),
            (Curse.Thorned, "Hitting an enemy costs you 2% of your health, but never your last 10%.", "Hitting it costs you 2% of your health, but never your last 10%."),
            (Curse.Volatile, "Dead enemies explode for 20% of your health: leave the red circle.", "It explodes when it dies: leave the red circle."),
            (Curse.Flickering, "Every fifth hit on an enemy passes right through it.", "Every fifth hit on it passes right through."),
            (Curse.Adaptive, "Repeating one damage type weakens it by 6% a hit, up to 30%. Mix your attacks.", "Repeating one damage type weakens it by 6% a hit, up to 30%. Mix your attacks."),
            (Curse.Packbound, "Enemies take 10% less damage for each other enemy near them, up to 40%.", "It takes 10% less damage for each other enemy near it, up to 40%."),
            (Curse.Grudging, "Enemies hit 10% harder for each friend that died near them, up to 50%.", "It hits 10% harder for each friend that dies near it, up to 50%."),
            (Curse.Withering, "After an enemy hits you, you are healed for 40% less for 6 seconds.", "After it hits you, you are healed for 40% less for 6 seconds."),
            (Curse.Draining, "Every enemy hit burns away 3% of your mana.", "Every hit it lands burns away 3% of your mana."),
            (Curse.Undying, "The first time an enemy falls below 30% health, it recovers 25%.", "The first time it falls below 30% health, it recovers 25%."),
            (Curse.Numbing, "After an enemy hits you, your weapon swings 25% slower for 5 seconds.", "After it hits you, your weapon swings 25% slower for 5 seconds."),
            (Curse.Ambushing, "The first hit each enemy lands is 80% stronger.", "The first hit it lands is 80% stronger."),
            (Curse.Mending, "Fighting enemies you leave alone for 4 seconds recover 4% health a second.", "Leave it alone for 4 seconds and it recovers 4% health a second."),
            (Curse.Stormbound, "Fighting enemies call lightning on you: leave the circle or lose 15% health.", "It calls lightning on you: leave the circle or lose 15% health.")
        };
        internal static readonly Curse[] All = Table.Select(entry => entry.Curse).ToArray();
        // A boss rush has no crowds, and its few first hits would hardly show.
        internal const Curse NeedsCrowd = Curse.Vengeful | Curse.Packbound | Curse.Grudging | Curse.Ambushing;
        // Only a run has a clock.
        internal static readonly Curse[] ForElites = All.Where(one => one != Curse.Escalating).ToArray();

        internal static IEnumerable<Curse> Each(Curse curses) => All.Where(one => (curses & one) != 0);
        internal static string Describe(Curse curse) => Table.FirstOrDefault(entry => entry.Curse == curse).All ?? "";
        internal static string DescribeOne(Curse curse) => Table.FirstOrDefault(entry => entry.Curse == curse).One ?? "";

        private sealed class Foe
        {
            internal int Hits, Same, Grudge;
            internal GameData.DamageType Kind;
            internal bool Struck, Recovered, Died;
            internal float HitAt, StormAt;
        }

        private sealed class Bomb
        {
            internal Vector3 At;
            internal float Radius, Delay, Resolve, NextRing;
            internal int Percent;
            internal string Name;
            internal Character From;
        }

        private static readonly Dictionary<Character, Foe> Foes = new Dictionary<Character, Foe>();
        private static readonly Dictionary<Character, float> Withered = new Dictionary<Character, float>(), Numbed = new Dictionary<Character, float>(), Pricked = new Dictionary<Character, float>();
        private static readonly List<Bomb> Bombs = new List<Bomb>();
        // Every living enemy here, while any is cursed.
        private static List<Character> around = new List<Character>();
        private static readonly AccessTools.FieldRef<Stats, float> MainDelay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay"), OffDelay = AccessTools.FieldRefAccess<Stats, float>("ActualOHAtkDelay");
        private static readonly Color Danger = new Color(1f, .25f, .18f), Storm = new Color(.62f, .55f, 1f);
        private static int scene;
        private static float beatAt, nextStorm;

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(EnemyCurses), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)), prefix: Hook(nameof(BeforePhysical)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), prefix: Hook(nameof(BeforeMagic)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }), postfix: Hook(nameof(NumbMain)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetOHAtkDelay", new[] { typeof(bool), typeof(float) }), postfix: Hook(nameof(NumbOff)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(int) }), prefix: Hook(nameof(WitherHeal)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) }), prefix: Hook(nameof(WitherSpellHeal)));
        }

        private static bool Any => DungeonRuns.Curses != Curse.None || Champions.AnyCursed;
        internal static Curse On(Character foe) => foe is null ? Curse.None : (DungeonTwists.Knows(foe) ? DungeonRuns.Curses : Curse.None) | Champions.CurseOf(foe);
        private static bool Has(Character foe, Curse curse) => (On(foe) & curse) != 0;
        private static Foe Of(Character foe) => Foes.TryGetValue(foe, out var known) ? known : Foes[foe] = new Foe();

        private static float Flat(Vector3 offset) { offset.y = 0f; return offset.magnitude; }
        private static IEnumerable<Character> Others(Character foe, float radius) => around.Where(one => one != null && one != foe && one.Alive && one.MyStats != null
            && Vector3.Distance(one.transform.position, foe.transform.position) <= radius);

        // --- Every frame ----------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var place = SceneManager.GetActiveScene();
            if (GameData.PlayerStats == null || GameData.Zoning || GameData.InCharSelect || scene != place.handle)
            {
                Foes.Clear(); Withered.Clear(); Numbed.Clear(); Pricked.Clear(); Bombs.Clear(); around.Clear();
                scene = place.handle;
                beatAt = 0f;
                return;
            }
            if (Bombs.Count > 0) TickBombs(GameData.PlayerStats);
            if (!Any || Time.time < beatAt) return;
            beatAt = Time.time + 1f;
            around = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc != null && npc.gameObject.scene == place && DungeonClear.Combatant(npc))
                .Select(npc => npc.GetComponent<Character>()).Where(one => one != null && one.Alive && one.MyStats != null && one.MyStats.CurrentMaxHP > 0).ToList();
            foreach (var gone in Foes.Keys.Where(one => one == null).ToArray()) Foes.Remove(gone);
            if (!Champions.Owner) return;
            foreach (var foe in around)
            {
                var curses = On(foe);
                if ((curses & (Curse.Mending | Curse.Stormbound)) == 0) continue;
                var target = foe.MyNPC?.CurrentAggroTarget;
                var state = Of(foe);
                if (target == null || !target.Alive) { state.StormAt = 0f; continue; }
                if ((curses & Curse.Mending) != 0 && foe.MyStats.CurrentHP < foe.MyStats.CurrentMaxHP && Time.time - state.HitAt >= MendingRest) Mend(foe, MendingShare);
                if ((curses & Curse.Stormbound) == 0) continue;
                // Some seconds into its fight, and never several at once from a crowd.
                if (state.StormAt == 0f) state.StormAt = Time.time + UnityEngine.Random.Range(2f, StormEvery);
                if (Time.time < state.StormAt || Time.time < nextStorm || Vector3.Distance(foe.transform.position, target.transform.position) > 40f) continue;
                state.StormAt = Time.time + StormEvery;
                nextStorm = Time.time + StormGap;
                Drop(foe, target.transform.position, StormRadius, StormDelay, StormPercent, "lightning");
            }
        }

        private static void Mend(Character foe, float share) => foe.MyStats.HealMe(Math.Max(1, Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * share)));

        // --- Hits -----------------------------------------------------------------------------------------------------------

        private static void BeforePhysical(Character __instance, ref int __0, GameData.DamageType __2, Character __3, ref int __6) => Change(__instance, __3, __2, ref __0, ref __6);
        private static void BeforeMagic(Character __instance, ref int __0, GameData.DamageType __2, Character __3, ref int __5) => Change(__instance, __3, __2, ref __0, ref __5);

        // How much harder this enemy hits this target now.
        internal static float Dealt(Character foe, Character target)
        {
            var curses = On(foe);
            if (curses == Curse.None) return 1f;
            float factor = 1f;
            if ((curses & Curse.Escalating) != 0) factor += Mathf.Min(EscalatingMost, EscalatingStep * Mathf.Floor(DungeonRuns.Elapsed / 60f));
            if ((curses & Curse.Merciless) != 0 && target?.MyStats != null && target.MyStats.CurrentHP < target.MyStats.CurrentMaxHP * MercilessBelow) factor *= MercilessDamage;
            if ((curses & Curse.Grudging) != 0 && Foes.TryGetValue(foe, out var state)) factor *= 1f + Mathf.Min(GrudgeMost, GrudgeStep * state.Grudge);
            if ((curses & Curse.Ambushing) != 0 && !(Foes.TryGetValue(foe, out var seen) && seen.Struck)) factor *= AmbushDamage;
            return factor;
        }

        // The share of a hit its curses let through, for real hits and for the damage shown on spells and skills. What depends on
        // the hits before (Flickering, Adaptive) is only in the real ones.
        internal static float Taken(Character foe)
        {
            var curses = On(foe);
            if (curses == Curse.None || foe.MyStats == null) return 1f;
            float factor = 1f;
            if ((curses & Curse.Stalwart) != 0 && foe.MyStats.CurrentHP > foe.MyStats.CurrentMaxHP * StalwartAbove) factor *= StalwartDamage;
            if ((curses & Curse.Packbound) != 0) factor *= 1f - PackStep * Math.Min(PackMost, Others(foe, PackRadius).Count());
            return factor;
        }

        private static void Change(Character target, Character attacker, GameData.DamageType kind, ref int damage, ref int baseDamage)
        {
            if (damage <= 0 || target == null || target == attacker || TierBossMechanics.Resolving || !Any || !Champions.Owner) return;
            Curse theirs = On(attacker), its = On(target);
            if (theirs == Curse.None == (its == Curse.None)) return;
            float factor;
            if (theirs != Curse.None) factor = Dealt(attacker, target);
            else
            {
                factor = Taken(target);
                var state = Of(target);
                state.HitAt = Time.time;
                if ((its & Curse.Adaptive) != 0)
                {
                    state.Same = state.Hits > 0 && state.Kind == kind ? Math.Min(AdaptiveMost, state.Same + 1) : 0;
                    state.Kind = kind;
                    factor *= 1f - AdaptiveStep * state.Same;
                }
                state.Hits++;
                if ((its & Curse.Flickering) != 0 && state.Hits % FlickerEvery == 0) factor = 0f;
            }
            if (factor == 1f) return;
            damage = Math.Max(1, Mathf.RoundToInt(damage * factor));
            baseDamage = Mathf.RoundToInt(baseDamage * factor);
        }

        private static void AfterHit(Character __instance, int __result, Character __3)
        {
            if (__result <= 0 || __instance == null || __3 == null || __3 == __instance || TierBossMechanics.Resolving || !Any) return;
            Curse theirs = On(__3), its = On(__instance);
            if (theirs == Curse.None == (its == Curse.None)) return;
            if (theirs != Curse.None)
            {
                Of(__3).Struck = true;
                var hurt = __instance.MyStats;
                if (hurt == null || __instance.Invulnerable) return;
                if ((theirs & Curse.Withering) != 0) Withered[__instance] = Time.time + WitherSeconds;
                if ((theirs & Curse.Numbing) != 0) Numbed[__instance] = Time.time + NumbSeconds;
                if ((theirs & Curse.Draining) != 0) hurt.ReduceMana(Mathf.RoundToInt(hurt.GetCurrentMaxMana() * ManaShare));
                return;
            }
            var foe = __instance;
            if ((its & Curse.Thorned) != 0) Prick(__3);
            if ((its & Curse.Undying) == 0 || !Champions.Owner || !foe.Alive || foe.MyStats == null || foe.MyStats.CurrentHP <= 0 || foe.MyStats.CurrentHP >= foe.MyStats.CurrentMaxHP * UndyingBelow) return;
            var state = Of(foe);
            if (state.Recovered) return;
            state.Recovered = true;
            Mend(foe, UndyingHeal);
            KeystoneVisuals.GroundPulse(foe.transform.position, new Color(.45f, 1f, .5f), 2f, KeystoneParticles.Motion.Impact);
        }

        // Quick attacks and damage over time cost no more than slow, heavy ones.
        private static void Prick(Character attacker)
        {
            var stats = attacker.MyStats;
            if (stats == null || attacker.Invulnerable || Pricked.TryGetValue(attacker, out float until) && Time.time < until) return;
            Pricked[attacker] = Time.time + ThornsPause;
            int floor = Mathf.CeilToInt(stats.CurrentMaxHP * ThornsFloor);
            if (stats.CurrentHP > floor) stats.CurrentHP = Math.Max(floor, stats.CurrentHP - Math.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * ThornsCost)));
        }

        private static bool Under(Dictionary<Character, float> marks, Stats stats) => marks.Count > 0 && stats.Myself != null && marks.TryGetValue(stats.Myself, out float until) && Time.time < until;
        private static void WitherHeal(Stats __instance, ref int __0) { if (__0 > 1 && Under(Withered, __instance)) __0 = Mathf.RoundToInt(__0 * WitheredHealing); }
        private static void WitherSpellHeal(Stats __instance, ref int __1) { if (__1 > 1 && Under(Withered, __instance)) __1 = Mathf.RoundToInt(__1 * WitheredHealing); }
        private static void NumbMain(Stats __instance) { if (Under(Numbed, __instance)) MainDelay(__instance) *= NumbedDelay; }
        private static void NumbOff(Stats __instance) { if (Under(Numbed, __instance)) OffDelay(__instance) *= NumbedDelay; }

        // --- Deaths ---------------------------------------------------------------------------------------------------------

        internal static void FoeDied(Character dead)
        {
            if (dead == null || !Any || !Champions.Owner) return;
            var state = Of(dead);
            if (state.Died) return;
            state.Died = true;
            var curses = On(dead);
            if (Champions.IsSplit(dead.MyNPC) || dead.MyNPC == null || !DungeonClear.Combatant(dead.MyNPC)) return;
            foreach (var foe in Others(dead, Near).ToArray())
            {
                if ((curses & Curse.Vengeful) != 0) Mend(foe, VengefulHeal);
                if (Has(foe, Curse.Grudging)) Of(foe).Grudge++;
            }
            if ((curses & Curse.Volatile) != 0) Drop(dead, dead.transform.position, VolatileRadius, VolatileDelay, VolatilePercent, "explosion");
        }

        // --- Explosions and lightning: a circle to leave in time --------------------------------------------------------------

        internal static int Warnings => Bombs.Count;

        private static void Drop(Character from, Vector3 at, float radius, float delay, int percent, string name)
        {
            Add(from, at, radius, delay, percent, name);
            if (!CoopInvites.Running) return;
            string zone = SceneManager.GetActiveScene().name;
            string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
            foreach (string friend in DungeonClear.PlayersHere(zone)) CoopTrade.SendZone(friend, "CURSE", zone, F(at.x), F(at.y), F(at.z), F(radius), F(delay), percent, name);
        }

        // A map's haunted ground.
        internal static void Erupt(Vector3 at) { if (Champions.Owner) Drop(null, at, 4f, 2.2f, 14, "explosion"); }

        private static void Add(Character from, Vector3 at, float radius, float delay, int percent, string name) =>
            Bombs.Add(new Bomb { From = from, At = at, Radius = radius, Delay = delay, Resolve = Time.time + delay, Percent = percent, Name = name });

        internal static void Receive(string[] parts)
        {
            if (parts.Length < 9 || parts[1] != SceneManager.GetActiveScene().name || CoopDifficulty.CheckZoneOwner()) return;
            var numbers = new float[6];
            for (int i = 0; i < 6; i++) if (!float.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return;
            Add(null, new Vector3(numbers[0], numbers[1], numbers[2]), Mathf.Clamp(numbers[3], 1f, 10f), Mathf.Clamp(numbers[4], 1f, 10f), Mathf.Clamp(Mathf.RoundToInt(numbers[5]), 0, 50),
                parts[8] == "lightning" ? "lightning" : "explosion");
        }

        private static void TickBombs(Stats player)
        {
            for (int i = Bombs.Count - 1; i >= 0; i--)
            {
                var bomb = Bombs[i];
                var color = bomb.Name == "lightning" ? Storm : Danger;
                if (Time.time < bomb.Resolve)
                {
                    if (Time.time < bomb.NextRing) continue;
                    bomb.NextRing = Time.time + .4f;
                    float progress = Mathf.Clamp01(1f - (bomb.Resolve - Time.time) / bomb.Delay);
                    KeystoneVisuals.Ring(bomb.At + Vector3.up * .1f, bomb.Radius, Danger);
                    KeystoneVisuals.Ring(bomb.At + Vector3.up * .1f, Mathf.Max(.4f, bomb.Radius * progress), Color.Lerp(color, Color.white, .35f));
                    continue;
                }
                Bombs.RemoveAt(i);
                KeystoneVisuals.GroundPulse(bomb.At, color, bomb.Radius, KeystoneParticles.Motion.Impact);
                var me = player.Myself;
                if (me == null || !me.Alive || me.Invulnerable || Flat(me.transform.position - bomb.At) > bomb.Radius) continue;
                int before = player.CurrentHP;
                TierBossMechanics.Blow(player, bomb.Percent, bomb.From != null ? bomb.From : me);
                // Resistances can lower it.
                if (player.CurrentHP < before) UpdateSocialLog.LogAdd($"The {bomb.Name} hits you for {before - player.CurrentHP}.", "red");
            }
        }
    }
}
