using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using AscendantRealms;

namespace AscendantRealms
{
    // Rebirth, always the player's own choice: from level 35 a character may begin again at level 1, on any open world tier
    // from its present one up. The life that ends is scored, and its score is paid in the game's own ascension points. Level,
    // worn gear, backpack, gold, seals, spell levels, constellation points, contracts and the zone journal go; ascensions,
    // spell rebirth bonuses, looks and one heirloom stay. It is built around the character reset (SpellMastery.cs), which the
    // game's own save confirms: whatever interrupts it, it is finished at the next start.
    internal static class Rebirth
    {
        [Flags] internal enum Vow { None = 0, Life = 1, Solitude = 2, Poverty = 4 }
        internal static readonly Vow[] Vows = { Vow.Life, Vow.Solitude, Vow.Poverty };

        internal const int PointsPerAscension = 1000, BossPoints = 25, ClearPoints = 15, GoldPerPoint = 500, MostGoldPoints = 500, MostItemPoints = 150, WearAhead = 10;
        internal const float TierShare = .15f, ExperiencePerTier = .1f, LootPerTier = .05f;

        internal static string Title(Vow vow) => vow == Vow.Life ? "Vow of Life" : vow == Vow.Solitude ? "Vow of Solitude" : "Vow of Poverty";
        internal static string Describe(Vow vow) => vow == Vow.Life ? "never die" : vow == Vow.Solitude ? "never join a group" : "never buy with seals";
        internal static float Share(Vow vow) => vow == Vow.Life ? .25f : vow == Vow.Solitude ? .15f : .1f;

        private sealed class Plan
        {
            internal int Tier, Points, Quality;
            internal Vow Vows;
            internal string Heirloom = "";
            internal List<string> Past = new List<string>();
        }

        private static string path;
        private static bool unreadable, wasAlive = true;
        private static int contracts, lives, worldTier;
        private static Vow sworn, broken;
        private static readonly HashSet<string> past = new HashSet<string>(StringComparer.Ordinal);
        private static Plan pending;
        private static float checkAt;

        internal static bool Ready => path != null && !unreadable;
        internal static int Lives => path == null ? 0 : lives;
        internal static bool Reborn => Lives > 0;
        internal static int WorldTier => path == null ? 0 : worldTier;
        internal static int Contracts => contracts;
        internal static Vow Sworn => sworn;
        internal static Vow Broken => broken;
        internal static float ExperienceBonus => ExperiencePerTier * WorldTier;
        internal static float LootFactor => 1f + LootPerTier * WorldTier;

