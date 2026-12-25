using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Raid vows: three optional objectives in every raid. Each one that is met may be sworn before the last boss is attacked. A
    // sworn vow makes that boss harder in its own way and adds to what it carries. Nothing changes for those who swear none.
    // In co-op the zone owner counts and swears; the others are told, and each game pays its own player's seals.
    internal static class RaidVows
    {
        [Flags]
        internal enum Vow { None = 0, Blood = 1, Legion = 2, Glory = 4 }

        internal static readonly Vow[] All = { Vow.Blood, Vow.Legion, Vow.Glory };
        internal const float BloodHealth = 1.35f, LegionDamage = 1.15f, GloryDelay = 1f / 1.2f, GoldPerVow = .5f;
        internal const int ChampionsNeeded = 3, MostFoes = 40, BossesNeeded = 2, SealsPerVow = 4;

        private static readonly Dictionary<string, string> LastBosses = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PlaneOfFernalla"] = "Fernalla, Goddess of Nature", ["PlaneOfSoluna"] = "Soluna",
            ["PlaneOfBrax"] = "Brax, God of Elements", ["PlaneOfVitheo"] = "Vitheo the Tactician"
        };
        private static readonly AccessTools.FieldRef<Stats, float> AttackDelay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
        private static readonly Color Tint = new Color(1f, .45f, .3f);

        private static int scene, champions, foes, bosses, foesNeeded;
        private static string zone;
        private static Vow sworn;
        // The last boss as it stands there now, and what has been done to it.
        private static Character last;
        private static Vow applied;
        private static bool beaten, alive, paid;
        private static int steadyHealth;
        private static float steadyAt, scanAt, showAt, sendAt, ownerAt, fillAt;
        private static bool owner = true, folded;

        internal static string LastBoss(string where) => where != null && LastBosses.TryGetValue(where, out string name) ? name : null;
        internal static bool Here => scene != 0;
        internal static Vow Sworn => sworn;
        internal static bool Beaten => beaten;
        internal static int Count(Vow vows) => All.Count(vow => (vows & vow) != 0);

        internal static (int Done, int Needed) Progress(Vow vow) => vow switch
        {
            Vow.Blood => (Math.Min(champions, ChampionsNeeded), ChampionsNeeded),
            Vow.Legion => (Math.Min(foes, foesNeeded), foesNeeded),
            _ => (Math.Min(bosses, OthersNeeded(zone)), OthersNeeded(zone))
        };
        private static int OthersNeeded(string where) => Math.Max(1, Math.Min(BossesNeeded, DungeonClear.RaidBossNames(where).Count() - 1));
        internal static bool Met(Vow vow) { var (done, needed) = Progress(vow); return needed > 0 && done >= needed; }

        internal static string Task(Vow vow, int needed) => vow switch
        {
            Vow.Blood => $"Defeat {needed} champions",
            Vow.Legion => $"Defeat {needed} enemies",
            _ => needed == 1 ? "Defeat another boss, deathless" : $"Defeat {needed} other bosses, deathless"
        };
        internal static string Price(Vow vow) => vow switch
        {
            Vow.Blood => $"{Percent(BloodHealth - 1f)} more health",
            Vow.Legion => $"hits {Percent(LegionDamage - 1f)} harder",
            _ => $"attacks {Percent(1f / GloryDelay - 1f)} faster"
        };

        // "35%", whatever the computer's language.
        private static string Percent(float share) => $"{Mathf.RoundToInt(share * 100f)}%";
        internal static string Reward(int vows) => vows <= 0 ? "Each vow sworn adds gear, gold and seals." :
            $"Adds {vows} piece{(vows == 1 ? "" : "s")} +{RankOf(vows)}, {Percent(GoldPerVow * vows)} more gold, {SealsPerVow * vows} seals{(vows == 3 ? ", a scroll" : "")}.";
        internal static int RankOf(int vows) => vows + 1;

        internal static bool Engaged => last != null && last.Alive && last.MyNPC?.CurrentAggroTarget != null;
        internal static bool CanSwear(Vow vow) => Here && owner && !beaten && !Engaged && (sworn & vow) == 0 && Met(vow) && GameData.PlayerStats?.Myself?.Alive == true;

        internal static bool Swear(Vow vow)
        {
            if (!CanSwear(vow)) return false;
            sworn |= vow;
            sendAt = 0f;
            UpdateSocialLog.LogAdd($"You swear the Vow of {vow}: {LastBoss(zone)} {(vow == Vow.Blood ? "has " : "")}{Price(vow)}. {Reward(Count(sworn))}", "yellow");
            TierBossMechanics.Announce($"Vow of {vow}", Tint);
            return true;
        }

        internal static void Reset()
        {
            scene = champions = foes = bosses = foesNeeded = steadyHealth = 0;
            zone = null;
            sworn = applied = Vow.None;
            last = null;
            beaten = paid = false;
            alive = owner = true;
            linked = null;
        }

        internal static void Tick()
        {
            var active = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (player?.Myself == null || GameData.Zoning || GameData.InCharSelect || LastBoss(active.name) == null)
            {
                if (scene != 0) Reset();
                return;
            }
            if (scene != active.handle)
            {
                Reset();
                scene = active.handle;
                zone = active.name;
                scanAt = Time.unscaledTime + 3f;
                fillAt = Time.unscaledTime + 8f;
            }
            if (Time.unscaledTime >= ownerAt)
            {
                ownerAt = Time.unscaledTime + 1f;
                owner = !CoopInvites.Running || CoopDifficulty.CheckZoneOwner();
            }
            // The deathless count starts over.
            if (alive && !player.Myself.Alive && !beaten && (sworn & Vow.Glory) == 0) bosses = 0;
            alive = player.Myself.Alive;
            if (Time.unscaledTime >= scanAt)
            {
                scanAt = Time.unscaledTime + .5f;
                if (foesNeeded == 0)
                {
                    int common = DungeonClear.Survey(active).Common;
                    if (common > 0) foesNeeded = Mathf.Clamp(Mathf.CeilToInt(common * .6f), 5, MostFoes);
                }
                FindLast(active);
            }
            if (!owner) return;
            if (!beaten && sworn != applied && last != null) Apply();
            if (Time.unscaledTime >= fillAt)
            {
                fillAt = Time.unscaledTime + 5f;
                if (!beaten) Champions.Fill(zone, ChampionsNeeded - champions);
            }
            if (CoopInvites.Running && Time.unscaledTime >= sendAt)
            {
                sendAt = Time.unscaledTime + 2f;
                foreach (string friend in DungeonClear.PlayersHere(zone))
                    CoopTrade.SendZone(friend, "VOWS", zone, champions, foes, foesNeeded, bosses, (int)sworn, beaten ? 1 : 0);
            }
        }

        // Vitheo first watches from outside his arena, as a figure with one health that cannot be hurt. That is not the fight.
        internal static bool Fights(Character character) => character?.MyStats != null && character.MyStats.BaseHP > 1;

        private static void FindLast(Scene active)
        {
            if (last == null || !last.Alive)
            {
                string name = LastBoss(zone);
                var found = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Combatant(npc) && DungeonClear.BossName(npc) == name)
                    .Select(npc => npc.GetComponent<Character>()).FirstOrDefault(one => one != null && one.Alive && one.MyStats != null && one.MyNPC != null && one.MyStats.CurrentMaxHP > 0 && Fights(one));
                if (found != null && found != last) { last = found; applied = Vow.None; steadyHealth = 0; }
            }
            if (last == null || !last.Alive || sworn == Vow.None || beaten || Time.unscaledTime < showAt) return;
            showAt = Time.unscaledTime + .5f;
            var plate = last.MyNPC != null ? last.MyNPC.NamePlateTxt : null;
            if (plate != null && plate.text.IndexOf('\n') < 0)
                plate.text = $"{plate.text}\n<size=75%><color=#{ColorUtility.ToHtmlStringRGB(Color.Lerp(Tint, Color.white, .25f))}>Vows: {string.Join(", ", All.Where(vow => (sworn & vow) != 0))}</color></size>";
        }

        // Damage and speed are changed as they happen. Health is raised once, when the boss's own has settled.
        private static void Apply()
        {
            if (!last.Alive) return;
            var added = sworn & ~applied;
            if ((added & Vow.Blood) != 0)
            {
                var stats = last.MyStats;
                if (stats.CurrentMaxHP != steadyHealth) { steadyHealth = stats.CurrentMaxHP; steadyAt = Time.time + 1f; }
                if (Time.time < steadyAt) return;
                float share = Mathf.Clamp01((float)stats.CurrentHP / Math.Max(1, stats.CurrentMaxHP));
                Champions.ScaleHealth(stats, BloodHealth);
                stats.CurrentHP = Math.Max(1, Mathf.RoundToInt(stats.CurrentMaxHP * share));
            }
            applied = sworn;
        }

        internal static float DamageFactor(Character attacker) => !beaten && attacker != null && attacker == last && (sworn & Vow.Legion) != 0 ? LegionDamage : 1f;

        internal static void Quicken(Stats stats)
        {
            if (!beaten && last != null && (sworn & Vow.Glory) != 0 && stats != null && stats.Myself == last) AttackDelay(stats) *= GloryDelay;
        }

        // Called for every enemy killed, in the game that made its corpse.
        internal static void ObserveKill(Character defeated)
        {
            if (scene == 0 || beaten || !owner || defeated == null || defeated.gameObject.scene.handle != scene || !DungeonClear.Combatant(defeated.MyNPC)) return;
            string name = DungeonClear.BossName(defeated.MyNPC);
            if (name == LastBoss(zone)) { if (Fights(defeated)) Win(); return; }
            if (Champions.IsSecret(defeated)) return;
            var before = All.Where(Met).ToArray();
            if (DungeonClear.Boss(defeated.MyNPC, zone)) { if (GameData.PlayerStats.Myself.Alive) bosses++; }
            else foes++;
            if (Champions.IsChampion(defeated)) champions++;
            sendAt = 0f;
            foreach (var vow in All.Where(Met).Except(before))
                UpdateSocialLog.LogAdd($"Raid vow: {Task(vow, Progress(vow).Needed)}. Done! You may swear the Vow of {vow} before you attack {LastBoss(zone)}.", "yellow");
        }

        // Seals, the scroll and the journal, in every player's own game.
        private static void Win()
        {
            beaten = true;
            if (paid) return;
            paid = true;
            int vows = Count(sworn), tier = HeroicRewards.ActiveTier;
            if (vows == 0) return;
            DungeonContracts.AddSeals(SealsPerVow * vows, tier);
            string also = "";
            if (vows == All.Length && GameData.PlayerInv != null)
            {
                var stats = AreaRewards.Stats(zone);
                var scroll = FusionGameplay.ContractStatScroll(stats[UnityEngine.Random.Range(0, stats.Length)], tier);
                if (scroll != null)
                {
                    if (DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (scroll, 1) }, out _)) also = $" and {scroll.ItemName}";
                    else { DungeonClear.AddReward(scroll, 1); also = $", and {scroll.ItemName} waits in the raid's clear chest"; }
                    GameData.PlayerInv.UpdatePlayerInventory();
                }
            }
            UpdateSocialLog.LogAdd($"Raid vows kept: {vows}. You receive {DungeonContracts.SealName(SealsPerVow * vows, tier)}{also}.", "yellow");
            ZoneJournal.VowsKept(zone, tier, vows);
            RaidVault.VowsKept(zone, vows);
            SecretBosses.VowsKept();
        }

        // What the last boss carries besides its own: a piece for each vow, for this character.
        internal static void AddReward(LootTable loot, Character defeated)
        {
            int vows = Count(sworn);
            if (scene == 0 || vows == 0 || beaten || !owner || defeated == null || DungeonClear.BossName(defeated.MyNPC) != LastBoss(zone) || !Fights(defeated)
                || loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            loot.MyGold = Mathf.CeilToInt(loot.MyGold * (1f + GoldPerVow * vows));
            int room = (GameData.LootWindow?.LootSlots?.Count ?? 8) - loot.ActualDrops.Count;
            foreach (var item in AreaLoot.Pieces(zone, vows, HeroicRewards.ActiveTier, GameData.PlayerStats, DungeonLoot.LevelOf(zone), DungeonContracts.Grade.Impossible, () => UnityEngine.Random.Range(1, 100000)))
            {
                int quality = EquipmentFusion.CanFuse(item) ? EquipmentFusion.StandardQuality(RankOf(vows)) : 1;
                if (room-- > 0) { loot.ActualDrops.Add(item); loot.ActualDropsQual.Add(quality); }
                else if (GameData.PlayerInv != null && DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (item, quality) }, out _))
                    UpdateSocialLog.LogAdd($"Raid vows: {item.ItemName} goes straight to your bags.", "yellow");
                else
                {
                    DungeonClear.AddReward(item, quality);
                    UpdateSocialLog.LogAdd($"Raid vows: {item.ItemName} does not fit in your bags and waits in the raid's clear chest.", "yellow");
                }
            }
            GameData.PlayerInv?.UpdatePlayerInventory();
        }

        // --- Enemies that belong to a boss fight ------------------------------------------------------------------------------

        private static HashSet<Transform> linked;
        private static int linkedScene;

        // The raids' own scripts watch some enemies, or bring them in and take them away. Those stay as they are.
        internal static bool Scripted(NPC npc)
        {
            var where = SceneManager.GetActiveScene();
            if (linked == null || linkedScene != where.handle) { linked = Links(where); linkedScene = where.handle; }
            var spawn = npc.GetSpawnPoint();
            for (var at = spawn != null ? spawn.transform : npc.transform; at != null; at = at.parent) if (linked.Contains(at)) return true;
            return linked.Contains(npc.transform);
        }

        private static HashSet<Transform> Links(Scene where)
        {
            var found = new HashSet<Transform>();
            void Add(object value, int depth)
            {
                if (value is GameObject thing) { if (thing != null && thing.scene == where) found.Add(thing.transform); }
                else if (value is SpawnPoint || value is NPC || value is Character) { var part = (Component)value; if (part != null && part.gameObject.scene == where) found.Add(part.transform); }
                else if (depth == 0 && value is IEnumerable list && !(value is string)) foreach (var one in list) Add(one, 1);
            }
            var game = typeof(NPC).Assembly;
            foreach (var script in where.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (script == null || script.GetType().Assembly != game || script is SpawnPoint || script is SpawnPointManager
                    || script.GetComponentInParent<NPC>() != null) continue;
                foreach (var field in AccessTools.GetDeclaredFields(script.GetType()))
                {
                    if (field.IsStatic || field.FieldType.IsPrimitive) continue;
                    try { Add(field.GetValue(script), 0); } catch (Exception ex) when (ex is InvalidOperationException || ex is MissingReferenceException) { }
                }
            }
            return found;
        }

        // --- Co-op ------------------------------------------------------------------------------------------------------------

        // VOWS|scene|champions|enemies|enemies needed|bosses|sworn|beaten
        internal static void Receive(string[] parts)
        {
            if (parts.Length < 8 || scene == 0 || parts[1] != zone || CoopDifficulty.CheckZoneOwner()) return;
            var numbers = new int[6];
            for (int i = 0; i < numbers.Length; i++)
                if (!int.TryParse(parts[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return;
            owner = false;
            (champions, foes, foesNeeded, bosses) = (numbers[0], numbers[1], Math.Min(MostFoes, numbers[2]), numbers[3]);
            var now = (Vow)(numbers[4] & 7);
            foreach (var vow in All.Where(vow => (now & ~sworn & vow) != 0)) UpdateSocialLog.LogAdd($"The host swears the Vow of {vow}: {LastBoss(zone)} {(vow == Vow.Blood ? "has " : "")}{Price(vow)}.", "yellow");
            sworn = now;
            // Someone who arrives after the fight gets nothing for it.
            if (numbers[5] == 0) { fought = scene; return; }
            if (beaten) return;
            if (fought == scene) Win(); else beaten = true;
        }
        private static int fought;

        // --- The panel --------------------------------------------------------------------------------------------------------

        private static bool Shown => Here && foesNeeded > 0 && !beaten && !GameData.Zoning && !GameData.InCharSelect;
        private static bool Small => folded || GameData.InCombat;
        private const float RowHeight = 40f;
        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(330, Screen.width - 24);
                return new Rect((Screen.width - width) / 2f, DungeonClear.PanelBottom + 6f, width, Small ? 38f : 62f + RowHeight * All.Length);
            }
        }
        internal static float PanelBottom => Shown ? Panel.yMax : WorldBoss.PanelBottom;
        internal static bool Covers(Vector2 mouse) => Shown && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
        internal static void MeetForTest() => (champions, foes, bosses) = (ChampionsNeeded, foesNeeded, BossesNeeded);

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Shown) return;
            var panel = Panel;
            if (HoverText.Over(panel)) return;
            skin.Panel(panel);
            GUI.BeginGroup(new Rect(panel.x + 12, panel.y + 7, panel.width - 24, panel.height - 14));
            try
            {
                float width = panel.width - 24;
                bool small = Small;
                int count = Count(sworn), ready = All.Count(vow => Met(vow) && (sworn & vow) == 0);
                GUI.Label(new Rect(0, 0, width - 60, 24), $"Raid Vows · {count}/{All.Length} sworn{(small && ready > 0 ? $" · {ready} ready" : "")}", theme.RowName);
                if (!GameData.InCombat && GUI.Button(new Rect(width - 56, 0, 56, 22), small ? "Show" : "Hide", theme.Tab)) folded = !folded;
                if (small) return;
                AtlasBoardSkin.Rule(0, 25, width);
                float y = 28;
                foreach (var vow in All)
                {
                    var (done, needed) = Progress(vow);
                    GUI.Label(new Rect(0, y, width - 76, 19), $"{Task(vow, needed)} · {done}/{needed}", theme.Column);
                    GUI.Label(new Rect(0, y + 17, width - 76, 19), $"Last boss: {Price(vow)}", theme.Status);
                    var at = new Rect(width - 72, y + 5, 72, 25);
                    if ((sworn & vow) != 0) GUI.Label(at, "Sworn", theme.ResourceAmount);
                    else if (Met(vow) && !owner) GUI.Label(at, "Host", theme.Status);
                    else
                    {
                        bool enabled = GUI.enabled;
                        GUI.enabled = enabled && CanSwear(vow);
                        if (GUI.Button(at, "Swear", Met(vow) ? theme.Action : theme.Tab)) Swear(vow);
                        GUI.enabled = enabled;
                    }
                    y += RowHeight;
                }
                GUI.Label(new Rect(0, y, width, 20), Reward(count), theme.Status);
            }
            finally { GUI.EndGroup(); }
        }
    }
}
