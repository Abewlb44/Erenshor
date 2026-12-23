using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Dungeon twists: every dungeon has a modifier for the day, and a bonus that goes with it. They change at midnight UTC and
    // are the same for everyone, in normal mode and on every Heroic Tier.
    internal static class DungeonTwists
    {
        internal enum Twist { None, Brutal, Fortified, Relentless, Bloodthirsty, Tyrannical, Desperate }

        internal const float BrutalDamage = 1.2f, FortifiedDamage = .8f, RelentlessDelay = .8f, RelentlessExperience = .3f, BloodHeal = .01f, GearFactor = 1.5f,
            TyrantDamage = 1.15f, TyrantGuard = .8f, SignatureFactor = 2f, DesperateBelow = .3f, DesperateDamage = 1.35f;
        // The last three pay in dungeon gear, so only dungeons with gear of their own have them.
        private static readonly Twist[] Everywhere = { Twist.Brutal, Twist.Fortified, Twist.Relentless };
        private static readonly Twist[] WithGear = { Twist.Brutal, Twist.Bloodthirsty, Twist.Fortified, Twist.Tyrannical, Twist.Relentless, Twist.Desperate };

        private static readonly DateTime Epoch = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly AccessTools.FieldRef<Character, int> Experience = AccessTools.FieldRefAccess<Character, int>("xp");
        private static readonly AccessTools.FieldRef<Stats, float> AttackDelay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
        // The dungeon's enemies, and whether each is a boss.
        private static readonly Dictionary<Character, bool> Foes = new Dictionary<Character, bool>();
        private static int scene;
        private static float scanAt;
        private static bool announced;
        // Kept for the whole visit, even past midnight. In co-op it is the zone owner's.
        private static long day;
        private static Twist active;
        // The live test chooses the twist.
        internal static Twist? Forced;

        internal static long Today => (long)Math.Floor((DateTime.UtcNow - Epoch).TotalDays);
        internal static Twist Active => active;
        // Every twist in force, one bit each: the day's, or the ones chosen for a dungeon run.
        internal static int Mask { get; private set; }
        internal static int Bit(Twist twist) => twist == Twist.None ? 0 : 1 << ((int)twist - 1);
        private static bool Has(Twist twist) => (Mask & Bit(twist)) != 0;
        internal static Twist[] Choices(string zone) => DungeonLoot.HasTable(zone) ? WithGear : Everywhere;
        internal static int MaskFor(string zone) => Choices(zone).Sum(Bit);
        internal static string Names(int mask) => string.Join(", ", WithGear.Where(twist => (mask & Bit(twist)) != 0));
        internal static long Day => day;

        internal static Twist For(string zone, long when)
        {
            // A first character's tomb has none in normal mode.
            if (!DungeonClear.IsDungeon(zone) || zone == DungeonLoot.IslandTombScene && HeroicRewards.ActiveTier == 0) return Twist.None;
            var choices = DungeonLoot.HasTable(zone) ? WithGear : Everywhere;
            long index = (DungeonContracts.StableHash(zone) & 0x7fffffff) + when;
            return choices[(int)((index % choices.Length + choices.Length) % choices.Length)];
        }

        internal static string Describe(Twist twist) => twist switch
        {
            Twist.Brutal => "Enemies hit 20% harder, but champions are twice as common.",
            Twist.Fortified => "Enemies take 20% less damage, but carry twice the gold.",
            Twist.Relentless => "Enemies attack 20% faster, but give 30% more experience.",
            Twist.Bloodthirsty => "Enemies heal when they hit, but drop dungeon gear 50% more often.",
            Twist.Tyrannical => "Bosses hit 15% harder and take 20% less damage, but drop class signatures twice as often.",
            Twist.Desperate => "Enemies below 30% health hit 35% harder, but the clear chest holds an extra dungeon piece.",
            _ => ""
        };

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(DungeonTwists), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)), prefix: Hook(nameof(BeforePhysical)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), prefix: Hook(nameof(BeforeMagic)), postfix: Hook(nameof(AfterHit)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }), postfix: Hook(nameof(Quicken)));
        }

        internal static void Tick()
        {
            var place = SceneManager.GetActiveScene();
            if (GameData.PlayerStats == null || GameData.Zoning || GameData.InCharSelect || !DungeonClear.IsDungeon(place.name))
            {
                if (scene != 0) { Foes.Clear(); scene = 0; active = Twist.None; }
                Mask = 0;
                return;
            }
            if (scene != place.handle)
            {
                Foes.Clear();
                scene = place.handle;
                day = Today;
                active = Forced ?? For(place.name, day);
                announced = false;
                scanAt = Time.unscaledTime + 1.5f;
            }
            var chosen = DungeonRuns.Mask(place);
            Mask = chosen ?? Bit(active);
            if (Mask == 0 || Time.unscaledTime < scanAt) return;
            scanAt = Time.unscaledTime + 2f;
            if (!announced && chosen == null)
            {
                announced = true;
                UpdateSocialLog.LogAdd($"Today's twist: {active}. {Describe(active)}", "yellow");
            }
            Scan(place);
        }

        private static void Scan(Scene place)
        {
            foreach (var gone in Foes.Keys.Where(character => character == null).ToArray()) Foes.Remove(gone);
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc == null || npc.gameObject.scene != place) continue;
                var character = npc.GetComponent<Character>();
                if (character?.MyStats == null || character.MyNPC == null || !character.Alive || character.MyStats.CurrentMaxHP <= 0 || Foes.ContainsKey(character)
                    || !DungeonClear.Combatant(npc)) continue;
                Foes[character] = DungeonClear.Boss(npc, place.name);
                // Each game awards its own player.
                if (Has(Twist.Relentless)) Experience(character) += Mathf.RoundToInt(RelentlessExperience * Champions.NormalExperience(character));
            }
        }

        // The live test changes the twist inside a dungeon.
        internal static void Force(Twist? twist) { Forced = twist; scene = 0; }

        // The zone owner's twist, when a visit spans midnight.
        internal static void Follow(string zone, long when)
        {
            if (when <= 0 || when == day || Math.Abs(when - Today) > 1 || scene != SceneManager.GetActiveScene().handle || Forced.HasValue) return;
            day = when;
            var theirs = For(zone, day);
            if (theirs == active) return;
            active = theirs;
            announced = false;
        }

        // --- The twist (on the game that runs the enemies) ----------------------------------------------------------------

        private static void BeforePhysical(Character __instance, ref int __0, Character __3, ref int __6) => Change(__instance, __3, ref __0, ref __6);
        private static void BeforeMagic(Character __instance, ref int __0, Character __3, ref int __5) => Change(__instance, __3, ref __0, ref __5);

        // The share of a hit that the twist and the run's curses let through to this enemy.
        internal static float Taken(Character target)
        {
            if (Mask == 0 || target is null || !Foes.TryGetValue(target, out bool boss)) return 1f;
            float factor = DungeonTrials.EnemyTaken(target);
            if (Has(Twist.Fortified)) factor *= FortifiedDamage;
            if (Has(Twist.Tyrannical) && boss) factor *= TyrantGuard;
            return factor;
        }

        private static void Change(Character target, Character attacker, ref int damage, ref int baseDamage)
        {
            if (Mask == 0 || Foes.Count == 0 || damage <= 0 || !Champions.Owner || TierBossMechanics.Resolving) return;
            bool boss = false, attacks = attacker != null && Foes.TryGetValue(attacker, out boss), attacked = target != null && Foes.TryGetValue(target, out bool _);
            if (attacks == attacked) return;
            float factor = 1f;
            if (attacks)
            {
                factor *= DungeonTrials.EnemyDamage(target);
                if (Has(Twist.Brutal)) factor *= BrutalDamage;
                if (Has(Twist.Tyrannical) && boss) factor *= TyrantDamage;
                if (Has(Twist.Desperate) && attacker.MyStats.CurrentHP < attacker.MyStats.CurrentMaxHP * DesperateBelow) factor *= DesperateDamage;
            }
            else
            {
                factor *= Taken(target);
            }
            if (factor == 1f) return;
            damage = Math.Max(1, Mathf.RoundToInt(damage * factor));
            baseDamage = Mathf.RoundToInt(baseDamage * factor);
        }

        internal static bool Knows(Character foe) => foe != null && Foes.ContainsKey(foe);

        // A dungeon contract's curse: the dead enemy's friends recover.
        internal static void HealNear(Character dead, float radius, float share)
        {
            if (dead == null || !Foes.ContainsKey(dead)) return;
            foreach (var foe in Foes.Keys.Where(one => one != null && one != dead && one.Alive && one.MyStats != null && Vector3.Distance(one.transform.position, dead.transform.position) <= radius).ToArray())
                foe.MyStats.HealMe(Math.Max(1, Mathf.RoundToInt(foe.MyStats.CurrentMaxHP * share)));
        }

        private static void AfterHit(Character __instance, int __0, Character __3)
        {
            if (!Has(Twist.Bloodthirsty) || __0 <= 0 || __3 == null || __instance == null || __3 == __instance || !Champions.Owner || __instance.Invulnerable
                || TierBossMechanics.Resolving || !__3.Alive || !Foes.ContainsKey(__3) || Foes.ContainsKey(__instance)) return;
            __3.MyStats.HealMe(Math.Max(1, Mathf.RoundToInt(__3.MyStats.CurrentMaxHP * BloodHeal)));
        }

        private static void Quicken(Stats __instance)
        {
            if (Has(Twist.Relentless) && Champions.Owner && __instance.Myself != null && Foes.ContainsKey(__instance.Myself)) AttackDelay(__instance) *= RelentlessDelay;
        }

        // --- The bonus ------------------------------------------------------------------------------------------------------

        internal static float ChampionChance(float usual) => Has(Twist.Brutal) ? usual * 2f : usual;
        internal static float GearChance(float usual) => Has(Twist.Bloodthirsty) ? Mathf.Min(1f, usual * GearFactor) : usual;
        internal static float SignatureChance(float usual) => Has(Twist.Tyrannical) ? Mathf.Min(1f, usual * SignatureFactor) : usual;

        internal static void EnrichGold(Character defeated, LootTable loot)
        {
            if (Has(Twist.Fortified) && loot.MyGold > 0 && DungeonClear.IsDungeon(defeated.gameObject.scene.name)) loot.MyGold *= 2;
        }

        // The extra piece in the clear chest.
        internal static Item ChestPiece(string zone, int tier)
        {
            if (!Has(Twist.Desperate)) return null;
            var player = GameData.PlayerStats;
            if (tier < 1) return DungeonLoot.RandomLevelPiece(zone, player);
            var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).OrderBy(_ => UnityEngine.Random.value);
            return slots.Select(slot => DungeonContracts.RewardFor(zone, slot, tier, player, UnityEngine.Random.Range(1, 100000), player.Level, DungeonContracts.Grade.Medium))
                .FirstOrDefault(DungeonLoot.IsDungeonGear);
        }
    }
}