        internal static void Install(Harmony harmony) => harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), "DoInitialChecks", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(Rebirth), nameof(NotYet)));

        // --- The life -------------------------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            string profile = FusionTestSession.StoragePath(player);
            if (profile == null || GameData.InCharSelect) { path = null; return; }
            string file = profile + ".rebirth-v1";
            if (path != file) { path = file; wasAlive = true; Load(); }
            if (GameData.Zoning || player.Myself == null || Time.unscaledTime < checkAt) return;
            checkAt = Time.unscaledTime + .5f;
            if (pending != null)
            {
                if (FusionGameplay.CharacterResetPending(player) || !TierLadder.Ready) return;
                if (player.Level == 1) Finish(player);
                // It was interrupted before anything had changed.
                else { pending = null; Save(); }
                return;
            }
            bool alive = player.Myself.Alive;
            if (wasAlive && !alive) Break(Vow.Life);
            wasAlive = alive;
            if (TierTrial.Grouped || CoopInvites.Running) Break(Vow.Solitude);
        }

        internal static void ContractDone() { if (path == null) return; contracts++; Save(); }
        internal static void Bought() => Break(Vow.Poverty);

        private static void Break(Vow vow)
        {
            if (path == null || (sworn & vow) == 0 || (broken & vow) != 0) return;
            broken |= vow;
            Save();
            UpdateSocialLog.LogAdd($"You broke your {Title(vow)}: this life's score loses its {Share(vow):P0}.", "yellow");
        }

        // --- The score ------------------------------------------------------------------------------------------------------------

        private static bool Empty(ItemIcon slot, Inventory inventory) => slot == null || slot.MyItem == null || slot.MyItem == inventory.Empty;

        internal static IEnumerable<ItemIcon> Worn(Inventory inventory) => inventory.EquipmentSlots.Concat(new[] { inventory.CharmSlot, inventory.AuraSlot })
            .Where(slot => !Empty(slot, inventory) && !slot.CosmeticOnly && !inventory.CosmeticSlots.Contains(slot)).Distinct();

        private static int RankOf(ItemIcon slot) => EquipmentFusion.CanFuse(slot.MyItem) ? Math.Max(0, EquipmentFusion.RankOf(slot.Quantity)) : 0;
        internal static int PointsOf(Item item, int rank)
        {
            int tier = Mathf.Clamp(DungeonLoot.ItemTier(item), 0, 10);
            return Math.Min(MostItemPoints, 20 + (tier > 0 ? 20 : 0) + 5 * tier + 6 * Mathf.Clamp(rank, 0, 10));
        }

        internal static List<(string Name, int Points)> Score(Inventory inventory, out int total)
        {
            var parts = new List<(string Name, int Points)>();
            var worn = Worn(inventory).ToArray();
            int bosses = ZoneJournal.LifeBosses, deeds = ZoneJournal.LifeClears + contracts;
            parts.Add(($"{worn.Length} worn items", worn.Sum(slot => PointsOf(slot.MyItem, RankOf(slot)))));
            parts.Add(($"{inventory.Gold:N0} gold", Math.Min(MostGoldPoints, Math.Max(0, inventory.Gold) / GoldPerPoint)));
            parts.Add(($"{bosses} different bosses", bosses * BossPoints));
            parts.Add(($"{deeds} full clears and contracts", deeds * ClearPoints));
            int plain = parts.Sum(part => part.Points);
            if (worldTier > 0) parts.Add(($"World Tier {worldTier}", Mathf.RoundToInt(plain * TierShare * worldTier)));
            foreach (var vow in Vows)
                if ((sworn & vow) != 0) parts.Add((Title(vow) + ((broken & vow) != 0 ? " (broken)" : " kept"), (broken & vow) != 0 ? 0 : Mathf.RoundToInt(plain * Share(vow))));
            total = parts.Sum(part => part.Points);
            return parts;
        }

        // --- The rebirth ------------------------------------------------------------------------------------------------------------

        internal static IEnumerable<ItemIcon> Heirlooms(Inventory inventory) => Worn(inventory).Concat(inventory.StoredSlots.Where(slot => slot != null && !slot.TrashSlot && !Empty(slot, inventory)
            && slot.MyItem.RequiredSlot != Item.SlotType.General)).Distinct();

        internal static string Blocked(Stats player)
        {
            if (!Ready || !TierLadder.Ready || player?.Myself == null || GameData.PlayerInv == null) return "Your character is still loading.";
            if (player.Level < FusionGameplay.SpellResetCharacterLevel) return $"Open from level {FusionGameplay.SpellResetCharacterLevel}. You are level {player.Level}.";
            if (GameData.InCombat || !player.Myself.Alive) return "Finish the fight first.";
            if (CoopInvites.Running) return "Leave the co-op party first.";
            if (DungeonRuns.Going || TierTrial.Going) return "Finish the run or trial first.";
            if (GameData.BankUI?.BankWindow != null && GameData.BankUI.BankWindow.activeSelf) return "Close the bank first.";
            if (GameData.MouseSlot?.dragging == true || GameData.ItemOnCursor != null || GameData.VendorWindowOpen || GameData.AuctionWindowOpen) return "Put down the item you hold and close every shop window.";
            return null;
        }

        // Null when the character was reborn, otherwise why not.
        internal static string Begin(FusionGameplay game, int tier, Vow vows, ItemIcon heirloom)
        {
            var player = GameData.PlayerStats;
            var inventory = GameData.PlayerInv;
            string blocked = Blocked(player);
            if (blocked != null) return blocked;
            if (game?.CanResetAllSpells(player) != true) return "Your spells are still being saved. Try again in a moment.";
            if (tier < worldTier || tier > TierLadder.Unlocked) return "That world tier is not open to you.";
            if (heirloom != null && !Heirlooms(inventory).Contains(heirloom)) return "Choose your heirloom again.";
            Score(inventory, out int total);
            var plan = new Plan { Tier = tier, Vows = vows, Points = total / PointsPerAscension };
            if (heirloom != null) { plan.Heirloom = heirloom.MyItem.Id; plan.Quality = heirloom.Quantity; }
            string kept;
            try
            {
                kept = Backup(player);
                plan.Past = Bank().Concat(inventory.CosmeticSlots.Where(slot => !Empty(slot, inventory)).Select(slot => slot.MyItem.Id)).Concat(past)
                    .Where(id => !string.IsNullOrEmpty(id) && id != plan.Heirloom).Distinct(StringComparer.Ordinal).ToList();
                pending = plan;
                Write();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                pending = null;
                Debug.LogWarning("[AscendantRealms] Rebirth. " + ex);
                return "Your character could not be backed up, so nothing was changed.";
            }
            if (!game.ResetAllSpells(player))
            {
                if (!FusionGameplay.CharacterResetPending(player)) { pending = null; Save(); return "The rebirth could not begin. Nothing was changed."; }
                return "The rebirth is being saved and will finish by itself.";
            }
            Finish(player);
            UpdateSocialLog.LogAdd("A copy of your character from before is in " + kept, "yellow");
            return null;
        }

        // Told by the character reset, before the game saves.
        internal static bool Keeps(ItemIcon slot, Inventory inventory) => pending != null && (slot.CosmeticOnly || inventory.CosmeticSlots.Contains(slot) || slot == Heirloom(inventory));

        private static ItemIcon Heirloom(Inventory inventory) => string.IsNullOrEmpty(pending.Heirloom) ? null
            : Heirlooms(inventory).FirstOrDefault(slot => slot.MyItem.Id == pending.Heirloom && slot.Quantity == pending.Quality);

        internal static void Apply(Stats player, Inventory inventory)
        {
            if (pending == null) return;
            foreach (var slot in new[] { inventory.CharmSlot, inventory.AuraSlot })
                if (!Empty(slot, inventory) && !Keeps(slot, inventory)) { slot.MyItem = inventory.Empty; slot.Quantity = 1; slot.UpdateSlotImage(); }
            inventory.Gold = 0;
            player.Myself.MySkills.AscensionPoints += pending.Points;
        }

        // The character is saved at level 1: what this mod keeps beside the game follows. Doing it twice does no harm.
        private static void Finish(Stats player)
        {
            var plan = pending;
            DungeonContracts.Reborn();
            ZoneJournal.Reborn();
            EnemyCamps.Reborn();
            Nemesis.Reborn();
            if (!FusionGameplay.ForgetAtlasExperience()) return;
            pending = null;
            lives++;
            worldTier = plan.Tier;
            sworn = plan.Vows;
            broken = Vow.None;
            contracts = 0;
            past.Clear();
            past.UnionWith(plan.Past);
            Save();
            if (HeroicRewards.SelectedTier < worldTier) HeroicProgression.Connect(out _)?.ChangeTier(player, worldTier);
            TierBossMechanics.Announce("You are reborn", TierWorlds.LightOf(worldTier));
            UpdateSocialLog.LogAdd($"You are reborn at level 1 into {(worldTier == 0 ? "the normal world" : $"World Tier {worldTier}, {TierWorlds.NameOf(worldTier)}")}. "
                + $"Your last life earned {plan.Points} ascension point{(plan.Points == 1 ? "" : "s")}.", "yellow");
        }

        // Everything this character is made of, as it was the moment before.
        private static string Backup(Stats player)
        {
            string profile = FusionTestSession.StoragePath(player), saves = Path.Combine(Application.persistentDataPath, "ESSaveData");
            GameData.GM.SaveGameData(false);
            string slot = Path.Combine(saves, "charSlot" + GameData.CurrentCharacterSlot.index.ToString(CultureInfo.InvariantCulture));
            if (!File.Exists(slot)) throw new IOException("The character's save was not found: " + slot);
            string name = string.Concat((player.MyName ?? "").Where(char.IsLetterOrDigit));
            string folder = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(profile)), "Rebirth backups", $"{name} {DateTime.Now:yyyy-MM-dd HHmmss}");
            Directory.CreateDirectory(folder);
            File.Copy(slot, Path.Combine(folder, Path.GetFileName(slot)), true);
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(profile), Path.GetFileName(profile) + "*"))
                if (!file.EndsWith(".lock", StringComparison.Ordinal)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
            return folder;
        }

        // --- Gear of an earlier life ------------------------------------------------------------------------------------------------

        // What lies in the shared bank and among the looks would undo the rebirth at once.
        private static IEnumerable<string> Bank()
        {
            string file = Path.Combine(Application.persistentDataPath, "ESSaveData", "GBDATA");
            var list = File.Exists(file) ? Regex.Match(File.ReadAllText(file), "\"BankData\"\\s*:\\s*\\[([^\\]]*)\\]") : Match.Empty;
            return Regex.Matches(list.Groups[1].Value, "\"([^\"]*)\"").Cast<Match>().Select(id => id.Groups[1].Value);
        }

        internal static bool TooStrong(Item item, int level) => item != null && level < FusionGameplay.SpellResetCharacterLevel && past.Count > 0
            && item.ItemLevel > level + WearAhead && past.Contains(item.Id);

        private static void NotYet(ItemIcon __instance, ItemIcon ___SwapWith, ref bool __result)
        {
            var inventory = GameData.PlayerInv;
            if (!__result || past.Count == 0 || ___SwapWith == null || inventory == null || GameData.PlayerStats == null) return;
            bool On(ItemIcon slot) => slot != null && slot.ThisSlotType != Item.SlotType.General && !slot.CosmeticOnly
                && (inventory.EquipmentSlots.Contains(slot) || slot == inventory.CharmSlot || slot == inventory.AuraSlot);
            var on = On(___SwapWith) && !On(__instance) ? __instance.MyItem : On(__instance) && !On(___SwapWith) ? ___SwapWith.MyItem : null;
            if (!TooStrong(on, GameData.PlayerStats.Level)) return;
            UpdateSocialLog.LogAdd($"{on.ItemName} belongs to an earlier life. You can wear it from level {Math.Min(FusionGameplay.SpellResetCharacterLevel, on.ItemLevel - WearAhead)}.", "yellow");
            __result = false;
        }

        // --- Storage ----------------------------------------------------------------------------------------------------------------

        private static string Join(IEnumerable<string> ids) => string.Join(",", ids.Select(Uri.EscapeDataString));
        private static IEnumerable<string> Split(string text) => text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString);

        private static void Load()
        {
            contracts = lives = worldTier = 0;
            sworn = broken = Vow.None;
            past.Clear();
            pending = null;
            unreadable = false;
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    var fields = line.Split('|');
                    int Number(int at) => int.Parse(fields[at], CultureInfo.InvariantCulture);
                    if (fields[0] == "life")
                    {
                        lives = Math.Max(0, Number(1)); worldTier = Mathf.Clamp(Number(2), 0, TierLadder.Highest);
                        sworn = (Vow)Number(3); broken = (Vow)Number(4); contracts = Math.Max(0, Number(5));
                    }
                    else if (fields[0] == "past") past.UnionWith(Split(fields[1]));
                    else if (fields[0] == "pending")
                        pending = new Plan { Tier = Mathf.Clamp(Number(1), 0, TierLadder.Highest), Vows = (Vow)Number(2), Points = Math.Max(0, Number(3)), Heirloom = Uri.UnescapeDataString(fields[4]), Quality = Number(5), Past = Split(fields[6]).ToList() };
                }
            }
            catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is IndexOutOfRangeException || ex is UnauthorizedAccessException)
            {
                // Left as it is, for somebody to look at.
                unreadable = true;
                Debug.LogWarning("[AscendantRealms] Rebirth. " + ex);
            }
        }

        private static void Save()
        {
            try { Write(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Rebirth. " + ex); }
        }

        private static void Write()
        {
            if (path == null || unreadable) return;
            string N(int value) => value.ToString(CultureInfo.InvariantCulture);
            var lines = new List<string> { string.Join("|", "life", N(lives), N(worldTier), N((int)sworn), N((int)broken), N(contracts)), "past|" + Join(past) };
            if (pending != null) lines.Add(string.Join("|", "pending", N(pending.Tier), N((int)pending.Vows), N(pending.Points), Uri.EscapeDataString(pending.Heirloom), N(pending.Quality), Join(pending.Past)));
            SaveFile.Write(path, string.Join("\n", lines));
        }

        // For the live test.
        internal static void ReloadForTest() { Load(); checkAt = 0f; }
        internal static void PlanForTest(int tier, int points) { pending = new Plan { Tier = tier, Points = points }; Write(); }
        internal static bool Pending => pending != null;
    }

    internal sealed partial class FusionGameplay
    {
        internal static bool CharacterResetPending(Stats player) => active?.GetLedger(player) == null || active.currentMastery == null || active.currentMastery.CharacterResetPending;
        internal static bool ForgetAtlasExperience() => active?.worldroot?.ForgetAtlasExperience() == true;
    }
}

