using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed class DungeonClearRun
    {
        internal const int TrashPercent = 80;
        private readonly Dictionary<int, bool> roster = new Dictionary<int, bool>();
        private readonly HashSet<int> defeated = new HashSet<int>();
        private readonly HashSet<string> requiredBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> defeatedBosses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<(int Spawn, int Life, int Creature)> bossDefeats = new HashSet<(int, int, int)>();
        private readonly HashSet<(int Spawn, int Life, int Creature)> coinDefeats = new HashSet<(int, int, int)>();
        private long droppedGold;
        private long claimedGold;
        private int trash;
        internal int BossKills => defeatedBosses.Count;
        internal int TrashKills { get; private set; }
        internal int RepeatBossKills { get; private set; }
        internal int ClearanceKills => TrashKills + RepeatBossKills;
        internal int BossRerolls => bossDefeats.Count;
        internal int Bosses => requiredBosses.Count;
        internal int Size => roster.Count;
        internal bool HasKills => defeated.Count != 0 || defeatedBosses.Count != 0;
        internal int TrashNeeded => (trash * TrashPercent + 99) / 100;
        internal bool Complete => roster.Count > 0 && BossKills == Bosses && ClearanceKills >= TrashNeeded;
        internal int Percent => (BossKills + Math.Min(ClearanceKills, TrashNeeded)) * 100 / Math.Max(1, Bosses + TrashNeeded);
        internal long GoldRemaining => droppedGold / 2 - claimedGold;

        internal void RecordGold(int key, int life, int creature, int gold)
        {
            if (gold > 0 && coinDefeats.Add((key, life, creature))) droppedGold += gold;
        }

        internal int ClaimGold(int balance)
        {
            int amount = (int)Math.Min(GoldRemaining, int.MaxValue - Math.Max(0, balance));
            claimedGold += amount;
            return amount;
        }

        internal void Register(int key, string bossName)
        {
            bool boss = bossName != null;
            if (boss) requiredBosses.Add(bossName);
            if (roster.ContainsKey(key)) return;
            roster.Add(key, boss);
            if (!boss) trash++;
        }

        internal bool Kill(int key, int life, int creature, string bossName)
        {
            if (!roster.TryGetValue(key, out bool requiredBoss)) return false;
            if (bossName != null)
            {
                if (!requiredBosses.Contains(bossName) || !bossDefeats.Add((key, life, creature))) return false;
                if (!defeatedBosses.Add(bossName)) RepeatBossKills++;
                return true;
            }
            if (requiredBoss || !defeated.Add(key)) return false;
            TrashKills++;
            return true;
        }
    }

    internal static class DungeonClear
    {
        internal const float TrashRerollChance = .20f;
        private static readonly HashSet<string> Dungeons = new HashSet<string>(StringComparer.Ordinal)
        {
            "Tutorial", "Bonepits", "Krakengard", "Underspine", "Undercity", "DuskenPortal", "Elderstone",
            "BloomingSepulcher", "ShiveringTomb", "ShiveringTomb2", "FernallaPortal", "Rockshade", "Glowmere",
            "VitheosEnd", "Abyssal", "Braxonia", "PrielPlateau", "RipperPortal", "Jaws", "StowawayPortal", "Detention"
        };
        private static readonly AccessTools.FieldRef<NPC, SpawnPoint> SpawnOf =
            AccessTools.FieldRefAccess<NPC, SpawnPoint>("MySpawnPoint");
        private static readonly AccessTools.FieldRef<SpawnPoint, int> SpawnLife =
            AccessTools.FieldRefAccess<SpawnPoint, int>("SpawnIteration");
        private static readonly AccessTools.FieldRef<LootTable, int> NonCommon =
            AccessTools.FieldRefAccess<LootTable, int>("nonCommonDropDone");
        private static readonly Action<LootTable> InitLoot =
            (Action<LootTable>)Delegate.CreateDelegate(typeof(Action<LootTable>), AccessTools.DeclaredMethod(typeof(LootTable), "InitLootTable"));
        private static readonly System.Reflection.FieldInfo CompletionQuest = AccessTools.Field(typeof(Item), "CompleteQuestOnRead");
        private static DungeonClearRun run;
        private static Stats owner;
        private static int sceneHandle;
        private static int tier;
        private static float scanAt;
        private static GameObject chest;
        private static bool open;
        private static bool revealed;
        private static bool exhausted;
        private static bool zoneTransition;
        private static Vector2 lootScroll;
        private static readonly List<(Item Item, int Quality)> Rewards = new List<(Item, int)>();
        internal static bool Rerolling { get; private set; }

        internal static void Tick()
        {
            var scene = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats;
            if (GameData.Zoning || GameData.InCharSelect || player == null || !Dungeons.Contains(scene.name))
            {
                if (GameData.Zoning) zoneTransition = true;
                if (!Dungeons.Contains(scene.name) || GameData.InCharSelect || player == null) Reset();
                return;
            }
            int currentTier = HeroicRewards.ActiveTier;
            if (zoneTransition || owner != player || sceneHandle != scene.handle)
            {
                Reset();
                owner = player;
                sceneHandle = scene.handle;
                tier = currentTier;
                scanAt = Time.unscaledTime + 3f;
            }
            if (run?.HasKills != true) tier = currentTier;
            if (tier != currentTier)
            {
                open = false;
                return;
            }
            if (run == null && Time.unscaledTime >= scanAt)
            {
                Snapshot(scene);
                scanAt = Time.unscaledTime + 1f;
            }
            if (open && (!NearChest(player) || GameData.InCombat)) open = false;
        }

        private static bool Combatant(NPC npc) => npc != null && !npc.SimPlayer && !npc.NeverAggro
            && !npc.TreasureChest && !npc.MiningNode && !npc.SummonedByPlayer
            && !(npc.gameObject.scene.name == DungeonLoot.IslandTombScene && npc.NPCName == "Occuphage, Eater of Eyes")
            && npc.GetComponent<LootTable>() != null && npc.GetComponent<Character>() is Character character
            && character.MyFaction != Character.Faction.Villager && character.MyFaction != Character.Faction.GoodGuard
            && character.MyFaction != Character.Faction.GoodHuman && character.MyFaction != Character.Faction.OtherGood;

        private static bool Boss(NPC npc, string zone) => npc != null &&
            (npc.GetComponent<Character>() is Character character && character.BossXp > 1f
                || DungeonLoot.Boss(zone, npc.NPCName));

        private static int Key(NPC npc) => SpawnOf(npc) is SpawnPoint spawn && spawn
            ? spawn.GetInstanceID() : npc.GetInstanceID();

        private static string BossName(NPC npc) => string.IsNullOrWhiteSpace(npc.NPCName) ? npc.name : npc.NPCName.Trim();

        private static void Snapshot(Scene scene)
        {
            var snapshot = new DungeonClearRun();
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
                if (npc.gameObject.scene == scene && Combatant(npc)
                    && npc.GetComponent<Character>() is Character character && character.Alive && character.MyStats.CurrentHP > 0)
                    snapshot.Register(Key(npc), Boss(npc, scene.name) ? BossName(npc) : null);
            if (snapshot.Size != 0) run = snapshot;
        }

        internal static void ObserveKill(LootTable loot, Character defeated)
        {
            if (defeated == null || defeated.LastHitBy == null || !Combatant(defeated.MyNPC)) return;
            Tick();
            var actor = owner?.Myself;
            if (actor == null || GameData.Zoning || tier != HeroicRewards.ActiveTier || defeated.gameObject.scene.handle != sceneHandle)
                return;
            if (!FusionGameplay.Friendly(defeated.LastHitBy, actor)
                && defeated.MyNPC.AggroTable?.Any(slot => slot != null && slot.Hate > 0 && FusionGameplay.Friendly(slot.Player, actor)) != true)
                return;
            var scene = SceneManager.GetActiveScene();
            if (run == null) Snapshot(scene);
            if (run == null) return;
            bool isBoss = Boss(defeated.MyNPC, scene.name);
            if (revealed && !isBoss) return;
            var spawn = SpawnOf(defeated.MyNPC);
            int key = Key(defeated.MyNPC);
            int life = spawn == null ? 0 : SpawnLife(spawn);
            int creature = defeated.GetInstanceID();
            string bossName = isBoss ? BossName(defeated.MyNPC) : null;
            run.Register(key, bossName);
            // Use the amount on the original corpse, including difficulty bonuses, before rerolling anything.
            run.RecordGold(key, life, creature, loot.MyGold);
            if (run.Kill(key, life, creature, bossName) && (isBoss || UnityEngine.Random.value < TrashRerollChance))
                Reroll(loot, tier, Rewards);
            if (run.Complete && chest == null && (!exhausted || HasRewards))
            {
                chest = CreateChest(defeated.transform.position);
                exhausted = false;
            }
            else if (!run.Complete && chest != null)
            {
                UnityEngine.Object.Destroy(chest);
                chest = null;
            }
        }

        internal static bool EligibleReward(Item item) => item != null && item.ItemName != null
            && (SceneManager.GetActiveScene().name != DungeonLoot.IslandTombScene || !DungeonLoot.ProtectedProgressionDrop(item))
            && (SceneManager.GetActiveScene().name != DungeonLoot.BonepitsScene || !DungeonLoot.ProtectedBonepitsDrop(item))
            && item.AssignQuestOnRead == null && (CompletionQuest?.GetValue(item) as UnityEngine.Object) == null
            && item.ItemName.IndexOf(" Key", StringComparison.OrdinalIgnoreCase) < 0
            && !item.ItemName.StartsWith("Key ", StringComparison.OrdinalIgnoreCase)
            && (item.RequiredSlot != Item.SlotType.General || !item.NoTradeNoDestroy
                && (item.TeachSpell != null || item.TeachSkill != null || item.Stackable && string.IsNullOrEmpty(item.BookTitle)));

        internal static void Reroll(LootTable loot, int difficulty, List<(Item Item, int Quality)> target)
        {
            var drops = loot.ActualDrops;
            var qualities = loot.ActualDropsQual;
            int gold = loot.MyGold, guaranteed = loot.NumberOfGuaranteedDrops, nonCommon = NonCommon(loot);
            var host = loot.hostChar;
            bool special = loot.special;
            loot.ActualDrops = new List<Item>();
            loot.ActualDropsQual = new List<int>();
            NonCommon(loot) = 0;
            float lootRate = GameData.ServerLootRate + GameData.LootBlessBonus;
            int additionalGuaranteed = Enumerable.Range(2, 4).Count(threshold => lootRate > threshold - .01f);
            loot.NumberOfGuaranteedDrops = Math.Max(0, guaranteed - additionalGuaranteed);
            Rerolling = true;
            try
            {
                InitLoot(loot);
                DungeonLoot.ReplaceRolledGear(loot, difficulty);
                for (int i = 0; i < Math.Min(loot.ActualDrops.Count, loot.ActualDropsQual.Count); i++)
                {
                    var item = loot.ActualDrops[i];
                    if (EligibleReward(item))
                        target.Add((item, ResolveRewardQuality(item.RequiredSlot, loot.ActualDropsQual[i], RollNativeUpgrade)));
                }
            }
            finally
            {
                Rerolling = false;
                loot.ActualDrops = drops;
                loot.ActualDropsQual = qualities;
                loot.MyGold = gold;
                loot.NumberOfGuaranteedDrops = guaranteed;
                NonCommon(loot) = nonCommon;
                loot.hostChar = host;
                loot.special = special;
            }
        }

        private static int RollNativeUpgrade() => UnityEngine.Random.Range(0, 200);

        // InitLootTable stores raw rolls. Only the native loot window normally turns them into item qualities.
        internal static int ResolveRewardQuality(Item.SlotType slot, int roll, Func<int> rollUpgrade)
        {
            if (slot == Item.SlotType.General || slot == Item.SlotType.Aura || slot == Item.SlotType.Charm) return 1;
            if (roll < 1) return EquipmentFusion.BlessedQuality;
            if (roll <= 94) return 1;
            int upgrade = rollUpgrade();
            int rank = upgrade < 1 ? 5 : upgrade < 5 ? 4 : upgrade < 15 ? 3 : upgrade < 50 ? 2 : 1;
            return EquipmentFusion.StandardQuality(rank);
        }

        internal static Vector3 ChestPosition(Vector3 killPosition, Vector3 playerPosition)
        {
            if (!NavMesh.SamplePosition(killPosition, out var origin, 1.1f, NavMesh.AllAreas)) return killPosition;
            Vector3 direction = Vector3.ProjectOnPlane(playerPosition - origin.position, Vector3.up).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            foreach (float angle in new[] { 0f, 60f, -60f, 120f, -120f, 180f })
            {
                var candidate = origin.position + Quaternion.Euler(0, angle, 0) * direction * 1.8f;
                if (NavMesh.SamplePosition(candidate, out var placement, .55f, NavMesh.AllAreas)
                    && !NavMesh.Raycast(origin.position, placement.position, out _, NavMesh.AllAreas))
                    return placement.position + .06f * Vector3.up;
            }
            return origin.position + .06f * Vector3.up;
        }

        private static GameObject CreateChest(Vector3 position)
        {
            var root = new GameObject("Dungeon clear chest");
            var player = GameData.PlayerStats.Myself.transform;
            root.transform.position = ChestPosition(position, player.position);
            Vector3 towardPlayer = Vector3.ProjectOnPlane(player.position - root.transform.position, Vector3.up);
            if (towardPlayer.sqrMagnitude > .01f) root.transform.rotation = Quaternion.LookRotation(towardPlayer);
            ClearanceCoffer.Attach(root, root.scene.name);
            return root;
        }

        private static bool NearChest(Stats player) => chest != null && player?.Myself != null && player.Myself.Alive
            && Vector3.SqrMagnitude(player.Myself.transform.position - chest.transform.position) <= 64f;

        private static bool Visible => run != null && !exhausted && !GameData.Zoning && !GameData.InCharSelect
            && (run.Bosses > 0 || run.TrashNeeded > 0);

        private static bool Paused => HeroicRewards.ActiveTier != tier;
        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(open ? 380 : 292, Screen.width - 24);
                float height = open ? 358 : Paused || run.Complete ? 106 : 72;
                return new Rect((Screen.width - width) / 2f, 54, width, height);
            }
        }

        internal static bool Covers(Vector2 mouse) => Visible && !Paused && (open || CanOpenChest)
            && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        private static bool CanOpenChest => run?.Complete == true && NearChest(owner) && !GameData.InCombat;
        private static bool HasRewards => Rewards.Count > 0 || run?.GoldRemaining > 0;

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Visible) return;
            var panel = Panel;
            skin.Panel(panel);
            Rect inner = new Rect(panel.x + 12, panel.y + 7, panel.width - 24, panel.height - 14);
            GUI.BeginGroup(inner);
            try
            {
                float width = inner.width;
                GUI.Label(new Rect(0, 0, width - 58, 24), "Dungeon Clear", theme.RowName);
                GUI.Label(new Rect(width - 58, 0, 58, 24), $"{run.Percent}%", theme.ResourceAmount);
                AtlasBoardSkin.Rule(0, 25, width);
                GUI.Label(new Rect(0, 28, width, 18), $"Bosses {run.BossKills}/{run.Bosses}", theme.Column);
                AtlasBoardSkin.Fill(new Rect(0, 49, width, 7), AtlasBoardSkin.Bronze);
                AtlasBoardSkin.Fill(new Rect(1, 50, width - 2, 5), AtlasBoardSkin.Ink);
                if (run.Percent > 0)
                    AtlasBoardSkin.Fill(new Rect(1, 50, (width - 2) * run.Percent / 100f, 5), AtlasBoardSkin.Gold);

                if (Paused)
                    GUI.Label(new Rect(0, 61, width, 26),
                        tier == 0 ? "Return to Normal to resume" : $"Return to Heroic Tier {tier} to resume", theme.Column);
                else if (open)
                    DrawChestLoot(new Rect(0, 62, width, inner.height - 62), theme);
                else if (CanOpenChest)
                {
                    if (GUI.Button(new Rect(0, 62, width, 27), "Open clearance chest", theme.Action)) Open();
                }
                else if (run.Complete)
                    GUI.Label(new Rect(0, 61, width, 26),
                        NearChest(owner) ? "Leave combat to open the chest" : "Clearance chest ready", theme.Status);
            }
            finally { GUI.EndGroup(); }
        }

        private static void DrawChestLoot(Rect bounds, AtlasUiTheme theme)
        {
            GUILayout.BeginArea(bounds);
            try
            {
                lootScroll = GUILayout.BeginScrollView(lootScroll, GUILayout.Height(bounds.height - 33));
                if (run.GoldRemaining > 0)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{run.GoldRemaining:N0} gold", theme.ResourceAmount, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button("Take", theme.Tab, GUILayout.Width(55), GUILayout.Height(26))) TakeGold();
                    GUILayout.EndHorizontal();
                }
                for (int i = 0; i < Rewards.Count; i++)
                {
                    var entry = Rewards[i];
                    GUILayout.BeginHorizontal();
                    var iconRect = GUILayoutUtility.GetRect(28, 28, GUILayout.Width(28), GUILayout.Height(28));
                    if (entry.Item.ItemIcon is Sprite icon && icon != null)
                    {
                        var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(icon);
                        GUI.DrawTextureWithTexCoords(iconRect, icon.texture, new Rect(uv.x, uv.y, uv.z - uv.x, uv.w - uv.y), true);
                    }
                    string rank = EquipmentFusion.CanFuse(entry.Item) && EquipmentFusion.RankOf(entry.Quality) > 0
                        ? " " + EquipmentFusion.RankLabel(entry.Quality) : "";
                    var formerColor = GUI.contentColor;
                    int rarity = DungeonLoot.Rarity(entry.Item);
                    if (rarity > 0) GUI.contentColor = RareLootBeam.ColorFor(rarity);
                    GUILayout.Label(entry.Item.ItemName + rank, GUILayout.ExpandWidth(true));
                    GUI.contentColor = formerColor;
                    if (GUILayout.Button("Take", theme.Tab, GUILayout.Width(55), GUILayout.Height(26)) && Take(i)) i--;
                    GUILayout.EndHorizontal();
                }
                if (!HasRewards) GUILayout.Label("The chest is empty.");
                GUILayout.EndScrollView();
                GUILayout.BeginHorizontal();
                if (HasRewards && GUILayout.Button("Loot all", theme.Action, GUILayout.Height(26)))
                {
                    TakeGold();
                    for (int i = 0; i < Rewards.Count; i++)
                        if (Take(i)) i--;
                }
                if (GUILayout.Button("Close", theme.Tab, GUILayout.Height(26))) Close();
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndArea(); }
        }

        private static bool Open()
        {
            if (exhausted || !NearChest(owner) || GameData.InCombat || GameData.Zoning || HeroicRewards.ActiveTier != tier) return false;
            open = revealed = true;
            chest.GetComponent<ClearanceCoffer>()?.Open();
            lootScroll = Vector2.zero;
            return true;
        }

        private static bool Take(int index)
        {
            if (!CanTake() || (uint)index >= (uint)Rewards.Count) return false;
            var entry = Rewards[index];
            if (!GameData.PlayerInv.AddItemToInv(entry.Item, entry.Quality)) return false;
            Rewards.RemoveAt(index);
            return true;
        }

        private static bool CanTake() => open && !GameData.InCombat && !GameData.Zoning && !Paused
            && NearChest(owner) && GameData.PlayerInv != null;

        private static bool TakeGold()
        {
            if (!CanTake()) return false;
            var inventory = GameData.PlayerInv;
            int gold = run.ClaimGold(inventory.Gold);
            if (gold == 0) return false;
            inventory.Gold += gold;
            inventory.UpdatePlayerInventory();
            return true;
        }

        private static void Close()
        {
            open = false;
            if (HasRewards) return;
            exhausted = true;
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
        }

        internal static void Reset()
        {
            if (chest != null) UnityEngine.Object.Destroy(chest);
            chest = null;
            owner = null;
            sceneHandle = 0;
            open = revealed = exhausted = zoneTransition = false;
            Rewards.Clear();
            run = null;
        }
    }
}
