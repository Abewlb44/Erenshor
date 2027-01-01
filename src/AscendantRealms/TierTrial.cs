using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The trial of a Heroic Tier: once every dungeon of it is cleared, its host answers the player's challenge. Three squads
    // come one after another, then the lord of the host, who fights with the boss moves of the tier. The player is alone,
    // everyone is of the player's own level, and a lost trial costs nothing but the time.
    // The last fight of the story is a longer trial on Tier 10: two squads, the Night, and then the King himself.
    internal static class TierTrial
    {
        internal const int Squads = 3, Limit = 900;
        internal const float Quiet = 40f, Far = 80f, Countdown = 5f, Breather = 6f, LordHealth = 7f, LordSize = 1.5f, Ring = 12f;

        private static readonly string[] Lords =
        {
            "Garrok the Raider King", "Ulvara, First of the Hunt", "Kheldrun, Heart of Stone", "Sszira, Mother of the Nest", "High Priest Morvane",
            "The Unparted Shade", "Warlord Ghazkul", "Queen Isolde of the Maze", "General Ossuar", "Nyx, the Longest Night"
        };
        internal static string LordOf(int tier) => Lords[Mathf.Clamp(tier, 1, Lords.Length) - 1];

        private sealed class Fighter
        {
            internal NPC Npc;
            internal Character Body;
            internal bool Ready, Lord;
            internal float Until;
        }

        private static readonly List<Fighter> fighters = new List<Fighter>();
        private static readonly HashSet<NPC> own = new HashSet<NPC>();
        private static int wave, tier, scene;
        private static float nextAt = -1f, ends;
        private static Vector3 site;
        private static Character lord;
        private static bool finale;
        private static int phase;
        // Struck down to the moment he kneels, even if he heals a little in the same breath.
        private static bool struck;
        internal static void Struck() => struck = true;
        private static float kneelsUntil;
        internal const int FinalSquads = 2, FinalLimit = 1200;
        internal const float NightHealth = 6f, KingHealth = 11f, ShadeHealth = 1.3f, Kneels = 60f;
        // The King kneels at these shares of his health, and those who served him rise for him.
        private static readonly float[] Kneel = { .7f, .4f };
        private static readonly int[][] Shades = { new[] { 1, 4 }, new[] { 5, 9 } };
        private static int SquadsNow => finale ? FinalSquads : Squads;
        private static int Waves => SquadsNow + (finale ? 2 : 1);
        internal static bool Finale => Going && finale;
        internal static int Phase => phase;
        internal static bool Kneeling(Character boss) => Going && finale && !(lord is null) && boss == lord && boss.Invulnerable;
        private static string LordAt(int at) => finale && at >= Waves ? (phase >= Kneel.Length ? StoryText.Crownless : StoryText.King) : LordOf(tier);
        // The King cannot be struck past the moment he kneels.
        internal static int FloorOf(Stats stats) => Going && finale && phase < Kneel.Length && !(lord is null) && wave == Waves && stats.Myself == lord ? Mathf.CeilToInt(stats.CurrentMaxHP * Kneel[phase]) : 0;

        internal static bool Going { get; private set; }
        internal static int Wave => wave;
        // Of the trial that ended last.
        internal static string Result { get; private set; }
        internal static bool Owns(NPC npc) => own.Count > 0 && !(npc is null) && own.Contains(npc);
        internal static bool IsLord(NPC npc) => Going && !(lord is null) && !(npc is null) && lord == npc.GetComponent<Character>();
        internal static IEnumerable<Character> Enemies => fighters.Where(one => one.Ready && Lives(one)).Select(one => one.Body);
        private static bool Lives(Fighter one) => one.Npc != null && one.Body != null && one.Body.Alive;

        internal static int Seals(int tier) => 10 + 2 * tier;
        internal static int Gold(int tier, int level) => Mathf.RoundToInt(100f * level * (1f + .1f * tier));

        // Why the trial cannot begin here and now, or null when it can.
        internal static string Blocked(Stats player, bool last = false)
        {
            if (Going) return "The trial has begun.";
            if (player?.Myself == null || GameData.Zoning) return "Your character is still loading.";
            if (last) { string story = VillainStory.FinalBlocked(); if (story != null) return story; }
            else if (TierLadder.Unlocked >= TierLadder.Highest) return "Every Heroic Tier is open.";
            else if (!TierLadder.TrialOpen) return $"Clear every dungeon on Tier {TierLadder.Unlocked} first.";
            if (!last && HeroicRewards.ActiveTier != TierLadder.Unlocked) return $"Play on Tier {TierLadder.Unlocked} to challenge its host.";
            if (!player.Myself.Alive) return "You are dead.";
            if (CoopInvites.Running || Grouped) return "You face this trial alone: leave your group first.";
            if (DungeonRuns.Going) return "Finish the dungeon run first.";
            string here = SceneManager.GetActiveScene().name;
            if (!DungeonClear.IsDungeon(here) && !DungeonClear.IsOutdoor(here)) return "Go outdoors or into a dungeon.";
            if (GameData.InCombat) return "Finish the fight first.";
            var me = player.Myself.transform.position;
            if (UnityEngine.Object.FindObjectsOfType<NPC>().Any(npc => DungeonClear.Combatant(npc) && Vector3.Distance(npc.transform.position, me) < Quiet
                && npc.GetComponent<Character>() is Character one && one.Alive)) return $"Enemies are near. Find a place with none within {Quiet:0} yards.";
            return TierLayout.Ground(me, out _) && Enumerable.Range(0, 4).Count(side => Vector3.Distance(ZoneEvents.Around(me, side * 90f, Ring), me) > 5f) >= 2 ? null : "There is too little room here.";
        }

        internal static bool Grouped => GameData.GroupMembers != null && ((System.Collections.IEnumerable)GameData.GroupMembers).Cast<object>().Any(member => member != null);

        internal static string Begin(bool last = false)
        {
            var player = GameData.PlayerStats;
            string blocked = Blocked(player, last);
            if (blocked != null) return blocked;
            Clear();
            Going = true;
            Result = null;
            finale = last;
            phase = 0;
            tier = last ? TierLadder.Highest : TierLadder.Unlocked;
            scene = SceneManager.GetActiveScene().handle;
            TierLayout.Ground(player.Myself.transform.position, out site);
            nextAt = Time.time + Countdown;
            ends = Time.time + (last ? FinalLimit : Limit);
            if (last)
            {
                TierBossMechanics.Announce("The longest night begins", VillainStory.Dark);
                UpdateSocialLog.LogAdd($"The last fight begins: {FinalSquads} squads, then {LordOf(tier)}, then {StoryText.King}. Stay near this place. You can try as often as you like.", "yellow");
                return null;
            }
            TierBossMechanics.Announce($"{TierWorlds.NameOf(tier)} answer your challenge!", TierWorlds.LightOf(tier));
            UpdateSocialLog.LogAdd($"The trial of Tier {tier} begins: {Squads} squads, then {LordOf(tier)}. Stay near this place. You can try as often as you like.", "yellow");
            return null;
        }

        internal static void Tick()
        {
            if (!Going) return;
            var player = GameData.PlayerStats;
            var me = player?.Myself;
            if (me == null || GameData.Zoning || GameData.InCharSelect || SceneManager.GetActiveScene().handle != scene) { End("You left: the trial is over."); return; }
            if (!me.Alive)
            {
                if (finale && wave == Waves) UpdateSocialLog.LogAdd($"{StoryText.Short}: {VillainStory.Of(VillainStory.Last).KingGloats}", "orange");
                End(finale ? "You have fallen. The Night waits for you." : "You have fallen. The host waits for another challenge.");
                return;
            }
            if (HeroicRewards.ActiveTier != tier) { End("The difficulty changed: the trial is over."); return; }
            if (CoopInvites.Running || Grouped) { End("Somebody joined you: the trial is over."); return; }
            if (Vector3.Distance(me.transform.position, site) > Far) { End("You went too far away: the trial is over."); return; }
            if (Time.time >= ends) { End("Time is up: the trial is over."); return; }
            try
            {
                Prepare(me);
                if (!TierWorlds.Here) TierSquads.Tick(me, tier);
                if (nextAt >= 0f)
                {
                    if (Time.time >= nextAt) { nextAt = -1f; Send(player); }
                    return;
                }
                if (finale && wave == Waves) Act(player, me);
                if (fighters.Any(one => !one.Ready && one.Npc != null || Lives(one))) return;
                if (wave >= Waves) { Win(player); return; }
                fighters.Clear();
                nextAt = Time.time + Breather;
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Tier trial: " + exception); End("Something went wrong: the trial is over."); }
        }

        // A caller brings the next squad at once.
        internal static bool Hurry()
        {
            if (!Going || wave >= SquadsNow || nextAt >= 0f) return false;
            nextAt = Time.time;
            return true;
        }

        private static void Send(Stats player)
        {
            wave++;
            var world = TierWorlds.At(tier);
            bool last = wave > SquadsNow;
            var kinds = world.Family.OrderBy(entry => Math.Abs(entry.Level - player.Level)).Select(entry => (entry.Level, Prefab: TierLayout.Load(entry.Prefab))).Where(entry => entry.Prefab != null).Take(3).ToArray();
            if (kinds.Length == 0) throw new InvalidOperationException("nobody of the host is known");
            float turn = UnityEngine.Random.Range(0f, 360f);
            if (last)
            {
                // The greatest of them.
                bool asKing = finale && wave == Waves;
                var great = asKing ? VillainStory.KingPrefab : kinds.OrderByDescending(entry => Tall(entry.Prefab)).First().Prefab;
                if (great == null) throw new InvalidOperationException("the King is not known");
                var made = Call(TierLayout.Challenger(great, player.Level + 1, (asKing ? KingHealth : finale ? NightHealth : LordHealth) / OpenWorldHealth.GameShare(player.Level + 1), LordSize, LordAt(wave)), turn, true);
                lord = made.Npc.GetComponent<Character>();
                TierBossMechanics.Announce(asKing ? $"{StoryText.King}, steps out of the Night" : LordOf(tier) + " enters the fight!", asKing ? VillainStory.Light : TierWorlds.LightOf(tier));
                if (asKing) UpdateSocialLog.LogAdd($"{StoryText.Short}: {VillainStory.Of(VillainStory.Last).KingGreets}", "orange");
                else VillainStory.HostGreets(tier);
                return;
            }
            bool swarm = world.Spread == TierWorlds.Spread.Swarm;
            int size = Mathf.Clamp(world.Spread == TierWorlds.Spread.Pairs ? 4 : world.Size, 3, 5);
            var roles = TierWorlds.RolesOf(tier, "trial", DungeonTwists.Today);
            // Every squad has other jobs where the host knows more than one.
            if (roles.Length > 1) roles = roles.Skip(wave % roles.Length).Concat(roles.Take(wave % roles.Length)).ToArray();
            var squad = new TierLayout.Squad { Centre = site };
            for (int i = 0; i < size; i++)
            {
                var slot = new TierLayout.Slot { Squad = squad, Extra = true, Weak = swarm, Home = site, Role = TierSquads.Share(roles, size, i) ?? TierSquads.Role.None };
                squad.Slots.Add(slot);
                var made = Call(TierLayout.Challenger(kinds[(i + wave) % kinds.Length].Prefab, player.Level, (swarm ? TierLayout.SwarmHealth : 1f) / OpenWorldHealth.GameShare(player.Level), 1f, null), turn + (i - size / 2f) * 14f, false);
                TierSquads.Join(made.Npc.GetComponent<Character>(), slot);
            }
            TierBossMechanics.Announce($"Squad {wave} of {SquadsNow}", TierWorlds.LightOf(tier));
        }

        // The King kneels twice: nothing hurts him while the shades of his servants stand, and after the second time his crown is broken.
        private static void Act(Stats player, Character me)
        {
            var king = fighters.FirstOrDefault(one => one.Lord);
            if (king == null || !king.Ready || !Lives(king)) return;
            var stats = king.Body.MyStats;
            if (king.Body.Invulnerable)
            {
                stats.Stunned = true;
                if (fighters.Any(one => !one.Lord && (!one.Ready && one.Npc != null || Lives(one))) && Time.time < kneelsUntil) return;
                foreach (var one in fighters) if (!one.Lord && Lives(one)) { NPCTable.LiveNPCs?.Remove(one.Npc); UnityEngine.Object.Destroy(one.Npc.gameObject); }
                fighters.RemoveAll(one => !one.Lord);
                king.Body.Invulnerable = stats.Stunned = false;
                KeystoneVisuals.GroundPulse(king.Npc.transform.position, VillainStory.Light, 7f, KeystoneParticles.Motion.Impact);
                if (phase < Kneel.Length) { TierBossMechanics.Announce("The King rises", VillainStory.Light); return; }
                king.Npc.NPCName = StoryText.Crownless;
                if (king.Npc.NamePlateTxt != null) king.Npc.NamePlateTxt.text = StoryText.Crownless;
                TierBossMechanics.Announce("The crown breaks!", VillainStory.Light);
                return;
            }
            if (phase >= Kneel.Length || !struck && stats.CurrentHP > Mathf.CeilToInt(stats.CurrentMaxHP * Kneel[phase])) return;
            struck = false;
            king.Body.Invulnerable = stats.Stunned = true;
            kneelsUntil = Time.time + Kneels;
            float turn = UnityEngine.Random.Range(0f, 360f);
            var names = new List<string>();
            foreach (int host in Shades[phase])
            {
                var shade = TierWorlds.At(host).Family.OrderBy(entry => Math.Abs(entry.Level - player.Level)).Select(entry => TierLayout.Load(entry.Prefab)).FirstOrDefault(one => one != null);
                if (shade == null) continue;
                string name = "Shade of " + host switch { 1 => "Garrok", 4 => "Sszira", 5 => "Morvane", _ => "Ossuar" };
                names.Add(name);
                Call(TierLayout.Challenger(shade, player.Level, ShadeHealth / OpenWorldHealth.GameShare(player.Level), 1.25f, name), turn, false);
                turn += 180f;
            }
            phase++;
            TierBossMechanics.Announce("The King kneels. His servants rise for him!", VillainStory.Dark);
            UpdateSocialLog.LogAdd($"Nothing can hurt the King while his servants stand: {string.Join(" and ", names)}.", "yellow");
        }

        private static float Tall(GameObject prefab) => prefab.GetComponent<UnityEngine.AI.NavMeshAgent>() is UnityEngine.AI.NavMeshAgent agent ? agent.height * prefab.transform.localScale.y : prefab.transform.localScale.y;

        private static Fighter Call(GameObject prefab, float angle, bool great)
        {
            var at = ZoneEvents.Around(site, angle, Ring);
            var npc = UnityEngine.Object.Instantiate(prefab, at, Quaternion.LookRotation(Vector3.ProjectOnPlane(site - at, Vector3.up) + .01f * Vector3.forward)).GetComponent<NPC>();
            own.Add(npc);
            npc.name = prefab.name;
            npc.InitNewNPC(new List<Transform>());
            npc.DoNotLeaveCorpse = true;
            NPCTable.LiveNPCs?.Add(npc);
            KeystoneVisuals.GroundPulse(at, TierWorlds.LightOf(tier), great ? 6f : 2f, KeystoneParticles.Motion.Impact);
            var made = new Fighter { Npc = npc, Lord = great, Until = Time.time + 10f };
            fighters.Add(made);
            return made;
        }

        // An enemy made from nothing needs a moment before the game has set it up. Then it comes for the player, again and again.
        private static void Prepare(Character me)
        {
            foreach (var one in fighters)
            {
                if (one.Npc == null) continue;
                if (!one.Ready)
                {
                    var body = one.Npc.GetComponent<Character>();
                    if (body != null && body.MyNPC != null && body.MyStats != null && body.MyStats.CurrentMaxHP > 0 && one.Npc.NamePlate != null) { one.Body = body; one.Ready = true; }
                    else if (Time.time > one.Until) throw new InvalidOperationException("an enemy did not appear: " + one.Npc.name);
                    else continue;
                }
                if (!Lives(one)) continue;
                ZoneEvents.Settle(one.Npc, one.Npc.transform.position);
                if (one.Npc.CurrentAggroTarget == null) one.Npc.ForceAggroOn(me);
            }
        }

        private static void Win(Stats player)
        {
            int won = tier, seals = Seals(tier), gold = Gold(tier, player.Level);
            string fallen = LordOf(tier);
            bool last = finale;
            Clear();
            Result = "won";
            if (last)
            {
                KeystoneVisuals.GroundPulse(player.Myself.transform.position, VillainStory.Light, 12f, KeystoneParticles.Motion.Impact);
                VillainStory.FinalWon(player);
                return;
            }
            DungeonContracts.AddSeals(seals, won);
            TierWorlds.Gold(gold);
            GameData.PlayerInv?.UpdatePlayerInventory();
            TierBossMechanics.Announce($"{fallen} has fallen: Tier {won + 1} is open!", TierWorlds.LightOf(won));
            KeystoneVisuals.GroundPulse(player.Myself.transform.position, TierWorlds.LightOf(won), 8f, KeystoneParticles.Motion.Impact);
            UpdateSocialLog.LogAdd($"You won the trial of Tier {won}: {DungeonContracts.SealName(seals, won)} and {gold:N0} gold.", "yellow");
            VillainStory.HostFalls(won);
            TierLadder.TrialWon();
        }

        internal static void End(string why)
        {
            if (!Going) return;
            Clear();
            Result = why;
            UpdateSocialLog.LogAdd(why, "yellow");
        }

        private static void Clear()
        {
            foreach (var one in fighters)
                if (one.Npc != null && !(one.Body != null && !one.Body.Alive)) { NPCTable.LiveNPCs?.Remove(one.Npc); UnityEngine.Object.Destroy(one.Npc.gameObject); }
            fighters.Clear();
            TierSquads.Dissolve();
            own.RemoveWhere(npc => npc == null);
            Going = finale = struck = false; phase = 0; lord = null; wave = 0; nextAt = -1f;
        }

        // For the live test.
        internal static void SkipToForTest(int next) { foreach (var one in fighters) if (Lives(one)) { NPCTable.LiveNPCs?.Remove(one.Npc); UnityEngine.Object.Destroy(one.Npc.gameObject); } fighters.Clear(); wave = next - 1; nextAt = Time.time; }

        // --- The panel ----------------------------------------------------------------------------------------------------------

        private static GUIStyle line;
        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Going || GameData.Zoning) return;
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip };
            float width = Mathf.Min(360f, Screen.width - 24f);
            string fight = TierSquads.Status();
            bool advice = fight != null && !fight.StartsWith("Squads broken", StringComparison.Ordinal);
            var panel = new Rect((Screen.width - width) / 2f, TierWorlds.Bottom + 6f, width, advice ? 66f : 48f);
            skin.Panel(panel);
            var tint = GUI.contentColor;
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 3, panel.width - 24, panel.height - 6));
            try
            {
                width -= 24;
                GUI.contentColor = Color.Lerp(TierWorlds.LightOf(tier), Color.white, .35f);
                GUI.Label(new Rect(0, 0, width - 60, 24), finale ? "The longest night" : $"Trial of Tier {tier}", theme.RowName);
                GUI.contentColor = tint;
                int left = Mathf.Max(0, Mathf.CeilToInt(ends - Time.time));
                GUI.Label(new Rect(width - 56, 2, 56, 20), $"{left / 60}:{left % 60:00}", line);
                int alive = fighters.Count(one => !one.Ready || Lives(one));
                GUI.Label(new Rect(0, 23, width, 18), nextAt >= 0f ? $"{(wave >= SquadsNow ? LordAt(wave + 1) : $"Squad {wave + 1} of {SquadsNow}")} in {Mathf.Max(0, Mathf.CeilToInt(nextAt - Time.time))}"
                    : wave > SquadsNow ? (finale && lord != null && lord.Invulnerable ? $"Beat the shades first · {Mathf.Max(0, alive - 1)} left" : LordAt(wave)) : $"Squad {wave} of {SquadsNow} · {alive} left", line);
                if (advice) GUI.Label(new Rect(0, 41, width, 18), fight, line);
            }
            finally { GUI.EndGroup(); GUI.contentColor = tint; }
        }
    }
}