public partial class AscendantRealmsPlugin
{
    private int rebirthTier = -1;
    private Rebirth.Vow rebirthVows;
    private ItemIcon rebirthHeirloom;
    private string rebirthItem, rebirthMessage = "";
    private bool rebirthConfirming;
    private Vector2 rebirthScroll, trialScroll;
    private GUIStyle rebirthText, rebirthNumber;

    internal static void OpenRebirth()
    {
        OpenInventoryWorkspace(-1);
        if (activeAtlas == null) return;
        activeAtlas.showHeroic = true;
        activeAtlas.heroicSection = 4;
    }

    private void DrawTierTrial(Stats player)
    {
        rebirthText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        int tier = TierLadder.Unlocked;
        if (tier >= TierLadder.Highest) { Text(new Rect(22, 230, 700, 32), "Every Heroic Tier is open", heading, AtlasBoardSkin.Gold); return; }
        Text(new Rect(22, 226, 700, 32), $"Trial of Tier {tier} · {TierWorlds.NameOf(tier)}", heading, AtlasBoardSkin.Gold);
        Text(new Rect(22, 262, 690, 48), $"Clear every dungeon on Tier {tier}, bosses included. Then face {TierTrial.Squads} squads and {TierTrial.LordOf(tier)} alone, at your own level. Winning opens Tier {tier + 1}. You can try as often as you like.", rebirthText, AtlasBoardSkin.Light);
        string blocked = TierTrial.Blocked(player);
        if (HeroicButton(new Rect(22, 320, 185, 32), "Begin the trial", blocked == null))
        {
            string refused = TierTrial.Begin();
            if (refused == null) open = false;
        }
        Text(new Rect(220, 316, 490, 42), blocked ?? $"Win for {DungeonContracts.SealName(TierTrial.Seals(tier), tier)} and {TierTrial.Gold(tier, player.Level):N0} gold.", rebirthText, AtlasBoardSkin.Muted);
        var dungeons = TierLadder.Dungeons;
        Text(new Rect(22, 368, 690, 26), $"Dungeons cleared on Tier {tier}: {TierLadder.Done} of {dungeons.Length}", detail, AtlasBoardSkin.Gold);
        for (int i = 0; i < dungeons.Length; i++)
        {
            bool done = TierLadder.Cleared(dungeons[i].Scene);
            float x = 22 + i % 2 * 350, y = 397 + i / 2 * 23;
            Text(new Rect(x, y, 235, 23), dungeons[i].Name, detail, done ? AtlasBoardSkin.Muted : AtlasBoardSkin.Light);
            string state = done ? "Cleared" : !TierLadder.NearLevel(dungeons[i].Scene, player) && !LevelSync.Active ? "Needs level sync" : $"Level {dungeons[i].MinLevel}–{dungeons[i].MaxLevel}";
            Text(new Rect(x + 212, y, 125, 23), state, detail, done ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted);
        }
    }

