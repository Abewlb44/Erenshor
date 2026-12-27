using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Every outdoor zone has one stronghold, always in the same place: two waves, then a captain with guards, then a chest.
    // Cleared, the zone is calmer for half an hour: no events, and enemies notice you from half as far. Then a tougher captain
    // takes over. The enemies are the zone's own, called to the place like those of the zone events.
    internal static class EnemyCamps
    {
        internal const int BestCaptain = 5, WaveSize = 3;
        internal const float CalmSeconds = 1800f, NoticeShare = .5f, Walk = 350f, HealthStep = .15f, DamageStep = .03f, OpenWithin = 3.5f;
        internal enum Phase { None, Guards, Second, Captain, Chest, Calm }

        private sealed class Camp { internal Vector3 Site; internal int Captain = 1; internal long Cleared; }
        private static readonly Dictionary<string, Camp> camps = new Dictionary<string, Camp>(StringComparer.Ordinal);
        private static readonly List<ZoneEvents.Loan> members = new List<ZoneEvents.Loan>();
        private static readonly Dictionary<Transform, Vector3> dulled = new Dictionary<Transform, Vector3>();
        private static readonly List<(Item Item, int Quality)> rewards = new List<(Item, int)>();
        private static readonly Color Light = new Color(1f, .5f, .2f);
        private static string path;
        private static int scene, tier;
        private static float tickAt, startAt, ringAt, dullAt, toldAt;
        private static GameObject beam, chest;
        internal static bool Paused;
        internal static Phase Now { get; private set; }
        internal static Character Captain { get; private set; }
        internal static IEnumerable<Character> Defenders => members.Where(one => one.Character != null && one.Character.Alive).Select(one => one.Character);
        internal static Vector3 Site => Here?.Site ?? Vector3.zero;
        internal static int Rank => Here?.Captain ?? 1;
        internal static GameObject Chest => chest;

        private static string Key => SceneManager.GetActiveScene().name + "|" + HeroicRewards.ActiveTier.ToString(CultureInfo.InvariantCulture);
        private static Camp Here => camps.TryGetValue(Key, out var camp) ? camp : null;
        private static long Clock => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        private static bool Calm(Camp camp) => camp != null && camp.Cleared > 0 && Clock - camp.Cleared < CalmSeconds && Clock >= camp.Cleared;
        // No zone event starts while a stronghold is being fought for, or after it.
        internal static bool Quiet => scene != 0 && (Now == Phase.Calm || Now >= Phase.Second);
        internal static bool Owns(Character one) => members.Any(member => member.Character == one);
        internal static float HealthOf(int rank) => 3f * (1f + HealthStep * (rank - 1));
        internal static float PowerOf(int rank) => 1f + DamageStep * (rank - 1);

        internal static void Reborn() { Leave(); camps.Clear(); Save(); }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || !DungeonClear.IsOutdoor(active.name) || CoopInvites.Running)
            {
                if (scene != 0) Leave();
                return;
            }
            if (scene != active.handle || tier != HeroicRewards.ActiveTier) { Leave(); scene = active.handle; tier = HeroicRewards.ActiveTier; startAt = Time.time + 6f; }
            if (Paused || Time.time < tickAt) return;
            tickAt = Time.time + .3f;
            Load(player);
            try { Run(player, active.name); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Stronghold: " + exception); Leave(); scene = active.handle; startAt = Time.time + 60f; }
        }

        private static void Run(Stats player, string zone)
        {
            var me = player.Myself;
            var camp = Here;
            float away = camp == null ? 999f : Vector3.Distance(me.transform.position, camp.Site);
            switch (Now)
            {
                case Phase.None:
                    if (Calm(camp)) { Now = Phase.Calm; return; }
                    if (Time.time < startAt || GameData.InCombat || !me.Alive || WorldBoss.Here || ZoneEvents.Running) return;
                    startAt = Time.time + 10f;
                    if (camp == null)
                    {
                        if (!Choose(me.transform.position, zone, out var site)) { startAt = Time.time + 60f; return; }
                        camps[Key] = camp = new Camp { Site = site };
                        Save();
                    }
                    else if (away < 40f || !NavMesh.SamplePosition(camp.Site, out _, 3f, NavMesh.AllAreas)) return;
                    // Not where the zone has too few enemies for a wave, a captain and its guard.
                    if (ZoneEvents.Recruits(zone, player).Count < WaveSize + 2) { startAt = Time.time + 20f; return; }
                    if (Send(WaveSize, 5f, null) < 2) { Dismiss(); return; }
                    Now = Phase.Guards;
                    beam = ZoneEvents.LightBeam(camp.Site, Light, "Ascendant stronghold");
                    UpdateSocialLog.LogAdd($"A stronghold stands {ZoneEvents.Where(camp.Site, me.transform.position)}: defeat its people, then {Title(camp.Captain)}. Clear it for a chest and a calmer zone, or stay away from it.", "yellow");
                    return;
                case Phase.Guards:
                case Phase.Second:
                    Show(camp, away);
                    if (Defenders.Any() || away > 80f || !me.Alive) return;
                    if (Now == Phase.Guards)
                    {
                        Dismiss();
                        // In a zone of few enemies the captain and its guard come first: the wave is smaller, or there is none.
                        int come = Math.Min(WaveSize, ZoneEvents.Recruits(zone, player).Count - 2);
                        Now = Phase.Second;
                        if (come < 1) return;
                        Send(come, 14f, me);
                        TierBossMechanics.Announce("The second wave arrives!", Light);
                        return;
                    }
                    Dismiss();
                    if (!Lead(camp, player, zone, me)) return;
                    Now = Phase.Captain;
                    return;
                case Phase.Captain:
                    Show(camp, away);
                    if (Captain != null && Captain.Alive) return;
                    // It vanished with nobody near: the next one stands there after a while.
                    if (away > 90f) { Leave(); scene = SceneManager.GetActiveScene().handle; tier = HeroicRewards.ActiveTier; startAt = Time.time + 120f; return; }
                    Won(camp, player, zone);
                    return;
                case Phase.Chest:
                    Show(camp, away);
                    if (chest == null) { Rest(); return; }
                    if (Vector3.Distance(me.transform.position, chest.transform.position) <= OpenWithin && me.Alive) Take();
                    return;
                case Phase.Calm:
                    if (!Calm(camp))
                    {
                        Sharpen();
                        Now = Phase.None;
                        startAt = Time.time + 5f;
                        UpdateSocialLog.LogAdd("The calm is over: a tougher captain gathers its people at the stronghold.", "yellow");
                        return;
                    }
                    if (Time.time >= dullAt) { dullAt = Time.time + 3f; Dull(); }
                    return;
            }
        }

        private static string Title(int rank) => rank <= 1 ? "a captain" : $"a captain of rank {rank}";

        // Where most enemies live, off the roads out and away from villagers. Kept from then on.
        private static bool Choose(Vector3 from, string zone, out Vector3 site)
        {
            site = default;
            if (!NavMesh.SamplePosition(from, out var start, 6f, NavMesh.AllAreas)) return false;
            var all = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == SceneManager.GetActiveScene()).ToArray();
            var foes = all.Where(DungeonClear.Combatant).Select(npc => npc.transform.position).ToArray();
            var people = all.Where(npc => !npc.SimPlayer && !DungeonClear.Combatant(npc) && !npc.MiningNode && !npc.TreasureChest).Select(npc => npc.transform.position).ToArray();
            var exits = UnityEngine.Object.FindObjectsOfType<Zoneline>().SelectMany(exit => exit.GetComponentsInChildren<Collider>()).ToArray();
            int salt = DungeonContracts.StableHash(zone);
            var places = foes.Where(at => Vector3.Distance(at, from) > 45f && people.All(person => Vector3.Distance(person, at) > 35f) && exits.All(exit => exit.bounds.SqrDistance(at) > 45f * 45f))
                .Select(at => (At: at, Near: foes.Count(other => Vector3.Distance(other, at) < 40f))).OrderByDescending(place => Math.Min(8, place.Near)).ThenBy(place => unchecked((int)(place.At.x * 7f + place.At.z * 13f) ^ salt) & 1023);
            // Near where the player came in and under the open sky, so that its light can be seen; anywhere else if the zone has no such place.
            bool Fine(Vector3 at) => Vector3.Distance(at, from) < Walk && !Physics.Raycast(at + 2f * Vector3.up, Vector3.up, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var (at, _) in places.OrderBy(place => Fine(place.At) ? 0 : 1).Take(40))
            {
                if (!NavMesh.SamplePosition(at, out var ground, 3f, NavMesh.AllAreas) || !ZoneEvents.Reachable(start.position, ground.position, 2000f)
                    || Enumerable.Range(0, 6).Count(i => Vector3.Distance(ZoneEvents.Around(ground.position, i * 60f, 5f), ground.position) > 3f) < 5) continue;
                site = ground.position;
                return true;
            }
            return false;
        }

        // Calls some of the zone's enemies there: they wait for the player, or come for them.
        private static int Send(int count, float radius, Character against)
        {
            var camp = Here;
            var pool = ZoneEvents.Recruits(SceneManager.GetActiveScene().name, GameData.PlayerStats)
                .OrderBy(npc => Vector3.Distance(npc.transform.position, camp.Site)).Take(count).ToList();
            for (int i = 0; i < pool.Count; i++) Place(pool[i], camp.Site, i * 360f / Math.Max(1, pool.Count), radius, against);
            return pool.Count;
        }

        private static Character Place(NPC npc, Vector3 site, float angle, float radius, Character against)
        {
            var loan = ZoneEvents.Borrow(npc);
            members.Add(loan);
            var at = ZoneEvents.Around(site, angle, radius);
            var agent = npc.GetComponent<NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(at)) npc.transform.position = at;
            ZoneEvents.StayAt(npc, radius > 8f ? ZoneEvents.Around(site, angle, 3f) : at);
            KeystoneVisuals.GroundPulse(at, Light, 2f, KeystoneParticles.Motion.Impact);
            if (against != null) npc.AggroOn(against);
            return loan.Character;
        }

        private static bool Lead(Camp camp, Stats player, string zone, Character me)
        {
            var pool = ZoneEvents.Recruits(zone, player);
            if (pool.Count == 0)
            {
                if (Time.time >= toldAt) { toldAt = Time.time + 30f; UpdateSocialLog.LogAdd("The captain is still gathering its people.", "yellow"); }
                return false;
            }
            var chief = pool.OrderByDescending(npc => npc.GetComponent<Stats>().Level).ThenBy(npc => Vector3.Distance(npc.transform.position, camp.Site)).First();
            pool.Remove(chief);
            Captain = Place(chief, camp.Site, 0f, 10f, me);
            var kinds = new[] { Champions.Trait.Vampiric, Champions.Trait.Frenzied, Champions.Trait.Warded }.OrderBy(_ => UnityEngine.Random.value).Take(camp.Captain >= 3 ? 2 : 1);
            Champions.Promote(Captain, kinds.Aggregate(Champions.Trait.Captain, (sum, trait) => sum | trait), HealthOf(camp.Captain), power: PowerOf(camp.Captain));
            int guards = camp.Captain >= 3 ? 2 : 1;
            foreach (var guard in pool.OrderBy(npc => Vector3.Distance(npc.transform.position, camp.Site)).Take(guards).ToArray()) Place(guard, camp.Site, 90f + 180f * members.Count, 10f, me);
            TierBossMechanics.Announce($"{Champions.Rank(Champions.TraitsOf(Captain))}: {DungeonClear.BossName(chief)}", Light);
            return true;
        }

        private static void Won(Camp camp, Stats player, string zone)
        {
            int rank = camp.Captain, level = Captain != null && Captain.MyStats != null ? LevelSync.KillLevel(Captain.MyStats.Level) : player.Level;
            Captain = null;
            camp.Cleared = Clock;
            camp.Captain = Math.Min(BestCaptain, rank + 1);
            Save();
            rewards.Clear();
            var grade = rank >= 4 ? DungeonContracts.Grade.Elite : rank >= 2 ? DungeonContracts.Grade.Veteran : DungeonContracts.Grade.Medium;
            for (int i = 0; i < (rank >= 4 ? 2 : 1); i++)
            {
                int seed = UnityEngine.Random.Range(1, 100000), worth = Math.Min(player.Level, level + 3);
                var slots = DungeonContracts.RewardSlots.Where(slot => slot != Item.SlotType.Aura && slot != Item.SlotType.Charm).ToArray();
                var item = AreaLoot.Any(zone, tier, player, seed, worth, grade) ?? DungeonContracts.RewardItem(player, slots[UnityEngine.Random.Range(0, slots.Length)], seed, worth);
                if (item != null) rewards.Add((item, EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(1 + rank / 2) : 1));
            }
            var (gold, experience, _) = ZoneEvents.RewardFor(ZoneEvents.Kind.Warlord, level, player);
            float more = 1f + .25f * (rank - 1);
            gold = Mathf.RoundToInt(gold * more); experience = Mathf.RoundToInt(experience * more);
            int seals = 2 + rank / 2;
            TierWorlds.Gold(gold);
            GameData.PlayerInv?.UpdatePlayerInventory();
            player.EarnedXP(experience);
            DungeonContracts.AddSeals(seals, tier);
            chest = new GameObject("Stronghold chest");
            chest.transform.position = camp.Site + .06f * Vector3.up;
            var toward = Vector3.ProjectOnPlane(player.Myself.transform.position - camp.Site, Vector3.up);
            if (toward.sqrMagnitude > .01f) chest.transform.rotation = Quaternion.LookRotation(toward);
            ClearanceCoffer.Attach(chest, Math.Min(ClearanceCoffer.Best, rank - 1 + tier / 4));
            Now = Phase.Chest;
            foreach (var left in Defenders.ToArray()) if (left.MyNPC.CurrentAggroTarget == null) left.MyNPC.AggroOn(player.Myself);
            TierBossMechanics.Announce("The stronghold has fallen: open its chest", Light);
            UpdateSocialLog.LogAdd($"Stronghold cleared! {gold:N0} gold, {experience:N0} experience and {DungeonContracts.SealName(seals, tier)}. For half an hour this zone is calmer. Its chest is where the stronghold stood.", "yellow");
        }

        private static void Take()
        {
            chest.GetComponent<ClearanceCoffer>()?.Open();
            foreach (var entry in rewards.ToArray())
            {
                if (GameData.PlayerInv == null || !GameData.PlayerInv.AddItemToInv(entry.Item, entry.Quality))
                {
                    if (Time.time >= toldAt) { toldAt = Time.time + 15f; UpdateSocialLog.LogAdd("Your bags are full: make room, the chest waits.", "yellow"); }
                    return;
                }
                rewards.Remove(entry);
                UpdateSocialLog.LogAdd($"From the stronghold's chest: {entry.Item.ItemName}.", "yellow");
            }
            UnityEngine.Object.Destroy(chest, 8f);
            chest = null;
            Rest();
        }

        private static void Rest()
        {
            Dismiss();
            if (beam != null) UnityEngine.Object.Destroy(beam);
            beam = null;
            Now = Phase.Calm;
        }

        private static void Dismiss() { foreach (var one in members) ZoneEvents.Return(one); members.Clear(); }

        private static void Leave()
        {
            Dismiss(); Sharpen(); rewards.Clear();
            if (beam != null) UnityEngine.Object.Destroy(beam);
            if (chest != null) UnityEngine.Object.Destroy(chest);
            beam = chest = null; Captain = null; Now = Phase.None; scene = 0;
        }

        // --- Calm ---------------------------------------------------------------------------------------------------------------

        // An enemy notices whoever enters the space around it: that space shrinks.
        private static void Dull()
        {
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                var one = npc.GetComponent<Character>();
                if (one == null || one.MyAggro == null || one.MyNPC == null || one.MyStats == null || one.MyStats.CurrentMaxHP <= 0 || dulled.ContainsKey(one.MyAggro) || !DungeonClear.Combatant(npc)
                    || DungeonClear.Boss(npc, npc.gameObject.scene.name) || Champions.IsChampion(one)) continue;
                dulled[one.MyAggro] = one.MyAggro.localScale;
                one.MyAggro.localScale *= NoticeShare;
            }
        }
        private static void Sharpen() { foreach (var pair in dulled) if (pair.Key != null) pair.Key.localScale = pair.Value; dulled.Clear(); }
        internal static int DulledForTest => dulled.Count;

        // --- Looks --------------------------------------------------------------------------------------------------------------

        private static void Show(Camp camp, float away)
        {
            if (Time.time < ringAt || away > 100f) return;
            ringAt = Time.time + 1.6f;
            KeystoneVisuals.Ring(camp.Site + Vector3.up * .1f, 8f, Light);
            if (Now != Phase.Chest) KeystoneParticles.Emit(camp.Site, Light, KeystoneParticles.Motion.Embers, 14, 1.6f, 1.4f);
        }

        private static bool Visible => scene != 0 && Now > Phase.None && Now < Phase.Calm && !TierTrial.Going && !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats?.Myself != null
            && Vector3.Distance(GameData.PlayerStats.Myself.transform.position, Site) < 90f;
        private static Rect Panel { get { float width = Mathf.Min(300f, Screen.width - 24f); return new Rect((Screen.width - width) / 2f, TierWorlds.Bottom + 6f, width, 48f); } }
        internal static float Bottom => Visible ? Panel.yMax : TierWorlds.Bottom;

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
                GUI.contentColor = Color.Lerp(Light, Color.white, .35f);
                GUI.Label(new Rect(0, 0, panel.width - 24, 24), Now == Phase.Chest ? "Stronghold cleared" : $"Stronghold · captain rank {Rank}", theme.RowName);
                GUI.contentColor = tint;
                string what = Now == Phase.Guards ? $"Wave 1 · {Defenders.Count()} left" : Now == Phase.Second ? $"Wave 2 · {Defenders.Count()} left" : Now == Phase.Captain ? "Defeat the captain" : "Open the chest";
                GUI.Label(new Rect(0, 23, panel.width - 24, 18), $"{what} · {TierWorlds.Way(Site)}", line);
            }
            finally { GUI.EndGroup(); GUI.contentColor = tint; }
        }

        // --- Kept for each character --------------------------------------------------------------------------------------------

        private static void Load(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), file = profile == null ? null : profile + ".camps-v1";
            if (file == path) return;
            camps.Clear();
            path = null;
            if (file == null) return;
            try
            {
                if (File.Exists(file)) foreach (string text in File.ReadAllLines(file)) if (Read(text, out string key, out var camp)) camps[key] = camp;
                path = file;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Strongholds. " + exception); }
        }

        private static bool Read(string text, out string key, out Camp camp)
        {
            key = null; camp = null;
            var parts = text.Split('|');
            var at = new float[3];
            if (parts.Length != 7 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int _)) return false;
            for (int i = 0; i < 3; i++) if (!float.TryParse(parts[i + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out at[i])) return false;
            if (!int.TryParse(parts[5], NumberStyles.None, CultureInfo.InvariantCulture, out int rank) || !long.TryParse(parts[6], NumberStyles.None, CultureInfo.InvariantCulture, out long cleared)) return false;
            key = parts[0] + "|" + parts[1];
            camp = new Camp { Site = new Vector3(at[0], at[1], at[2]), Captain = Mathf.Clamp(rank, 1, BestCaptain), Cleared = cleared };
            return true;
        }

        private static void Save()
        {
            if (path == null) return;
            try { SaveFile.Write(path, string.Join("\n", camps.Select(pair => FormattableString.Invariant($"{pair.Key}|{pair.Value.Site.x:0.##}|{pair.Value.Site.y:0.##}|{pair.Value.Site.z:0.##}|{pair.Value.Captain}|{pair.Value.Cleared}")))); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Strongholds. " + exception); }
        }

        internal static void ReloadForTest() { path = null; if (GameData.PlayerStats != null) Load(GameData.PlayerStats); }
        internal static void ClearForTest() { Leave(); if (GameData.PlayerStats != null) Load(GameData.PlayerStats); camps.Clear(); Save(); }
        internal static void EndCalmForTest() { if (Here != null) { Here.Cleared = 1; Save(); } }
    }
}
