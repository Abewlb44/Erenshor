using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Every Heroic Tier is a world of its own, in dungeons and outdoors. A world has one law: a danger in every fight, and a way
    // to turn it on the enemies. It also has its own light, and bosses fight with other moves (TierBossMechanics.KitAt).
    // Tier 10 joins two of the nine, others every day. Using a law fills the deed of the visit, paid once a day in each area.
    // Raids keep to their own rules. In co-op each game plays the law for its own player.
    internal static class TierWorlds
    {
        [Flags]
        internal enum Law { None = 0, Souls = 1, Moon = 2, Winter = 4, Storm = 8, Eclipse = 16, Sworn = 32, Glass = 64, Time = 128, Fire = 256 }

        internal const int SoulsNeeded = 8, DeedNeeded = 12, StormHits = 12;
        internal const float SoulLasts = 15f, SoulReach = 2.5f, SoulHeal = .03f, SoulDamage = 1.2f, SoulSeconds = 10f,
            MoonEvery = 150f, MoonLasts = 40f, MoonHurt = 1.2f, MoonHeal = .04f, MoonGold = 6f,
            IceEvery = 12f, IceDelay = 2.5f, IceRadius = 4f, IceDamage = 1.25f, IceLasts = 6f,
            StormHold = 6f, StormShare = .8f, StormReach = 7f,
            LightEvery = 16f, LightLasts = 9f, LightRadius = 4f, LightDamage = 1.2f, DarkHurt = 1.15f,
            SwornStep = .05f, SwornMost = 1f, SwornPower = 1.2f, SwornSeconds = 60f,
            GlassEvery = 18f, GlassLasts = 4f, GlassReturn = .02f, GlassPause = .4f, GlassShare = 1.2f, GlassReach = 7f,
            TimeNow = .6f, TimeOwed = .55f, TimeDelay = 4f, TimeFloor = .1f,
            HeatHit = .05f, HeatCool = .12f, HeatDamage = .3f, HeatHurt = .2f, FireShare = 1.5f, FireReach = 8f;
        internal const int IcePercent = 12, StormPercent = 10, FirePercent = 12;

        internal sealed class World
        {
            internal string Name, Danger, Edge;
            internal Law Law;
            internal Color Light;
        }

        private static readonly World[] Worlds =
        {
            new World { Name = "The Restless World", Law = Law.Souls, Light = new Color(.55f, .95f, .85f),
                Danger = "The dead leave their souls behind, and they fade after 15 seconds.",
                Edge = "Walk through one to heal 3% health. Eight of them make you deal 20% more damage for 10 seconds." },
            new World { Name = "The Blood Moon", Law = Law.Moon, Light = new Color(1f, .38f, .34f),
                Danger = "Every few minutes a red moon rises for 40 seconds and enemies hit you 20% harder.",
                Edge = "Each kill under it heals 4% health and pays extra gold." },
            new World { Name = "The Long Winter", Law = Law.Winter, Light = new Color(.55f, .8f, 1f),
                Danger = "In a fight, ice breaks out under your feet: leave the circle or lose 12% health.",
                Edge = "Enemies caught in it turn brittle and take 25% more damage from you for 6 seconds." },
            new World { Name = "The Endless Storm", Law = Law.Storm, Light = new Color(.72f, .62f, 1f),
                Danger = "Every twelfth hit fills you with lightning. Hold it for 6 seconds and it burns 10% of your health.",
                Edge = "Hit a different enemy to pass it on: it strikes that enemy and all around it." },
            new World { Name = "The Long Eclipse", Law = Law.Eclipse, Light = new Color(.5f, .46f, .72f),
                Danger = "In the dark, enemies hit you 15% harder.",
                Edge = "Circles of light open during fights. Inside one you are safe from the dark and deal 20% more damage." },
            new World { Name = "The Sworn Hunt", Law = Law.Sworn, Light = new Color(1f, .66f, .36f),
                Danger = "One enemy in the area has sworn to kill you. It hits 5% harder for every other enemy you defeat, up to twice as hard.",
                Edge = "The longer you wait, the more gold it carries. Killing it heals you and gives 20% more damage for a minute." },
            new World { Name = "The Glass World", Law = Law.Glass, Light = new Color(.78f, .95f, 1f),
                Danger = "Enemies turn to glass for 4 seconds. Hitting one then cuts you for 2% health.",
                Edge = "Leave it alone and it shatters over itself and everyone near it. Turn to another enemy meanwhile." },
            new World { Name = "Broken Time", Law = Law.Time, Light = new Color(1f, .9f, .6f),
                Danger = "Only 60% of a hit reaches you at once. Another 55% follows 4 seconds later.",
                Edge = "Every kill undoes all the pain still on its way." },
            new World { Name = "The Burning World", Law = Law.Fire, Light = new Color(1f, .5f, .25f),
                Danger = "Each hit you land adds heat: up to 30% more damage from you, and 20% more to you. At full heat you erupt for 12% of your health.",
                Edge = "The eruption burns every enemy near you. Stop attacking to cool down." }
        };
        internal static IEnumerable<World> All => Worlds;
        private static readonly World Meeting = new World { Name = "Where Worlds Meet", Light = new Color(.95f, .8f, 1f) };

        // The live test chooses the laws, and an area without fights to disturb them.
        internal static Law? Forced;
        internal static bool PausedForTest;

        internal static Law LawsFor(string zone, int tier, long day)
        {
            if (tier < 1) return Law.None;
            if (tier <= Worlds.Length) return Worlds[tier - 1].Law;
            long mix = (DungeonContracts.StableHash(zone) & 0x7fffffff) + day;
            int first = (int)(mix % 9), second = (first + 1 + (int)(mix / 9 % 8)) % 9;
            return Worlds[first].Law | Worlds[second].Law;
        }

        internal static string NameOf(int tier) => tier < 1 ? "" : tier <= Worlds.Length ? Worlds[tier - 1].Name : Meeting.Name;
        internal static string Describe(int tier) => tier < 1 ? "" : tier <= Worlds.Length ? Worlds[tier - 1].Danger + " " + Worlds[tier - 1].Edge
            : "Two of the nine worlds before it meet in every area, others each day.";
        internal static string[] Journal(int tier, string zone) => tier <= Worlds.Length ? new[] { Worlds[tier - 1].Danger, Worlds[tier - 1].Edge }
            : new[] { Describe(tier) }.Concat(Of(LawsFor(zone, tier, DungeonTwists.Today)).Select(world => $"{world.Name}: {world.Danger} {world.Edge}")).ToArray();
        private static IEnumerable<World> Of(Law laws) => Worlds.Where(world => (laws & world.Law) != 0);

        private sealed class Foe
        {
            internal bool Common, Dead;
            internal float BrittleUntil, GlassUntil;
            internal bool Struck;
        }
        private sealed class Soul { internal Vector3 At; internal float Until, Shown; }
        private sealed class Circle { internal Vector3 At; internal float Until, Shown, Radius; }

        private static readonly Dictionary<Character, Foe> Foes = new Dictionary<Character, Foe>();
        private static readonly List<Soul> souls = new List<Soul>();
        private static readonly List<(float At, int Amount)> owed = new List<(float, int)>();
        private static readonly HashSet<string> paid = new HashSet<string>(StringComparer.Ordinal);
        private static string path;
        private static Circle ice, light;
        private static Character sworn, glass, charger;
        private static int scene, tier, gathered, deed, charge, best, swornKills;
        private static bool announced, moon, working;
        private static float scanAt, began, hauntUntil, iceAt, lightAt, chargedAt, swornAt, swornUntil, swornShown, glassAt, cutAt, heat, heatAt, moonShown;
        internal static Law Laws { get; private set; }

        private static bool Has(Law law) => (Laws & law) != 0;
        private static Character Me => GameData.PlayerStats != null ? GameData.PlayerStats.Myself : null;
        private static bool Place(string zone) => DungeonClear.IsDungeon(zone) || DungeonClear.IsOutdoor(zone);

        private static void Forget()
        {
            Foes.Clear(); souls.Clear(); owed.Clear();
            ice = light = null;
            sworn = glass = charger = null;
            gathered = deed = charge = best = swornKills = 0;
            announced = moon = working = false;
            hauntUntil = chargedAt = swornUntil = swornShown = cutAt = heat = heatAt = moonShown = 0f;
            began = Time.time;
            iceAt = Time.time + 5f; lightAt = Time.time + 3f; glassAt = Time.time + 8f; swornAt = Time.time + 6f;
            scanAt = 0f;
        }

        // --- The visit --------------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !Place(active.name))
            {
                if (scene != 0) { scene = 0; Laws = Law.None; Forget(); }
                return;
            }
            int now = HeroicRewards.ActiveTier;
            var laws = PausedForTest ? Law.None : Forced ?? LawsFor(active.name, now, DungeonTwists.Today);
            // Midnight does not change the laws of a visit.
            if (scene != active.handle || tier != now || Forced != null && laws != Laws || PausedForTest)
            {
                scene = active.handle; tier = now; Laws = laws;
                Forget();
            }
            if (Laws == Law.None) return;
            Load(player);
            if (!announced && Time.time - began > 3f)
            {
                announced = true;
                TierBossMechanics.Announce(NameOf(tier), Color.Lerp(LightOf(tier), Color.white, .3f));
                foreach (var world in Of(Laws)) UpdateSocialLog.LogAdd($"{world.Name}. {world.Danger} {world.Edge}", "yellow");
            }
            if (Time.time >= scanAt) { scanAt = Time.time + .5f; Scan(active); }
            if (!player.Myself.Alive) { owed.Clear(); charge = 0; chargedAt = 0f; heat = 0f; return; }
            try { Rule(player, player.Myself); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier world: " + exception); }
        }

        private static void Scan(Scene active)
        {
            foreach (var gone in Foes.Keys.Where(foe => foe == null).ToArray()) Foes.Remove(gone);
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc.gameObject.scene != active || !(npc.GetComponent<Character>() is Character foe) || !foe.Alive || foe.MyStats == null || !DungeonClear.Combatant(npc)) continue;
                bool common = !DungeonClear.Boss(npc, active.name) && !Champions.IsChampion(foe) && !Champions.IsSecret(foe) && !Champions.IsWorld(foe);
                if (!Foes.TryGetValue(foe, out var state)) Foes[foe] = state = new Foe();
                state.Common = common;
                // A corpse that got up again.
                state.Dead = false;
            }
        }

        private static float Flat(Vector3 offset) { offset.y = 0f; return offset.magnitude; }
        private static Vector3 Chest(Character one) => one.transform.position + Vector3.up * 1.2f;
        private static bool Living(Character foe) => foe != null && foe.Alive && !foe.Invulnerable && foe.MyStats != null && foe.MyStats.CurrentHP > 0;
        // A law never wakes enemies that do not fight yet.
        private static bool Fights(Character foe) => Living(foe) && foe.MyNPC != null && foe.MyNPC.CurrentAggroTarget != null;
        private static Character[] Around(Vector3 at, float reach) => Foes.Keys.Where(foe => Fights(foe) && Vector3.Distance(foe.transform.position, at) <= reach).ToArray();
        private static int Part(double amount, float share) => (int)Math.Min(1000000000d, Math.Max(1d, Math.Round(amount * share)));

        private static void Strike(Character foe, int amount, GameData.DamageType type, string name)
        {
            if (!Living(foe) || amount <= 0) return;
            working = true;
            try { BossBoons.Quietly(() => FusionGameplay.BoonHit(foe, amount, type, name)); }
            finally { working = false; }
            Struck?.Invoke(name, foe, amount);
        }
        // For the live test.
        internal static Action<string, Character, int> Struck;

        private static void Heal(Stats player, float share) => player.HealMe(Mathf.Max(1, Mathf.RoundToInt(player.CurrentMaxHP * share)));

        private static void Pain(Stats player, int percent, string what)
        {
            int before = player.CurrentHP;
            TierBossMechanics.Blow(player, percent, player.Myself);
            if (player.CurrentHP < before) UpdateSocialLog.LogAdd($"{what} hits you for {before - player.CurrentHP}.", "red");
        }

        // --- The laws ---------------------------------------------------------------------------------------------------------

        private static void Rule(Stats player, Character me)
        {
            var spot = me.transform.position;
            bool fighting = GameData.InCombat;
            if (Has(Law.Souls)) TickSouls(player, spot);
            if (Has(Law.Moon))
            {
                bool up = MoonAt(Time.time - began);
                if (up != moon)
                {
                    moon = up;
                    TierBossMechanics.Announce(up ? "The Blood Moon rises" : "The Blood Moon sets", Worlds[1].Light);
                }
                if (moon && fighting && Time.time >= moonShown) { moonShown = Time.time + 2f; KeystoneVisuals.Ring(spot + Vector3.up * .1f, 1.2f, Worlds[1].Light); }
            }
            if (Has(Law.Winter)) TickIce(player, spot, fighting);
            if (Has(Law.Storm) && chargedAt > 0f && Time.time - chargedAt > StormHold)
            {
                chargedAt = 0f; charge = 0;
                KeystoneVisuals.GroundPulse(spot, Worlds[3].Light, 2f, KeystoneParticles.Motion.Impact);
                Pain(player, StormPercent, "The lightning you held");
            }
            if (Has(Law.Eclipse)) TickLight(spot, fighting);
            if (Has(Law.Sworn)) TickSworn(spot);
            if (Has(Law.Glass)) TickGlass(fighting);
            if (Has(Law.Time)) TickTime(player);
            if (Has(Law.Fire) && heat > 0f && Time.time - heatAt > 2f) heat = Mathf.Max(0f, heat - HeatCool * Time.deltaTime);
        }

        // The first moon comes after a minute.
        private static bool MoonAt(float since) => since > 60f && (since - 60f) % MoonEvery < MoonLasts;

        private static void TickSouls(Stats player, Vector3 spot)
        {
            for (int i = souls.Count - 1; i >= 0; i--)
            {
                var soul = souls[i];
                if (Time.time > soul.Until) { souls.RemoveAt(i); continue; }
                if (Flat(spot - soul.At) <= SoulReach && Mathf.Abs(spot.y - soul.At.y) < 4f)
                {
                    souls.RemoveAt(i);
                    KeystoneVisuals.StarlightTrail(soul.At + Vector3.up, Chest(player.Myself), Worlds[0].Light);
                    Heal(player, SoulHeal);
                    if (++gathered < SoulsNeeded) continue;
                    gathered = 0;
                    hauntUntil = Time.time + SoulSeconds;
                    KeystoneVisuals.Wave(spot + Vector3.up * .6f, 5f, Worlds[0].Light, .3f, .6f);
                    TierBossMechanics.Announce("The dead fight with you", Worlds[0].Light);
                    Deed(3);
                }
                else if (Time.time >= soul.Shown)
                {
                    soul.Shown = Time.time + .8f;
                    KeystoneVisuals.Ring(soul.At + Vector3.up * .9f, .45f, Worlds[0].Light);
                }
            }
        }

        private static void TickIce(Stats player, Vector3 spot, bool fighting)
        {
            var color = Worlds[2].Light;
            if (ice == null)
            {
                if (!fighting || Time.time < iceAt) return;
                iceAt = Time.time + IceEvery;
                ice = new Circle { At = spot, Radius = IceRadius, Until = Time.time + IceDelay };
                return;
            }
            if (Time.time < ice.Until)
            {
                if (Time.time < ice.Shown) return;
                ice.Shown = Time.time + .4f;
                KeystoneVisuals.Ring(ice.At + Vector3.up * .1f, ice.Radius, color);
                KeystoneVisuals.Ring(ice.At + Vector3.up * .1f, Mathf.Max(.4f, ice.Radius * (1f - (ice.Until - Time.time) / IceDelay)), Color.white);
                return;
            }
            var at = ice.At;
            ice = null;
            KeystoneVisuals.GroundPulse(at, color, IceRadius, KeystoneParticles.Motion.Ice);
            int caught = 0;
            foreach (var foe in Around(at, IceRadius)) { Foes[foe].BrittleUntil = Time.time + IceLasts; caught++; }
            if (Flat(spot - at) <= IceRadius) Pain(player, IcePercent, "The ice");
            else if (caught > 0) Deed(2);
        }

        private static void TickLight(Vector3 spot, bool fighting)
        {
            if (light != null && Time.time > light.Until) light = null;
            if (light == null)
            {
                if (!fighting || Time.time < lightAt) return;
                lightAt = Time.time + LightEvery;
                // A few steps away, on ground the player can walk to.
                var side = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * 5f;
                var at = UnityEngine.AI.NavMesh.SamplePosition(spot + side, out var ground, 3f, UnityEngine.AI.NavMesh.AllAreas) && Mathf.Abs(ground.position.y - spot.y) < 2.5f ? ground.position : spot;
                light = new Circle { At = at, Radius = LightRadius, Until = Time.time + LightLasts };
            }
            if (Time.time < light.Shown) return;
            light.Shown = Time.time + .5f;
            KeystoneVisuals.Ring(light.At + Vector3.up * .1f, light.Radius, new Color(1f, .92f, .6f));
            KeystoneVisuals.Bolt(light.At, light.At + Vector3.up * 6f, new Color(1f, .92f, .6f), .12f);
        }

        internal static bool Lit => light != null && Time.time <= light.Until && Me != null && Flat(Me.transform.position - light.At) <= light.Radius;

        private static float SwornGrowth => Mathf.Min(SwornMost, SwornStep * swornKills);

        private static void TickSworn(Vector3 spot)
        {
            // Its death is told a moment after its last health is gone (Died).
            if (!(sworn is null) && sworn != null && Foes.TryGetValue(sworn, out var hunter) && !hunter.Dead && !Living(sworn)) return;
            if (sworn is null || !Living(sworn))
            {
                sworn = null;
                if (Time.time < swornAt) return;
                // Not one of those right here, so that there is a hunt.
                var choices = Foes.Where(pair => pair.Value.Common && !pair.Value.Dead && Living(pair.Key) && !Fights(pair.Key)).Select(pair => pair.Key)
                    .OrderBy(foe => Mathf.Abs(Vector3.Distance(foe.transform.position, spot) - 50f)).Take(5).ToArray();
                if (choices.Length == 0) { swornAt = Time.time + 5f; return; }
                sworn = choices[UnityEngine.Random.Range(0, choices.Length)];
                swornKills = 0;
                UpdateSocialLog.LogAdd($"{Name(sworn)} has sworn to kill you. It grows stronger with every other enemy you defeat.", "red");
            }
            if (Time.time < swornShown || Vector3.Distance(sworn.transform.position, spot) > 45f) return;
            swornShown = Time.time + 1f;
            KeystoneVisuals.Ring(sworn.transform.position + Vector3.up * .1f, 1.5f, Worlds[5].Light);
            KeystoneVisuals.Bolt(sworn.transform.position + Vector3.up * 2.5f, sworn.transform.position + Vector3.up * 9f, Worlds[5].Light, .14f);
        }

        private static string Name(Character foe) => foe.MyNPC != null && !string.IsNullOrEmpty(foe.MyNPC.NPCName) ? foe.MyNPC.NPCName : foe.name;

        private static void TickGlass(bool fighting)
        {
            var color = Worlds[6].Light;
            if (!(glass is null))
            {
                if (!Living(glass) || !Foes.TryGetValue(glass, out var state)) { glass = null; return; }
                if (Time.time < state.GlassUntil)
                {
                    if (Mathf.Repeat(Time.time, .4f) > Time.deltaTime) return;
                    KeystoneVisuals.Ring(Chest(glass), 1.1f, color);
                    KeystoneVisuals.Ring(glass.transform.position + Vector3.up * .1f, 1.3f, color);
                    return;
                }
                var broken = glass;
                glass = null;
                if (state.Struck || best <= 0) return;
                KeystoneVisuals.GroundPulse(broken.transform.position, color, GlassReach, KeystoneParticles.Motion.Impact);
                foreach (var foe in Around(broken.transform.position, GlassReach)) Strike(foe, Part(best, GlassShare), GameData.DamageType.Magic, "Shattering glass");
                Deed(3);
                return;
            }
            if (!fighting || Time.time < glassAt || Me == null) return;
            var target = GameData.PlayerControl?.CurrentTarget;
            if (target == null || !Foes.ContainsKey(target) || !Fights(target)) return;
            glassAt = Time.time + GlassEvery;
            glass = target;
            Foes[glass].GlassUntil = Time.time + GlassLasts;
            Foes[glass].Struck = false;
            KeystoneVisuals.Ring(Chest(glass), 1.6f, color);
            UpdateSocialLog.LogAdd($"{Name(glass)} turns to glass. Do not hit it!", "yellow");
        }

        private static void TickTime(Stats player)
        {
            for (int i = owed.Count - 1; i >= 0; i--)
            {
                if (Time.time < owed[i].At) continue;
                int amount = owed[i].Amount, floor = Mathf.Max(1, Mathf.RoundToInt(player.CurrentMaxHP * TimeFloor));
                owed.RemoveAt(i);
                if (player.Myself.Invulnerable || player.CurrentHP <= floor) continue;
                // It never kills by itself.
                player.CurrentHP = Math.Max(floor, player.CurrentHP - amount);
            }
        }
        internal static int Owed => owed.Sum(one => one.Amount);

        // --- Hits, told by the boons' own hooks ---------------------------------------------------------------------------------

        // Before a hit: what the law makes of it.
        internal static void Before(Character target, Character attacker, bool added, ref int damage, ref int baseDamage)
        {
            if (Laws == Law.None || damage <= 0 || target == null || attacker == null || target == attacker || working) return;
            float factor = 1f;
            if (target == Me)
            {
                if (!Foes.ContainsKey(attacker)) return;
                if (Has(Law.Moon) && moon) factor *= MoonHurt;
                if (Has(Law.Eclipse) && !Lit) factor *= DarkHurt;
                if (Has(Law.Sworn) && attacker == sworn) factor *= 1f + SwornGrowth;
                if (Has(Law.Fire)) factor *= 1f + HeatHurt * heat;
                if (Has(Law.Time)) factor *= TimeNow;
            }
            else
            {
                if (added || attacker != Me && attacker.Master != Me || Me == null || !Foes.TryGetValue(target, out var state)) return;
                if (Has(Law.Souls) && Time.time < hauntUntil) factor *= SoulDamage;
                if (Has(Law.Winter) && Time.time < state.BrittleUntil) factor *= IceDamage;
                if (Has(Law.Eclipse) && Lit) factor *= LightDamage;
                if (Has(Law.Sworn) && Time.time < swornUntil) factor *= SwornPower;
                if (Has(Law.Fire)) factor *= 1f + HeatDamage * heat;
            }
            if (factor == 1f) return;
            damage = (int)Math.Min(2000000000d, Math.Max(1d, Math.Round(damage * (double)factor)));
            baseDamage = (int)Math.Min(2000000000d, Math.Round(baseDamage * (double)factor));
        }

        internal static void After(Character target, Character attacker, bool added, int lost)
        {
            if (Laws == Law.None || lost <= 0 || target == null || attacker == null || working) return;
            var me = Me;
            if (me == null) return;
            if (target == me)
            {
                if (Has(Law.Time) && Foes.ContainsKey(attacker)) owed.Add((Time.time + TimeDelay, Part(lost, TimeOwed / TimeNow)));
                return;
            }
            // Damage over time cannot be held back, so it moves no law.
            if (added || TierBossMechanics.Resolving || FusionGameplay.BoonPeriodic || attacker != me || !Foes.TryGetValue(target, out var state)) return;
            // The hardest hit counts for ten seconds, as for the boons.
            if (lost > best || Time.time > bestAt + 10f) { best = lost; bestAt = Time.time; }
            if (Has(Law.Glass) && target == glass && Time.time < state.GlassUntil)
            {
                state.Struck = true;
                if (Time.time >= cutAt)
                {
                    cutAt = Time.time + GlassPause;
                    var own = me.MyStats;
                    own.CurrentHP = Math.Max(1, own.CurrentHP - Mathf.Max(1, Mathf.RoundToInt(own.CurrentMaxHP * GlassReturn)));
                }
            }
            if (Has(Law.Storm)) Charged(me, target);
            if (Has(Law.Fire)) Heat(me);
        }
        private static float bestAt;

        private static void Charged(Character me, Character target)
        {
            var color = Worlds[3].Light;
            if (chargedAt > 0f)
            {
                if (target == charger) return;
                chargedAt = 0f; charge = 0;
                var at = target.transform.position;
                int amount = Part(best, StormShare);
                KeystoneVisuals.Bolt(Chest(me), Chest(target), color, .25f);
                KeystoneVisuals.GroundPulse(at, color, StormReach * .6f, KeystoneParticles.Motion.Impact);
                foreach (var foe in Around(at, StormReach)) { if (foe != target) KeystoneVisuals.Bolt(Chest(target), Chest(foe), color, .12f); Strike(foe, amount, GameData.DamageType.Magic, "Endless Storm"); }
                Deed(3);
                return;
            }
            if (++charge < StormHits) return;
            // With nobody else to pass it to, it waits.
            if (!Around(me.transform.position, 25f).Any(foe => foe != target)) { charge = StormHits - 1; return; }
            chargedAt = Time.time;
            charger = target;
            KeystoneVisuals.Ring(me.transform.position + Vector3.up * .1f, 1.8f, color);
            TierBossMechanics.Announce("You are charged: hit another enemy!", color);
        }

        private static void Heat(Character me)
        {
            heatAt = Time.time;
            heat = Mathf.Min(1f, heat + HeatHit);
            if (heat < 1f) return;
            heat = 0f;
            var at = me.transform.position;
            KeystoneVisuals.GroundPulse(at, Worlds[8].Light, FireReach, KeystoneParticles.Motion.Embers);
            KeystoneVisuals.Wave(at + Vector3.up * .6f, FireReach, Worlds[8].Light, .4f, .5f);
            foreach (var foe in Around(at, FireReach)) Strike(foe, Part(best, FireShare), GameData.DamageType.Magic, "Eruption");
            Pain(me.MyStats, FirePercent, "The eruption");
            Deed(4);
        }

        private static void Died(Character __instance)
        {
            if (Laws == Law.None || __instance == null || !Foes.TryGetValue(__instance, out var state) || state.Dead) return;
            state.Dead = true;
            var me = Me;
            if (me == null || !me.Alive || Vector3.Distance(me.transform.position, __instance.transform.position) > 40f) return;
            var player = me.MyStats;
            try
            {
                if (Has(Law.Souls)) souls.Add(new Soul { At = __instance.transform.position, Until = Time.time + SoulLasts });
                if (Has(Law.Moon) && moon)
                {
                    Heal(player, MoonHeal);
                    Gold(Mathf.RoundToInt(MoonGold * __instance.MyStats.Level));
                    Deed(1);
                }
                if (Has(Law.Eclipse) && Lit) Deed(1);
                if (Has(Law.Time) && owed.Count > 0) { owed.Clear(); KeystoneVisuals.Ring(me.transform.position + Vector3.up * .8f, 1.4f, Worlds[7].Light); Deed(1); }
                if (!Has(Law.Sworn)) return;
                if (__instance != sworn) { if (!(sworn is null)) swornKills++; return; }
                int purse = Mathf.RoundToInt(25f * __instance.MyStats.Level * (1f + 2f * SwornGrowth));
                sworn = null;
                swornAt = Time.time + 45f;
                swornUntil = Time.time + SwornSeconds;
                Heal(player, 1f);
                Gold(purse);
                TierBossMechanics.Announce("Your sworn enemy is dead", Worlds[5].Light);
                UpdateSocialLog.LogAdd($"Your sworn enemy carried {purse:N0} gold.", "yellow");
                Deed(6);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier world: " + exception); }
        }

        private static void Gold(int amount) { if (GameData.PlayerInv != null && amount > 0) GameData.PlayerInv.Gold += amount; }

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(TierWorlds), nameof(Died)) { priority = Priority.Last });

        // --- The deed of the visit ----------------------------------------------------------------------------------------------

        internal static int DeedDone => deed;
        internal static int DeedSeals(int tier) => 2 + tier / 2;
        internal static int DeedGold(int tier, int level) => Mathf.RoundToInt(30f * level * (1f + .1f * tier));
        private static string DeedKey(long day) => $"{SceneManager.GetActiveScene().name}|{tier}|{day}";
        internal static bool Paid => paid.Contains(DeedKey(DungeonTwists.Today));

        private static void Deed(int worth)
        {
            if (deed >= DeedNeeded || path == null || Paid) return;
            deed = Math.Min(DeedNeeded, deed + worth);
            if (deed < DeedNeeded) return;
            var player = GameData.PlayerStats;
            paid.RemoveWhere(key => !key.EndsWith("|" + DungeonTwists.Today, StringComparison.Ordinal));
            paid.Add(DeedKey(DungeonTwists.Today));
            Save();
            int seals = DeedSeals(tier), gold = DeedGold(tier, player.Level);
            DungeonContracts.AddSeals(seals, tier);
            Gold(gold);
            TierBossMechanics.Announce("World deed complete", LightOf(tier));
            UpdateSocialLog.LogAdd($"You mastered {NameOf(tier)} here: {DungeonContracts.SealName(seals, tier)} and {gold:N0} gold. Another area, tier or day pays again.", "yellow");
        }

        private static void Load(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), file = profile == null ? null : profile + ".tier-worlds-v1";
            if (file == path) return;
            paid.Clear();
            path = null;
            if (file == null) return;
            try
            {
                if (File.Exists(file)) foreach (string line in File.ReadAllLines(file)) if (line.Split('|').Length == 3) paid.Add(line);
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] World deeds. " + exception); }
        }

        private static void Save()
        {
            try { SaveFile.Write(path, string.Join("\n", paid)); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] World deeds. " + exception); }
        }

        internal static Vector3? LightForTest => light?.At;
        internal static Character SwornForTest => sworn is null || sworn == null ? null : sworn;
        internal static void AgeForTest(float seconds) => began -= seconds;
        internal static void ForgetPaidForTest() { paid.Clear(); if (path != null) Save(); }
        internal static void ReloadForTest() => path = null;

        // --- Light --------------------------------------------------------------------------------------------------------------

        internal static Color LightOf(int tier) => tier < 1 ? Color.white : tier <= Worlds.Length ? Worlds[tier - 1].Light : Meeting.Light;
        private static Color ambient, ambientSet, fogged, fogSet;
        private static int shone;

        // The area keeps its own light and day, coloured by the world. Whatever the game sets anew is coloured again.
        // After the frame's updates: some areas set their light in every one of them.
        internal static void Shine()
        {
            if (scene == 0) { shone = 0; return; }
            bool on = Laws != Law.None;
            if (!on && shone != scene) return;
            if (RenderSettings.ambientLight != ambientSet || shone != scene) ambient = RenderSettings.ambientLight;
            if (RenderSettings.fogColor != fogSet || shone != scene) fogged = RenderSettings.fogColor;
            if (!on) { RenderSettings.ambientLight = ambient; RenderSettings.fogColor = fogged; shone = 0; return; }
            shone = scene;
            var tint = LightOf(tier);
            float strength = Has(Law.Moon) && moon ? .8f : .45f;
            RenderSettings.ambientLight = ambientSet = Mix(ambient, tint, strength);
            RenderSettings.fogColor = fogSet = Mix(fogged, tint, strength);
            // Unity may round what it is given.
            ambientSet = RenderSettings.ambientLight; fogSet = RenderSettings.fogColor;
        }

        // As bright as before, in another colour.
        internal static Color Mix(Color own, Color tint, float strength)
        {
            float bright = Mathf.Max(.02f, own.grayscale) / Mathf.Max(.05f, tint.grayscale);
            var mixed = Color.Lerp(own, new Color(tint.r * bright, tint.g * bright, tint.b * bright), strength);
            mixed.a = own.a;
            return mixed;
        }

        // --- The panel ----------------------------------------------------------------------------------------------------------

        private static bool Visible => Laws != Law.None && !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats != null;
        internal static float Bottom => Visible ? Panel.yMax : BoonPanel.Bottom;
        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(330f, Screen.width - 24f);
                return new Rect((Screen.width - width) / 2f, BoonPanel.Bottom + 6f, width, 30f + 18f * Of(Laws).Count());
            }
        }

        internal static string Status(Law law)
        {
            switch (law)
            {
                case Law.Souls: return Time.time < hauntUntil ? $"The dead fight with you: {Mathf.CeilToInt(hauntUntil - Time.time)} s" : $"Souls {gathered}/{SoulsNeeded}" + (souls.Count > 0 ? $" · {souls.Count} waiting" : "");
                case Law.Moon:
                    float since = Time.time - began;
                    if (moon) return $"The moon is up: {Mathf.CeilToInt(MoonLasts - (since - 60f) % MoonEvery)} s";
                    int wait = Mathf.CeilToInt(since < 60f ? 60f - since : MoonEvery - (since - 60f) % MoonEvery);
                    return $"Next moon in {wait / 60}:{wait % 60:00}";
                case Law.Winter: return ice != null ? "Leave the circle!" : "Lead enemies into the ice";
                case Law.Storm: return chargedAt > 0f ? $"Charged! Hit another enemy: {Mathf.CeilToInt(chargedAt + StormHold - Time.time)} s" : $"Charge {charge}/{StormHits}";
                case Law.Eclipse: return Lit ? "In the light" : light != null ? $"In the dark · light {Way(light.At)}" : "In the dark";
                case Law.Sworn: return Time.time < swornUntil ? $"Victorious: {Mathf.CeilToInt(swornUntil - Time.time)} s" : sworn is null || sworn == null ? "Nobody hunts you yet" : $"{Name(sworn)} +{SwornGrowth * 100f:0}% · {Way(sworn.transform.position)}";
                case Law.Glass: return !(glass is null) && glass != null ? $"{Name(glass)} is glass: do not hit it" : "Watch for glass";
                case Law.Time: return owed.Count > 0 ? $"{Owed:N0} damage on its way: kill to undo it" : "No pain on its way";
                default: return $"Heat {heat * 100f:0}%";
            }
        }

        private static string Way(Vector3 to)
        {
            var offset = to - Me.transform.position;
            offset.y = 0f;
            var view = Camera.main != null ? Camera.main.transform.forward : Me.transform.forward;
            view.y = 0f;
            float angle = Vector3.SignedAngle(view, offset, Vector3.up);
            string side = Mathf.Abs(angle) < 35f ? "ahead" : Mathf.Abs(angle) > 145f ? "behind" : angle < 0f ? "left" : "right";
            return $"{offset.magnitude:0} m {side}";
        }

        private static GUIStyle line;
        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            var panel = Panel;
            skin.Panel(panel);
            var tint = GUI.contentColor;
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 3, panel.width - 24, panel.height - 6));
            try
            {
                float width = panel.width - 24;
                GUI.contentColor = Color.Lerp(LightOf(tier), Color.white, .35f);
                GUI.Label(new Rect(0, 0, width - 92, 24), NameOf(tier), theme.RowName);
                GUI.contentColor = tint;
                GUI.Label(new Rect(width - 92, 2, 92, 20), Paid ? "Deed done" : $"Deed {deed}/{DeedNeeded}", line);
                float y = 23;
                foreach (var world in Of(Laws)) { GUI.Label(new Rect(0, y, width, 18), Status(world.Law), line); y += 18; }
            }
            finally { GUI.EndGroup(); GUI.contentColor = tint; }
        }
    }
}
