using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AscendantRealms;

// The Raid marks page of the Contract Board: what each raid's marks buy, at the tier the board stands on.
public partial class AscendantRealmsPlugin
{
    private bool raidMarks;
    private int markRaid, markDesign, markBoss = -1;
    private string markStockKey;
    private bool markBuilt;
    private readonly Dictionary<string, Item> markStock = new Dictionary<string, Item>();

    private void DrawRaidMarks(Rect view)
    {
        var player = GameData.PlayerStats;
        int tier = DungeonContracts.ContractTier;
        var set = RaidSets.All[Mathf.Clamp(markRaid, 0, RaidSets.All.Length - 1)];
        const float entry = 52f;
        float inner = view.width - 18, column = inner / 2;
        markBuilt = false;
        wrapped ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        // Only slots this version of the game has gear for.
        var slots = DungeonLoot.SetSlots.Where(slot => DungeonContracts.RewardSlots.Contains(slot)).ToArray();
        if (markBoss >= 0 && RaidSets.Bosses[markBoss].Scene != set.Scene) markBoss = -1;
        int at = Math.Max(1, tier);
        var shown = new List<(string Text, bool On)>();
        foreach (int need in new[] { 2, 4, 6 })
        {
            shown.Add(($"{need} pieces: {RaidSets.BonusText(set.Set, need, at)}", RaidSets.Pieces(set.Set) >= need));
            if (need == 4) shown.Add(($"5 of {RaidSets.VersionName(set.Set, at)} (Tier {at}): {RaidSets.VersionText(set.Set, at)}", RaidSets.WholeTier(set.Set) == at));
        }
        if (markBoss >= 0)
        {
            var boss = RaidSets.Bosses[markBoss];
            shown.Add(($"{boss.Name}, 2 marked: {RaidSets.TwoText(boss, RaidSets.Strength(at))}", RaidSets.MarkCount(boss.Mark) >= 2));
            shown.Add(($"{boss.Name}, 3 marked: {boss.Three(RaidSets.Strength(at))}", RaidSets.MarkCount(boss.Mark) >= 3));
        }
        var lines = shown.Select(line => line.Text).ToArray();
        var heights = lines.Select(line => wrapped.CalcHeight(new GUIContent(line), inner - 8)).ToArray();
        string power = $"{set.Relic}: {RaidSets.RelicText(set.Set, Math.Max(1, RaidVault.StageOf(set.Scene, Math.Max(1, tier))))}";
        float powerHeight = wrapped.CalcHeight(new GUIContent(power), inner - 8);
        float content = 36 + 30 + heights.Sum() + 5 * heights.Length + 14 + 34 + 32 + entry * ((slots.Length + 1) / 2) + 32 + entry + powerHeight + 12;
        contractScroll = GUI.BeginScrollView(view, contractScroll, new Rect(0, 0, inner, content));
        try
        {
            float y = 0, tab = inner / RaidSets.All.Length;
            for (int i = 0; i < RaidSets.All.Length; i++)
                if (GUI.Button(new Rect(i * tab, y, tab - 6, 27), $"{RaidSets.All[i].Name} · {RaidVault.Marks(RaidSets.All[i].Scene, tier)}", i == markRaid ? theme.ActiveTab : theme.Tab)) { markRaid = i; markDesign = 0; markBoss = -1; }
            y += 36;
            string zone = TravelZones.Find(set.Scene)?.Name ?? set.Scene;
            Text(new Rect(3, y + 2, inner, 22), tier < 1 ? $"{zone} · These are the Tier 1 pieces. Raise the difficulty to earn marks and buy them." : $"{zone} · Tier {tier} marks: {RaidVault.Marks(set.Scene, tier)} · you wear {RaidSets.Pieces(set.Set)} of 6", detail, AtlasBoardSkin.Gold);
            y += 30;
            for (int i = 0; i < lines.Length; i++) { Text(new Rect(3, y, inner - 8, heights[i] + 2), lines[i], wrapped, shown[i].On ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted); y += heights[i] + 5; }
            y += 14;
            // The mark of one of its bosses, for a little more.
            var bosses = Enumerable.Range(0, RaidSets.Bosses.Length).Where(i => RaidSets.Bosses[i].Scene == set.Scene).ToArray();
            float place = (inner - 6) / (bosses.Length + 1);
            if (GUI.Button(new Rect(0, y, place - 5, 26), "No mark", markBoss < 0 ? theme.ActiveTab : theme.Tab)) markBoss = -1;
            for (int i = 0; i < bosses.Length; i++)
                if (GUI.Button(new Rect((i + 1) * place, y, place - 5, 26), ShortBoss(RaidSets.Bosses[bosses[i]].Boss), markBoss == bosses[i] ? theme.ActiveTab : theme.Tab)) markBoss = bosses[i];
            y += 34;
            Text(new Rect(3, y + 4, inner - 130, 22), "Set pieces your class can wear", detail, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(inner - 124, y, 118, 26), "Other designs", theme.Tab)) markDesign++;
            y += 32;
            for (int i = 0; i < slots.Length; i++) MarkEntry(i % 2 * column, y + i / 2 * entry, column, set, slots[i], tier, player);
            y += (slots.Length + 1) / 2 * entry;
            Text(new Rect(3, y + 4, inner, 22), $"Raid relic · awakened {RaidVault.Awakened(set.Scene)} of {RaidSets.Stages}" + (RaidVault.VowsLeft(set.Scene) > 0 ? $", {RaidVault.VowsLeft(set.Scene)} more vows to the next" : ""), detail, AtlasBoardSkin.Light);
            y += 32;
            MarkEntry(0, y, column, set, null, tier, player);
            y += entry;
            Text(new Rect(3, y, inner - 8, powerHeight + 2), power, wrapped, AtlasBoardSkin.Light);
        }
        finally { GUI.EndScrollView(); }
    }

    private static string ShortBoss(string boss) => boss.Split(',')[0].Replace("Animation of ", "").Replace("Elementalist ", "").Replace(" the Tactician", "").Replace("The ", "").Replace("Warder of ", "W. of ");

    private GUIStyle wrapped;

    private void MarkEntry(float x, float y, float width, RaidSets.Info set, Item.SlotType? slot, int tier, Stats player)
    {
        var item = MarkStock(set, slot, tier, player);
        int price = slot == null ? RaidVault.RelicPrice : RaidVault.PiecePrice + (markBoss >= 0 ? RaidVault.MarkPrice : 0);
        RewardCell(x + 3, y, item, null);
        float left = x + Cell + 11, room = width - Cell - 11 - 92;
        Text(new Rect(left, y, room, 21), slot == null ? "Relic" : DungeonContracts.SlotName(slot.Value), detail, AtlasBoardSkin.Light);
        shopName ??= theme.Label(12, Color.white, TextAnchor.UpperLeft, FontStyle.Normal, wrap: false);
        Text(new Rect(left, y + 22, room, 20), item?.ItemName ?? "Nothing for this slot", shopName, AtlasBoardSkin.Gold);
        bool was = GUI.enabled;
        GUI.enabled = was && tier >= 1 && item != null && RaidVault.Marks(set.Scene, tier) >= price;
        if (GUI.Button(new Rect(x + width - 88, y + 8, 80, 28), $"{price} marks", theme.Action)) RaidVault.Buy(set.Scene, slot, tier, markDesign, out contractMessage, slot == null ? -1 : markBoss);
        GUI.enabled = was;
    }

    // One picture a frame, like the seal shop.
    private Item MarkStock(RaidSets.Info set, Item.SlotType? slot, int tier, Stats player)
    {
        // Normal has no pieces of its own, so it shows what Tier 1 sells.
        tier = Math.Max(1, tier);
        string stock = $"{set.Scene}|{tier}|{player?.CharacterClass?.name}|{markDesign}|{markBoss}";
        if (stock != markStockKey) { markStockKey = stock; markStock.Clear(); }
        string key = slot?.ToString() ?? "relic";
        if (markStock.TryGetValue(key, out var item) && (item != null || (object)item == null)) return item;
        if (markBuilt) return null;
        markBuilt = true;
        return markStock[key] = RaidVault.Offer(set.Scene, slot, tier, player, markDesign, markBoss);
    }

    internal int NormalMarksForTest(int raid)
    {
        markBoss = -1;
        return DungeonLoot.SetSlots.Where(slot => DungeonContracts.RewardSlots.Contains(slot)).Select(slot => (Item.SlotType?)slot).Append(null)
            .Count(slot => { markBuilt = false; return MarkStock(RaidSets.All[raid], slot, 0, GameData.PlayerStats)?.ItemIcon == null; });
    }
    internal void ShowMarksForTest(int raid, int boss = -1) { markBoss = boss; contractsOpen = sealShop = raidMarks = true; markRaid = raid; contractScroll = Vector2.zero; }
}