    private void DrawRebirth(Stats player)
    {
        rebirthText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        rebirthNumber ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleRight };
        var inventory = GameData.PlayerInv;
        if (inventory == null || !Rebirth.Ready) { Text(new Rect(22, 238, 700, 30), "Your character is still loading.", detail, AtlasBoardSkin.Muted); return; }
        string blocked = Rebirth.Blocked(player);

        // What this life is worth.
        Text(new Rect(22, 226, 340, 30), "This life", heading, AtlasBoardSkin.Gold);
        float y = 262;
        var parts = Rebirth.Score(inventory, out int total);
        foreach (var (name, points) in parts)
        {
            Text(new Rect(22, y, 250, 23), name, detail, AtlasBoardSkin.Light);
            Text(new Rect(272, y, 74, 23), $"{points:N0}", rebirthNumber, AtlasBoardSkin.Light);
            y += 24;
        }
        AtlasBoardSkin.Rule(22, y + 3, 324);
        Text(new Rect(22, y + 8, 250, 25), "Score", detail, AtlasBoardSkin.Gold);
        Text(new Rect(272, y + 8, 74, 25), $"{total:N0}", rebirthNumber, AtlasBoardSkin.Gold);
        int earned = total / Rebirth.PointsPerAscension;
        Text(new Rect(22, y + 36, 324, 46), $"Pays {earned} ascension point{(earned == 1 ? "" : "s")}: one for every {Rebirth.PointsPerAscension:N0}.", rebirthText, AtlasBoardSkin.Light);
        Text(new Rect(22, 516, 330, 118), "Lost: level, worn gear, backpack, gold, seals, spell levels, constellation points, contracts and journal progress."
            + "\nKept: ascensions, spell rebirth bonuses, open tiers, looks, materials, scrolls, tools, one heirloom and the shared bank. Strong gear stored there has to wait for your level.", rebirthText, AtlasBoardSkin.Muted);

