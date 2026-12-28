using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Linked bosses: from Heroic Tier 3, two bosses of a dungeon fight as a pair on two tiers out of three. Attack one and the
    // other comes. Their bond protects them, and it is another one on the next tier, so the same dungeon asks for another plan.
    // Defeated too far apart, the survivor is enraged and their shared treasure is lost.
    internal static class BossLinks
    {
        internal enum Bond { Even, Turning, Blood, Wards }
        internal const int FromTier = 3, LevelsApart = 6;
        internal const float Together = .3f, Taken = 1.25f, Dealt = .8f, Guarded = .35f, Uneven = .05f, TurnEvery = 12f, AloneFor = 7f, BloodEvery = 3f,
            BloodHeal = .02f, EnragedHeal = .15f, EnragedDamage = 1.25f, Near = 25f;
        private static readonly Color Light = new Color(.95f, .45f, .95f), Guard = new Color(.45f, .75f, 1f), Rage = new Color(1f, .2f, .15f);

        private sealed class Half { internal Character Body; internal string Name; internal float Hit, Alone; internal ZoneEvents.Loan Loan; }
        private static Half one, other;
        private static int scene, tier, turn;
        private static float tickAt, turnAt, bloodAt, ringAt, calmSince, formUntil;
        private static bool fighting, broken, over, told;
        private static LineRenderer chain;
        internal static bool Paused;
        internal static Bond Kind { get; private set; }
        internal static Character Survivor { get; private set; }
        internal static bool Enraged { get; private set; }
        internal static bool Formed => one != null;
        internal static bool Fighting => fighting;
        internal static bool Owns(Character who) => who != null && one != null && !over && (one.Body == who || other.Body == who);
        internal static Color Tint => Light;
        internal static IEnumerable<Character> Pair => one == null ? Enumerable.Empty<Character>() : new[] { one.Body, other.Body };

        // --- Where and which ----------------------------------------------------------------------------------------------------

        private static int Salt(string zone) => DungeonContracts.StableHash("linked bosses " + zone) & 0xFFFFFF;
        // Without two bosses of different names that are free to join a fight.
        private static readonly HashSet<string> TooFew = new HashSet<string>(StringComparer.Ordinal)
        { "Underspine", "DuskenPortal", "ShiveringTomb", "ShiveringTomb2", "FernallaPortal", "RipperPortal", "StowawayPortal", "Detention" };
        internal static bool On(string zone, int level) => level >= FromTier && DungeonClear.IsDungeon(zone) && !TooFew.Contains(zone) && (Salt(zone) / 4 + level) % 3 != 0;
        internal static Bond BondOf(string zone, int level) => (Bond)((Salt(zone) + level) % 4);

        internal static string NameOf(Bond bond) => bond switch { Bond.Even => "Even Guard", Bond.Turning => "Turning Shield", Bond.Blood => "Blood Bond", _ => "Split Wards" };
        internal static string Explain(Bond bond) => bond switch
        {
            Bond.Even => "Whichever has less health left is guarded and takes 65% less damage. Wear them down evenly.",
            Bond.Turning => "A shield passes between them every 12 seconds and stops 65% of the damage. Attack the one without it.",
            Bond.Blood => "Leave one alone for 7 seconds and both start to heal. Keep hurting both of them.",
            _ => "One shrugs off weapons and the other shrugs off magic: 65% less damage. They trade every 12 seconds."
        };
        internal const string Rule = "Bring both below 30% health before you defeat either, or the survivor is enraged.";
        internal static string[] Journal(string zone, int level) => On(zone, level)
            ? new[] { $"Linked bosses · {NameOf(BondOf(zone, level))}: two bosses here fight as a pair. {Explain(BondOf(zone, level))} {Rule} Together they drop one more piece of gear." }
            : Array.Empty<string>();

        // Bosses with a scripted fight stay where the game wants them.
        private static bool Free(NPC npc, string zone)
        {
            var who = npc.GetComponent<Character>();
            return who != null && who.Alive && who.MyStats != null && who.MyStats.CurrentMaxHP > 0 && who.MyNPC != null && !who.Invulnerable && who.Master == null
                && DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, zone) && npc.GetComponent<NPCFightEvent>() == null && npc.GetComponent<NPCInvuln>() == null
                && who.SpawnOnDeath == null && !TierGates.Keeps(who) && Champions.OwnName(who) == null && npc.GetComponent<NavMeshAgent>() != null;
        }

        private static void Form(string zone)
        {
            var bosses = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => Free(npc, zone)).Select(npc => npc.GetComponent<Character>())
                .GroupBy(who => DungeonClear.BossName(who.MyNPC)).Select(group => group.First())
                .OrderBy(who => who.MyStats.Level).ThenBy(who => DungeonClear.BossName(who.MyNPC), StringComparer.Ordinal).ToArray();
            var pairs = Enumerable.Range(0, Math.Max(0, bosses.Length - 1)).Where(i => bosses[i + 1].MyStats.Level - bosses[i].MyStats.Level <= LevelsApart).ToArray();
            if (pairs.Length == 0) return;
            int first = pairs[(Salt(zone) / 12 + tier) % pairs.Length];
            one = new Half { Body = bosses[first], Name = DungeonClear.BossName(bosses[first].MyNPC) };
            other = new Half { Body = bosses[first + 1], Name = DungeonClear.BossName(bosses[first + 1].MyNPC) };
            Kind = BondOf(zone, tier);
            fighting = broken = over = told = Enraged = false;
            Survivor = null;
            UpdateSocialLog.LogAdd($"Linked bosses · {NameOf(Kind)}: {one.Name} and {other.Name} fight as a pair here. Attack one and the other comes. {Explain(Kind)} {Rule}", "yellow");
        }

        // --- The fight ----------------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            // New places of enemies cannot be shared with a co-op party.
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || CoopInvites.Running || !On(active.name, HeroicRewards.ActiveTier))
            {
                if (scene != 0) Leave();
                return;
            }
            if (scene != active.handle || tier != HeroicRewards.ActiveTier) { Leave(); scene = active.handle; tier = HeroicRewards.ActiveTier; formUntil = Time.time + 40f; }
            ShowChain();
            if (Paused || Time.time < tickAt) return;
            tickAt = Time.time + .25f;
            try { Run(player, active.name); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Linked bosses: " + exception); one = other = null; formUntil = 0f; over = true; }
        }

        private static bool Lives(Half half) => half.Body != null && half.Body.Alive;
        private static float Share(Half half) => Lives(half) ? half.Body.MyStats.CurrentHP / (float)Math.Max(1, half.Body.MyStats.CurrentMaxHP) : 0f;
        private static bool Fights(Half half) => Lives(half) && half.Body.MyNPC.CurrentAggroTarget != null;

        private static void Run(Stats player, string zone)
        {
            if (one == null)
            {
                // Only a fresh dungeon: not after a boss has already fallen.
                if (DungeonClear.BossKills == 0 && DungeonClear.Size.Bosses > 0 && Time.time < formUntil && !GameData.InCombat) Form(zone);
                return;
            }
            if (over)
            {
                // The area was reset: the pair is back.
                if (DungeonClear.BossKills == 0 && !DungeonClear.Started && one.Body == null | !Lives(one) && !Lives(other)) { one = other = null; over = false; formUntil = Time.time + 40f; }
                return;
            }
            bool first = Lives(one), second = Lives(other);
            if (!first && !second) { End(); return; }
            if (first != second && !broken && Survivor == null) Lost(first ? one : other);
            if (Survivor != null)
            {
                // An enraged survivor that has walked home fights on as an ordinary boss.
                if (Enraged && !Fights(first ? one : other) && !GameData.InCombat) { if (calmSince == 0f) calmSince = Time.time; else if (Time.time - calmSince > 5f) Enraged = false; }
                else calmSince = 0f;
                if (Enraged && Time.time >= ringAt) { ringAt = Time.time + 1.2f; KeystoneVisuals.Ring(Survivor.transform.position + .1f * Vector3.up, 2.2f, Rage); }
                return;
            }
            bool busy = Fights(one) || Fights(other);
            if (!busy)
            {
                if (!fighting) return;
                if (calmSince == 0f) { calmSince = Time.time; return; }
                if (Time.time - calmSince < 5f) return;
                fighting = false;
                foreach (var half in new[] { one, other }) GoHome(half);
                return;
            }
            calmSince = 0f;
            if (!fighting) Begin(Fights(one) ? one : other, Fights(one) ? other : one);
            foreach (var half in new[] { one, other })
                if (!Fights(half) && player.Myself.Alive) half.Body.MyNPC.ForceAggroOn(player.Myself);
            if (Time.time >= turnAt)
            {
                turnAt = Time.time + TurnEvery;
                turn = 1 - turn;
                if (Kind == Bond.Turning) TierBossMechanics.Announce($"The shield passes to {(turn == 0 ? one : other).Name}!", Guard);
                if (Kind == Bond.Wards) TierBossMechanics.Announce($"{(turn == 0 ? one : other).Name} shrugs off weapons, {(turn == 0 ? other : one).Name} shrugs off magic!", Guard);
            }
            if (Kind == Bond.Blood && Time.time >= bloodAt)
            {
                bloodAt = Time.time + BloodEvery;
                if (Alone(one) || Alone(other))
                    foreach (var half in new[] { one, other })
                    {
                        var stats = half.Body.MyStats;
                        stats.CurrentHP = Math.Min(stats.CurrentMaxHP, stats.CurrentHP + Mathf.RoundToInt(stats.CurrentMaxHP * BloodHeal));
                        KeystoneVisuals.GroundPulse(half.Body.transform.position, new Color(.9f, .15f, .3f), 1.6f, KeystoneParticles.Motion.Impact);
                    }
            }
            if (Time.time >= ringAt)
            {
                ringAt = Time.time + 1f;
                foreach (var half in new[] { one, other })
                    if (IsGuarded(half, false) || IsGuarded(half, true)) KeystoneVisuals.Ring(half.Body.transform.position + .1f * Vector3.up, 2f, Guard);
            }
        }

        private static bool Alone(Half half) => Time.time - half.Hit > AloneFor;

        private static void Begin(Half attacked, Half called)
        {
            fighting = true;
            turn = attacked == one ? 1 : 0;
            turnAt = Time.time + TurnEvery;
            one.Hit = other.Hit = Time.time;
            bloodAt = Time.time + BloodEvery;
            var target = attacked.Body.MyNPC.CurrentAggroTarget;
            if (Vector3.Distance(attacked.Body.transform.position, called.Body.transform.position) > Near)
            {
                // It steps out beside its partner, on the far side of whoever fights it.
                called.Loan ??= ZoneEvents.Borrow(called.Body.MyNPC);
                var away = attacked.Body.transform.position - (target != null ? target.transform.position : attacked.Body.transform.position + Vector3.forward);
                var at = ZoneEvents.Around(attacked.Body.transform.position, Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg, 5f);
                var agent = called.Body.GetComponent<NavMeshAgent>();
                if (agent == null || !agent.enabled || !agent.Warp(at)) called.Body.transform.position = at;
                ZoneEvents.Settle(called.Body.MyNPC, at);
                KeystoneVisuals.GroundPulse(at, Light, 3f, KeystoneParticles.Motion.Impact);
            }
            TierBossMechanics.Announce($"{called.Name} comes to the aid of {attacked.Name}! {NameOf(Kind)}", Light);
            if (told) return;
            told = true;
            UpdateSocialLog.LogAdd($"{NameOf(Kind)}: {Explain(Kind)} {Rule}", "yellow");
        }

        private static void GoHome(Half half)
        {
            if (half.Loan == null || !Lives(half)) return;
            var home = half.Loan.Home;
            var agent = half.Body.GetComponent<NavMeshAgent>();
            if (home != Vector3.zero && (agent == null || !agent.enabled || !agent.Warp(home))) half.Body.transform.position = home;
            ZoneEvents.Return(half.Loan);
            half.Loan = null;
        }

        private static void Lost(Half survivor)
        {
            Survivor = survivor.Body;
            if (Share(survivor) <= Together) { TierBossMechanics.Announce($"The bond breaks: finish {survivor.Name}!", Light); return; }
            broken = Enraged = true;
            var stats = survivor.Body.MyStats;
            stats.CurrentHP = Math.Min(stats.CurrentMaxHP, stats.CurrentHP + Mathf.RoundToInt(stats.CurrentMaxHP * EnragedHeal));
            TierBossMechanics.Announce($"{survivor.Name} is enraged by the loss!", Rage);
            UpdateSocialLog.LogAdd($"{survivor.Name} had more than 30% health left when its partner fell: it heals, hits 25% harder, and their shared treasure is lost.", "yellow");
        }

        private static void End()
        {
            over = true;
            fighting = Enraged = false;
            if (!broken) UpdateSocialLog.LogAdd($"{one.Name} and {other.Name} fell together: the last of them carries one more piece of gear.", "yellow");
        }

        // The last of the pair to fall carries their treasure, unless it was enraged.
        internal static bool Pays(Character fallen) => Owns(fallen) && !broken && Survivor == fallen;

        private static bool IsGuarded(Half half, bool magic) => Kind switch
        {
            Bond.Even => Share(half) < Share(half == one ? other : one) - Uneven,
            Bond.Turning => (turn == 0 ? one : other) == half,
            Bond.Wards => (turn == 0 ? one : other) == half != magic,
            _ => false
        };

        // Before a hit lands, on the game that runs the enemies.
        internal static void Change(Character target, Character attacker, ref int damage, ref int baseDamage, bool magic)
        {
            if (one == null || over || Paused || !fighting || damage <= 0 || target == attacker) return;
            float factor = 1f;
            if (Survivor != null) { if (Enraged && attacker == Survivor) factor = EnragedDamage; }
            else if (Owns(target))
            {
                var half = one.Body == target ? one : other;
                half.Hit = Time.time;
                factor = Taken * (IsGuarded(half, magic) ? Guarded : 1f);
            }
            else if (Owns(attacker)) factor = Dealt;
            if (factor == 1f) return;
            damage = Math.Max(1, Mathf.RoundToInt(damage * factor));
            baseDamage = Mathf.RoundToInt(baseDamage * factor);
        }

        private static void Leave()
        {
            one = other = null;
            Survivor = null;
            fighting = broken = over = told = Enraged = false;
            scene = 0;
            calmSince = 0f;
            if (chain != null) UnityEngine.Object.Destroy(chain.gameObject);
            chain = null;
        }

        // --- What the player sees -----------------------------------------------------------------------------------------------

        private static void ShowChain()
        {
            bool show = one != null && fighting && Survivor == null && Lives(one) && Lives(other);
            if (!show) { if (chain != null) chain.enabled = false; return; }
            if (chain == null)
            {
                var made = new GameObject("AR boss chain");
                chain = made.AddComponent<LineRenderer>();
                chain.material = new Material(Shader.Find("Sprites/Default"));
                chain.positionCount = 12;
                chain.startWidth = chain.endWidth = .12f;
                chain.useWorldSpace = true;
            }
            chain.enabled = true;
            var from = one.Body.transform.position + 1.3f * Vector3.up;
            var to = other.Body.transform.position + 1.3f * Vector3.up;
            float sag = Mathf.Min(.8f, Vector3.Distance(from, to) * .12f);
            for (int i = 0; i < chain.positionCount; i++)
            {
                float t = i / (chain.positionCount - 1f);
                chain.SetPosition(i, Vector3.Lerp(from, to, t) + (Mathf.Sin(Time.time * 6f + i) * .06f - sag * 4f * t * (1f - t)) * Vector3.up);
            }
            chain.startColor = chain.endColor = new Color(Light.r, Light.g, Light.b, .55f + .25f * Mathf.Sin(Time.time * 4f));
        }

        private static bool Visible => one != null && !over && fighting && !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats != null && (Lives(one) || Lives(other));
        private static Rect Panel { get { float width = Mathf.Min(430f, Screen.width - 24f); return new Rect((Screen.width - width) / 2f, EnemyCamps.Bottom + 6f, width, 92f); } }
        private static GUIStyle line, small;

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            small ??= new GUIStyle(theme.Column) { wordWrap = true, clipping = TextClipping.Clip, alignment = TextAnchor.UpperLeft };
            var panel = Panel;
            skin.Panel(panel);
            var tint = GUI.contentColor;
            var fill = GUI.color;
            float width = panel.width - 24f;
            GUI.BeginGroup(new Rect(panel.x + 12f, panel.y + 4f, width, panel.height - 8f));
            try
            {
                GUI.contentColor = Survivor != null && Enraged ? Rage : Color.Lerp(Light, Color.white, .3f);
                GUI.Label(new Rect(0, 0, width, 22), Survivor == null ? "Linked bosses · " + NameOf(Kind) : Enraged ? "Enraged survivor" : "The bond is broken", theme.RowName);
                float each = (width - 12f) / 2f;
                for (int i = 0; i < 2; i++)
                {
                    var half = i == 0 ? one : other;
                    float x = i * (each + 12f), share = Share(half);
                    string state = !Lives(half) ? "defeated" : Survivor != null ? "" : Kind == Bond.Wards ? (IsGuarded(half, false) ? "use magic" : "use weapons")
                        : Kind == Bond.Blood ? (Alone(half) ? "left alone!" : "") : IsGuarded(half, false) ? "guarded" : "attack";
                    GUI.contentColor = state is "guarded" or "left alone!" ? new Color(1f, .6f, .45f) : state is "attack" or "use magic" or "use weapons" ? new Color(.62f, .92f, .55f) : tint;
                    GUI.Label(new Rect(x, 22, each, 18), half.Name + (state == "" ? "" : " · " + state), line);
                    GUI.color = new Color(0f, 0f, 0f, .5f);
                    GUI.DrawTexture(new Rect(x, 41, each, 7), Texture2D.whiteTexture);
                    GUI.color = share <= Together ? new Color(1f, .62f, .25f) : new Color(.85f, .2f, .2f);
                    GUI.DrawTexture(new Rect(x, 41, each * share, 7), Texture2D.whiteTexture);
                    // Below this mark either may fall.
                    GUI.color = new Color(1f, 1f, 1f, .8f);
                    GUI.DrawTexture(new Rect(x + each * Together, 39, 1, 11), Texture2D.whiteTexture);
                    GUI.color = fill;
                }
                GUI.contentColor = tint;
                GUI.Label(new Rect(0, 52, width, 34), Survivor == null ? Explain(Kind) : Enraged ? "It hits 25% harder." : "Finish it for one more piece of gear.", small);
            }
            finally { GUI.EndGroup(); GUI.contentColor = tint; GUI.color = fill; }
        }

        internal static void TurnForTest() => turnAt = 0f;
        internal static bool GuardedForTest(Character who, bool magic) => IsGuarded(one.Body == who ? one : other, magic);
        // Any bond in any dungeon with two free bosses.
        internal static void SetForTest(Bond bond) { Kind = bond; one.Hit = other.Hit = Time.time; }
        internal static string[] FreeForTest(string zone) => UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, zone))
            .Select(npc => $"{DungeonClear.BossName(npc)} {npc.GetComponent<Stats>()?.Level} {(Free(npc, zone) ? "free" : "stays")}").ToArray();
    }
}
