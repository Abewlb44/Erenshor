using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Old Krakengard bosses learn new moves as the Heroic Tier rises:
    //  Tier 3+  Crushing Blow: a red circle marks the ground under the boss's target; anyone still inside after
    //           3 seconds takes 40% of their maximum health. Step out to avoid it.
    //  Tier 6+  Rallying Ritual: the boss channels for 5 seconds. Break it by dealing 5% of its health in that
    //           time, or by stunning it. If it finishes, nearby enemies are healed, join the fight and hit 35%
    //           harder for 25 seconds (the boss 20% harder).
    //  Tier 10  Last Stand: below 40% health both come faster, and Crushing Blow marks two places at once.
    // In co-op the zone owner runs the fight and tells everyone in the zone; each game resolves the blow for its own
    // player, so every player dodges for themselves.
    internal static class TierBossMechanics
    {
        // Every dungeon with tiered loot, each with its own names for the same three moves.
        internal readonly struct Theme
        {
            internal readonly string Blow, Ritual, Final;
            internal Theme(string blow, string ritual, string final) { Blow = blow; Ritual = ritual; Final = final; }
        }

        internal static bool Tiered(string scene) => scene != null && DungeonLoot.ContractBosses().Any(boss => boss.Scene == scene);

        internal static Theme ThemeOf(string scene) => scene switch
        {
            DungeonLoot.BonepitsScene => new Theme("Bone Slam", "Marrow Call", "Death Throes"),
            DungeonLoot.IslandTombScene => new Theme("Tomb Quake", "Rite of the Ossuary", "Final Rite"),
            _ => new Theme("Crushing Blow", "Rallying Ritual", "Last Stand")
        };

        private static string zone;
        private static Theme Names => ThemeOf(zone);
        internal const int BlowTier = 3, RitualTier = 6, FinalTier = 10;
        private const float BlowRadius = 5f, BlowDelay = 3f, RitualSeconds = 5f, EmpowerSeconds = 25f;
        private const int BlowPercent = 40, FinalBlowPercent = 50;
        private const float RitualBreakShare = .05f, AddDamage = .35f, BossDamage = .20f;
        private static readonly Color BlowColor = new Color(1f, .25f, .18f), RitualColor = new Color(.62f, .36f, 1f);

        private sealed class Fight
        {
            internal float NextBlow, NextRitual;
            internal bool LastStand;
        }

        private sealed class Telegraph
        {
            internal Vector3 Center;
            internal float Radius, Resolve, NextRing;
            internal int Percent;
            internal string Boss;
        }

        private sealed class Ritual
        {
            internal Character Boss;
            internal string Name;
            internal float Ends;
            internal int StartHp, Threshold;
        }

        private static readonly Dictionary<Character, Fight> Fights = new Dictionary<Character, Fight>();
        private static readonly List<Telegraph> Telegraphs = new List<Telegraph>();
        private static readonly Dictionary<Character, float> Empowered = new Dictionary<Character, float>();
        private static Ritual ritual;
        private static (string Boss, float Ends) shownRitual;
        private static string banner;
        private static float bannerUntil, scanAt, ownerAt, nextRitualRing;
        private static bool owner = true;
        private static List<Character> bosses = new List<Character>();
        internal static bool Resolving { get; private set; }

        internal static event Action<string> BlowLanded;
        internal static event Action<string> BlowStarted;
        internal static event Action<string> RitualBroken;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)),
                prefix: new HarmonyMethod(typeof(TierBossMechanics), nameof(EmpowerPhysical)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)),
                prefix: new HarmonyMethod(typeof(TierBossMechanics), nameof(EmpowerMagic)));
        }

        private static float Boost(Character source)
        {
            if (source == null || !Empowered.TryGetValue(source, out float until) || until <= Time.time) return 0f;
            return DungeonClear.Boss(source.MyNPC, source.gameObject.scene.name) ? BossDamage : AddDamage;
        }

        private static void EmpowerPhysical(ref int __0, Character __3, ref int __6)
        {
            float boost = Boost(__3);
            if (boost <= 0f) return;
            __0 = Mathf.RoundToInt(__0 * (1f + boost));
            __6 = Mathf.RoundToInt(__6 * (1f + boost));
        }

        private static void EmpowerMagic(ref int __0, Character __3, ref int __5)
        {
            float boost = Boost(__3);
            if (boost <= 0f) return;
            __0 = Mathf.RoundToInt(__0 * (1f + boost));
            __5 = Mathf.RoundToInt(__5 * (1f + boost));
        }

        internal static void Reset()
        {
            Fights.Clear();
            Telegraphs.Clear();
            Empowered.Clear();
            bosses.Clear();
            ritual = null;
            shownRitual = default;
            banner = null;
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            var scene = SceneManager.GetActiveScene();
            if (player == null || GameData.Zoning || GameData.InCharSelect || !Tiered(scene.name))
            {
                if (Fights.Count > 0 || Telegraphs.Count > 0 || ritual != null) Reset();
                return;
            }
            if (zone != scene.name) { Reset(); zone = scene.name; }
            ResolveTelegraphs(player);
            if (Empowered.Count > 0)
                foreach (var expired in Empowered.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time)
                    .Select(entry => entry.Key).ToArray()) Empowered.Remove(expired);
            int tier = HeroicRewards.ActiveTier;
            if (tier < BlowTier) return;
            if (Time.unscaledTime >= ownerAt)
            {
                ownerAt = Time.unscaledTime + 1f;
                owner = !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();
            }
            if (!owner) return;
            if (Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + 2f;
                bosses = UnityEngine.Object.FindObjectsOfType<NPC>()
                    .Where(npc => npc != null && npc.gameObject.scene == scene && DungeonClear.Combatant(npc) && DungeonClear.Boss(npc, scene.name))
                    .Select(npc => npc.GetComponent<Character>()).Where(character => character != null).ToList();
            }
            foreach (var boss in bosses)
            {
                if (boss == null || !boss.Alive || boss.MyNPC?.CurrentAggroTarget == null)
                {
                    if (boss != null) Fights.Remove(boss);
                    continue;
                }
                if (!Fights.TryGetValue(boss, out var fight))
                    Fights[boss] = fight = new Fight { NextBlow = Time.time + 6f, NextRitual = Time.time + 14f };
                RunFight(boss, fight, tier, scene.name);
            }
            UpdateRitual(scene.name);
        }

        private static void RunFight(Character boss, Fight fight, int tier, string scene)
        {
            var stats = boss.MyStats;
            if (stats == null) return;
            string name = DungeonClear.BossName(boss.MyNPC);
            if (tier >= FinalTier && !fight.LastStand && stats.CurrentHP <= stats.CurrentMaxHP * .4f)
            {
                fight.LastStand = true;
                fight.NextBlow = Math.Min(fight.NextBlow, Time.time + 2f);
                Announce(scene, $"{name} begins its {Names.Final}!");
            }
            if (Time.time >= fight.NextBlow && !(ritual?.Boss == boss))
            {
                fight.NextBlow = Time.time + (fight.LastStand ? 9f : 16f);
                int percent = fight.LastStand ? FinalBlowPercent : BlowPercent;
                var target = boss.MyNPC.CurrentAggroTarget;
                StartBlow(scene, name, (target != null ? target.transform.position : boss.transform.position), percent);
                if (fight.LastStand)
                {
                    var other = NearbyPlayers(boss).Where(candidate => candidate != target).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
                    var spot = other != null ? other.transform.position
                        : boss.transform.position + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * 6f;
                    StartBlow(scene, name, spot, percent);
                }
            }
            if (tier >= RitualTier && ritual == null && Time.time >= fight.NextRitual)
            {
                fight.NextRitual = Time.time + (fight.LastStand ? 22f : 32f);
                ritual = new Ritual
                {
                    Boss = boss, Name = name, Ends = Time.time + RitualSeconds, StartHp = stats.CurrentHP,
                    Threshold = Mathf.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * RitualBreakShare))
                };
                ShowRitual(name, RitualSeconds);
                Send(scene, "RIT", name, RitualSeconds.ToString("0.##", CultureInfo.InvariantCulture));
            }
        }

        private static Character FindBoss(string name) => UnityEngine.Object.FindObjectsOfType<NPC>()
            .Where(npc => npc != null && npc.gameObject.scene.name == zone && DungeonClear.BossName(npc) == name)
            .Select(npc => npc.GetComponent<Character>()).FirstOrDefault(character => character != null && character.Alive);

        private static IEnumerable<Character> NearbyPlayers(Character boss)
        {
            var me = GameData.PlayerStats?.Myself;
            if (me != null && Vector3.Distance(me.transform.position, boss.transform.position) < 40f) yield return me;
            foreach (var character in UnityEngine.Object.FindObjectsOfType<Character>())
                if (character != null && character != me && character.Alive && character.MyNPC == null && character.Master == null
                    && Vector3.Distance(character.transform.position, boss.transform.position) < 40f) yield return character;
        }

        private static void StartBlow(string scene, string boss, Vector3 center, int percent)
        {
            AddTelegraph(boss, center, BlowRadius, BlowDelay, percent);
            Send(scene, "TELE", boss, F(center.x), F(center.y), F(center.z), F(BlowRadius), F(BlowDelay),
                percent.ToString(CultureInfo.InvariantCulture));
        }

        private static void AddTelegraph(string boss, Vector3 center, float radius, float delay, int percent)
        {
            Telegraphs.Add(new Telegraph { Boss = boss, Center = center, Radius = radius, Resolve = Time.time + delay, Percent = percent });
            BlowStarted?.Invoke(boss);
            ShowBanner($"{boss} winds up a {Names.Blow} — get out of the red circle!", delay);
        }

        private static void ResolveTelegraphs(Stats player)
        {
            for (int i = Telegraphs.Count - 1; i >= 0; i--)
            {
                var blow = Telegraphs[i];
                if (Time.time < blow.Resolve)
                {
                    if (Time.time >= blow.NextRing)
                    {
                        blow.NextRing = Time.time + .45f;
                        float progress = 1f - (blow.Resolve - Time.time) / BlowDelay;
                        KeystoneVisuals.Ring(blow.Center + Vector3.up * .1f, blow.Radius, BlowColor);
                        KeystoneVisuals.Ring(blow.Center + Vector3.up * .1f, Mathf.Max(.4f, blow.Radius * Mathf.Clamp01(progress)),
                            Color.Lerp(BlowColor, Color.white, .35f));
                    }
                    continue;
                }
                Telegraphs.RemoveAt(i);
                KeystoneVisuals.GroundPulse(blow.Center, BlowColor, blow.Radius, KeystoneParticles.Motion.Impact);
                var me = player.Myself;
                if (me == null || !me.Alive) continue;
                var offset = me.transform.position - blow.Center;
                offset.y = 0f;
                if (offset.magnitude > blow.Radius) continue;
                int damage = Mathf.Max(1, player.CurrentMaxHP * blow.Percent / 100);
                Resolving = true;
                var source = FindBoss(blow.Boss) ?? me;
                try { me.MagicDamageMe(damage, false, GameData.DamageType.Magic, source, 0f, damage); }
                catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Crushing Blow: " + exception.Message); }
                finally { Resolving = false; }
                UpdateSocialLog.LogAdd($"{blow.Boss}'s {Names.Blow} hits you for {damage}.", "red");
                BlowLanded?.Invoke(blow.Boss);
            }
        }

        private static void UpdateRitual(string scene)
        {
            if (ritual == null) return;
            var boss = ritual.Boss;
            if (boss == null || !boss.Alive)
            {
                EndRitual(scene, broken: true);
                return;
            }
            int taken = ritual.StartHp - boss.MyStats.CurrentHP;
            if (taken >= ritual.Threshold || boss.MyStats.Stunned || boss.MyStats.Feared)
            {
                EndRitual(scene, broken: true);
                return;
            }
            if (Time.time >= nextRitualRing && (nextRitualRing = Time.time + .5f) > 0f)
                KeystoneVisuals.Ring(boss.transform.position + Vector3.up * .1f, 2.5f, RitualColor);
            if (Time.time < ritual.Ends) return;
            Complete(boss);
            EndRitual(scene, broken: false);
        }

        private static void Complete(Character boss)
        {
            var target = boss.MyNPC.CurrentAggroTarget;
            int rallied = 0;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (rallied >= 4) break;
                var ally = npc != null ? npc.GetComponent<Character>() : null;
                if (ally == null || ally == boss || !ally.Alive || !DungeonClear.Combatant(npc) || DungeonClear.Boss(npc, zone)
                    || Vector3.Distance(ally.transform.position, boss.transform.position) > 35f) continue;
                ally.MyStats.HealMe(ally.MyStats.CurrentMaxHP);
                Empowered[ally] = Time.time + EmpowerSeconds;
                if (target != null) npc.ForceAggroOn(target);
                KeystoneVisuals.GroundPulse(ally.transform.position, RitualColor, 1.6f, KeystoneParticles.Motion.Wisps);
                rallied++;
            }
            Empowered[boss] = Time.time + EmpowerSeconds;
            if (rallied == 0) boss.MyStats.HealMe(boss.MyStats.CurrentMaxHP * 8 / 100);
            KeystoneVisuals.GroundPulse(boss.transform.position, RitualColor, 4f, KeystoneParticles.Motion.Wisps);
        }

        private static void EndRitual(string scene, bool broken)
        {
            string name = ritual.Name;
            ritual = null;
            shownRitual = default;
            Send(scene, "RITEND", name, broken ? "1" : "0");
            RitualEnded(name, broken);
        }

        private static void RitualEnded(string name, bool broken)
        {
            shownRitual = default;
            if (broken)
            {
                ShowBanner($"The {Names.Ritual} is broken!", 2f);
                RitualBroken?.Invoke(name);
            }
            else ShowBanner($"{name} completes the {Names.Ritual} — its allies rally and strike harder!", 3f);
        }

        private static void ShowRitual(string boss, float seconds)
        {
            shownRitual = (boss, Time.time + seconds);
            ShowBanner($"{boss} begins the {Names.Ritual} — hit it hard or stun it to break it!", seconds);
        }

        private static void Announce(string scene, string message)
        {
            ShowBanner(message, 3f);
            Send(scene, "SAY", message);
        }

        private static void ShowBanner(string message, float seconds)
        {
            banner = message;
            bannerUntil = Time.unscaledTime + seconds;
        }

        private static string F(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static void Send(string scene, params object[] parts)
        {
            if (!CoopInvites.Running) return;
            var message = new object[parts.Length + 2];
            message[0] = "BOSS";
            message[1] = parts[0];
            message[2] = scene;
            Array.Copy(parts, 1, message, 3, parts.Length - 1);
            foreach (string name in DungeonClear.PlayersHere(scene)) CoopTrade.SendZone(name, message);
        }

        // BOSS|kind|scene|...
        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 4 || parts[2] != SceneManager.GetActiveScene().name || CoopDifficulty.CheckZoneOwner()) return;
            float N(int index) => index < parts.Length && float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : 0f;
            switch (parts[1])
            {
                case "TELE" when parts.Length >= 10:
                    AddTelegraph(parts[3], new Vector3(N(4), N(5), N(6)), N(7), N(8), Mathf.RoundToInt(N(9)));
                    break;
                case "RIT":
                    ShowRitual(parts[3], N(4));
                    break;
                case "RITEND" when parts.Length >= 5:
                    RitualEnded(parts[3], parts[4] == "1");
                    break;
                case "SAY":
                    ShowBanner(parts[3], 3f);
                    break;
            }
        }

        internal static void Draw(GUIStyle style)
        {
            if (banner == null || Time.unscaledTime > bannerUntil) return;
            float width = Mathf.Min(720f, Screen.width - 40f);
            var area = new Rect((Screen.width - width) / 2f, Screen.height * .18f, width, 34f);
            string text = banner;
            if (shownRitual.Boss != null && shownRitual.Ends > Time.time)
                text += $"  ({shownRitual.Ends - Time.time:0.0}s)";
            var old = GUI.contentColor;
            GUI.contentColor = Color.black;
            GUI.Label(new Rect(area.x + 2, area.y + 2, area.width, area.height), text, style);
            GUI.contentColor = (shownRitual.Boss != null || text.Contains(Names.Ritual)) ? new Color(.82f, .66f, 1f) : new Color(1f, .55f, .45f);
            GUI.Label(area, text, style);
            GUI.contentColor = old;
        }

        // The journal text shown in the Dungeon Finder and on the contract board.
        internal static string[] Journal(string scene, int tier)
        {
            var names = ThemeOf(scene);
            return new[]
            {
            tier >= BlowTier ? $"{names.Blow} (active): a red circle marks the ground under the boss's target. Step out within 3 seconds or take 40% of your health."
                : $"{names.Blow}: from Tier {BlowTier}.",
            tier >= RitualTier ? $"{names.Ritual} (active): the boss channels for 5 seconds. Deal 5% of its health or stun it to break it; otherwise nearby enemies heal, join in and hit 35% harder."
                : $"{names.Ritual}: from Tier {RitualTier}.",
            tier >= FinalTier ? $"{names.Final} (active): below 40% health both come faster, and {names.Blow} marks two places."
                : $"{names.Final}: at Tier {FinalTier}."
            };
        }
    }
}