        // One thing to take along.
        Text(new Rect(378, 226, 350, 30), "Heirloom", heading, AtlasBoardSkin.Gold);
        var choices = Rebirth.Heirlooms(inventory).ToArray();
        if (rebirthHeirloom != null && (!choices.Contains(rebirthHeirloom) || rebirthHeirloom.MyItem.Id != rebirthItem)) { rebirthHeirloom = null; rebirthConfirming = false; }
        rebirthScroll = GUI.BeginScrollView(new Rect(378, 262, 350, 366), rebirthScroll, new Rect(0, 0, 328, (choices.Length + 1) * 31));
        try
        {
            if (GUI.Button(new Rect(0, 0, 326, 28), "Take nothing", rebirthHeirloom == null ? theme.Action : theme.Tab)) { rebirthHeirloom = null; rebirthConfirming = false; }
            for (int i = 0; i < choices.Length; i++)
                if (GUI.Button(new Rect(0, (i + 1) * 31, 326, 28), DungeonContracts.RankedName(choices[i].MyItem, choices[i].Quantity), rebirthHeirloom == choices[i] ? theme.Action : theme.Tab))
                {
                    rebirthHeirloom = choices[i]; rebirthItem = choices[i].MyItem.Id; rebirthConfirming = false;
                }
        }
        finally { GUI.EndScrollView(); }

        // The life to come.
        Text(new Rect(760, 226, 370, 30), "Next life", heading, AtlasBoardSkin.Gold);
        int most = TierLadder.Unlocked;
        if (rebirthTier < Rebirth.WorldTier || rebirthTier > most) rebirthTier = Rebirth.WorldTier;
        if (HeroicButton(new Rect(760, 264, 34, 29), "‹", rebirthTier > Rebirth.WorldTier)) { rebirthTier--; rebirthConfirming = false; }
        if (HeroicButton(new Rect(1096, 264, 34, 29), "›", rebirthTier < most)) { rebirthTier++; rebirthConfirming = false; }
        Text(new Rect(800, 264, 290, 29), rebirthTier == 0 ? "Normal world" : $"World Tier {rebirthTier} · {TierWorlds.NameOf(rebirthTier)}", centered, AtlasBoardSkin.Light);
        Text(new Rect(760, 299, 370, 66), rebirthTier == 0 ? "No minimum difficulty and no bonus."
            : $"Your lowest difficulty for the whole life. +{Rebirth.ExperiencePerTier * rebirthTier:P0} experience, +{Rebirth.LootPerTier * rebirthTier:P0} chance of gear and +{Rebirth.TierShare * rebirthTier:P0} score.", rebirthText, AtlasBoardSkin.Muted);
        Text(new Rect(760, 368, 370, 26), "Vows, for a better score", detail, AtlasBoardSkin.Gold);
        for (int i = 0; i < Rebirth.Vows.Length; i++)
        {
            var vow = Rebirth.Vows[i];
            if (GUI.Button(new Rect(760, 398 + i * 33, 370, 29), $"{Rebirth.Title(vow)}: {Rebirth.Describe(vow)} · +{Rebirth.Share(vow):P0}", (rebirthVows & vow) != 0 ? theme.Action : theme.Tab)) { rebirthVows ^= vow; rebirthConfirming = false; }
        }
        if (blocked != null) rebirthConfirming = false;
        if (!rebirthConfirming)
        {
            if (HeroicButton(new Rect(760, 508, 185, 32), "Rebirth", blocked == null)) { rebirthConfirming = true; rebirthMessage = ""; }
            Text(new Rect(760, 546, 370, 84), blocked ?? (rebirthMessage.Length > 0 ? rebirthMessage : "Always your choice. Stand somewhere safe: you will be level 1 at this very spot."), rebirthText, AtlasBoardSkin.Muted);
            return;
        }
        if (HeroicButton(new Rect(760, 508, 225, 32), "Begin again at level 1", true))
        {
            rebirthMessage = Rebirth.Begin(fusion, rebirthTier, rebirthVows, rebirthHeirloom) ?? "You are reborn.";
            rebirthConfirming = false; rebirthHeirloom = null; rebirthTier = -1;
        }
        if (GUI.Button(new Rect(995, 508, 100, 32), "Cancel", theme.Tab)) rebirthConfirming = false;
        Text(new Rect(760, 546, 370, 84), (rebirthHeirloom == null ? "You take no heirloom. " : $"You take {rebirthHeirloom.MyItem.ItemName}. ") + "Everything under Lost is gone for good, except for a copy of your character kept beside the mod's files.", rebirthText, AtlasBoardSkin.Light);
    }
}
