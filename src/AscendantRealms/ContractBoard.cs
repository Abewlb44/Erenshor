using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

// The contract board window, opened from a button beside Well Travel at any well: contracts on one tab, the seal shop
// on the other.
public partial class AscendantRealmsPlugin
{
    private static readonly Color VeteranColor = new Color(.55f, .80f, 1f), EliteColor = new Color(.86f, .62f, 1f),
        GrandColor = new Color(1f, .62f, .36f);
    private Rect contractButton, contractWindow;
    private bool contractsOpen, sealShop;
    private int contractSlot, contractStat;
    private string contractMessage;
    private Vector2 contractScroll;
    private GUIStyle bossBannerStyle;

    private void UpdateContractButton() =>
        contractButton = travelButton.width > 0
            ? new Rect(Mathf.Min(travelButton.xMax + 6, Screen.width - 154), travelButton.y, 150, 28) : default;

    private bool CloseContractBoard()
    {
        if (!contractsOpen) return false;
        contractsOpen = false;
        contractWindow = default;
        escapeClosedFrame = Time.frameCount;
        return true;
    }

    private void DrawBossBanner()
    {
        bossBannerStyle ??= theme.Label(20, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, wrap: false);
        TierBossMechanics.Draw(bossBannerStyle);
    }

    private static Color GradeColor(DungeonContracts.Grade grade) => grade switch
    {
        DungeonContracts.Grade.Veteran => VeteranColor,
        DungeonContracts.Grade.Elite => EliteColor,
        DungeonContracts.Grade.Grand => GrandColor,
        _ => AtlasBoardSkin.Light
    };

    private static string RewardText(DungeonContracts.Reward reward, bool grand)
    {
        var parts = new List<string> { reward.Item != null ? reward.Item.ItemName : "no item for this slot" };
        parts.Add($"{reward.Gold:N0} gold");
        parts.Add($"{reward.Essence} Enchanting Essence");
        if (reward.Materials > 0) parts.Add($"{reward.Materials} {EquipmentEnchantments.GemName(reward.Material)}");
        if (reward.ScrollChance >= 1f) parts.Add(grand ? "a stat scroll of your choice" : "a stat scroll");
        else if (reward.ScrollChance > 0f) parts.Add($"{reward.ScrollChance * 100:0}% stat scroll");
        parts.Add($"{reward.Seals} seal{(reward.Seals == 1 ? "" : "s")}");
        return "Reward: " + string.Join(" · ", parts);
    }

    private void DrawContractBoard()
    {
        if (contractsOpen && wellTravel.Nearby == null) CloseContractBoard();
        if (!contractsOpen)
        {
            UpdateContractButton();
            if (contractButton.width > 0 && GUI.Button(contractButton, "Contracts", theme.Tab))
            {
                contractsOpen = true;
                contractMessage = DungeonContracts.Error;
                contractScroll = Vector2.zero;
                travelBind?.CloseBindWindow();
                travelButton = contractButton = default;
            }
            return;
        }
        float width = Mathf.Min(820, Screen.width - 20);
        float height = Mathf.Min(680, Screen.height - 20);
        contractWindow = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        skin.Panel(contractWindow);
        GUI.BeginGroup(contractWindow);
        try
        {
            Text(new Rect(15, 7, width - 65, 34), "Contract Board", heading, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(width - 43, 9, 29, 24), "×", theme.Tab)) { CloseContractBoard(); return; }
            var left = DungeonContracts.UntilRotation;
            var weekLeft = DungeonContracts.UntilWeek;
            Text(new Rect(15, 41, width - 30, 22), $"New contracts in {(int)left.TotalHours}h {left.Minutes}m · New Grand Contract in {weekLeft.Days}d {weekLeft.Hours}h"
                + $" · Heroic Tier {HeroicRewards.ActiveTier} · Contract Seals: {DungeonContracts.Seals}", detail, AtlasBoardSkin.Gold);

            if (GUI.Button(new Rect(15, 68, 130, 27), "Contracts", sealShop ? theme.Tab : theme.ActiveTab)) { sealShop = false; contractScroll = Vector2.zero; }
            if (GUI.Button(new Rect(151, 68, 130, 27), "Seal shop", sealShop ? theme.ActiveTab : theme.Tab)) { sealShop = true; contractScroll = Vector2.zero; }

            var slots = DungeonContracts.RewardSlots;
            contractSlot = Mathf.Clamp(contractSlot, 0, slots.Length - 1);
            var slot = slots[contractSlot];
            Text(new Rect(300, 69, 100, 26), "Reward slot:", detail, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(392, 69, 26, 26), "‹", theme.Tab)) contractSlot = (contractSlot + slots.Length - 1) % slots.Length;
            Text(new Rect(422, 69, 92, 26), DungeonContracts.SlotName(slot), detail, AtlasBoardSkin.Gold);
            if (GUI.Button(new Rect(514, 69, 26, 26), "›", theme.Tab)) contractSlot = (contractSlot + 1) % slots.Length;
            int stats = FusionGameplay.StatScrollStats;
            Text(new Rect(556, 69, 40, 26), "Stat:", detail, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(596, 69, 26, 26), "‹", theme.Tab)) contractStat = (contractStat + stats - 1) % stats;
            Text(new Rect(626, 69, 96, 26), FusionGameplay.StatScrollStatName(contractStat), detail, AtlasBoardSkin.Gold);
            if (GUI.Button(new Rect(722, 69, 26, 26), "›", theme.Tab)) contractStat = (contractStat + 1) % stats;

            var view = new Rect(13, 104, width - 26, height - 150);
            if (sealShop) DrawSealShop(view, slot);
            else DrawContracts(view, slot);
            Text(new Rect(15, height - 42, width - 30, 36), contractMessage ?? (sealShop
                ? "Every claimed contract pays Contract Seals: 1 Standard, 2 Veteran, 4 Elite, 10 Grand."
                : "Pick the reward slot before accepting: each contract pays an item for that slot. Claim at any well."),
                detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndGroup(); }
    }

    private void DrawContracts(Rect view, Item.SlotType slot)
    {
        var player = GameData.PlayerStats;
        var activeList = DungeonContracts.Active.OrderBy(contract => contract.Kind != DungeonContracts.Kind.Grand).ToArray();
        var offers = DungeonContracts.Available.ToArray();
        var grand = DungeonContracts.GrandOffer;
        bool grandHeld = activeList.Any(contract => contract.Kind == DungeonContracts.Kind.Grand);
        const int row = 84;
        float content = (activeList.Length + offers.Length + (grand != null && !grandHeld ? 1 : 0)) * row + 110;
        float inner = view.width - 18;
        contractScroll = GUI.BeginScrollView(view, contractScroll, new Rect(0, 0, inner, content));
        try
        {
            float y = 0;
            int counted = activeList.Count(contract => contract.Kind != DungeonContracts.Kind.Grand);
            Text(new Rect(3, y, inner, 22), $"Active ({counted}/{DungeonContracts.MaxActive})", detail, AtlasBoardSkin.Light);
            y += 26;
            foreach (var contract in activeList)
            {
                bool done = contract.Done;
                string action = done ? "Claim" : "Abandon";
                if (ContractRow(contract, ref y, inner, $" — {contract.Progress}/{contract.Needed} · {DungeonContracts.SlotName(contract.Slot)}",
                    action, true, done ? theme.Action : theme.Tab, player, slot))
                {
                    if (done) DungeonContracts.Claim(contract, contractStat, out contractMessage);
                    else { DungeonContracts.Abandon(contract); contractMessage = "Contract abandoned."; }
                }
            }
            if (activeList.Length == 0) { Text(new Rect(3, y, inner, 22), "None. Accept one below.", detail, AtlasBoardSkin.Muted); y += 26; }
            if (grand != null && !grandHeld)
            {
                Text(new Rect(3, y + 4, inner, 22), "This week", detail, AtlasBoardSkin.Light);
                y += 30;
                bool can = DungeonContracts.CanAccept(grand, out string reason);
                if (ContractRow(grand, ref y, inner, can ? "" : " — " + reason, "Accept", can, theme.Action, player, slot))
                    DungeonContracts.Accept(grand, slot, out contractMessage);
            }
            Text(new Rect(3, y + 4, inner, 22), "Available", detail, AtlasBoardSkin.Light);
            y += 30;
            foreach (var offer in offers)
            {
                bool can = DungeonContracts.CanAccept(offer, out string reason);
                if (ContractRow(offer, ref y, inner, can ? "" : " — " + reason, "Accept", can, theme.Action, player, slot))
                    DungeonContracts.Accept(offer, slot, out contractMessage);
            }
        }
        finally { GUI.EndScrollView(); }
    }

    // One contract: grade and title, description, reward line and its button. True when the button was pressed.
    private bool ContractRow(DungeonContracts.Contract contract, ref float y, float inner, string suffix, string button, bool enabled,
        GUIStyle style, Stats player, Item.SlotType slot)
    {
        var grade = contract.Grade;
        Text(new Rect(3, y, inner - 130, 22), $"[{DungeonContracts.GradeName(grade)}] {DungeonContracts.Title(contract)}{suffix}", detail,
            enabled ? GradeColor(grade) : AtlasBoardSkin.Muted);
        Text(new Rect(3, y + 21, inner - 130, 22), DungeonContracts.Describe(contract), detail, AtlasBoardSkin.Muted);
        var reward = DungeonContracts.Preview(contract, slot, player);
        Text(new Rect(3, y + 41, inner - 130, 40), RewardText(reward, grade == DungeonContracts.Grade.Grand), detail, AtlasBoardSkin.Gold);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool pressed = GUI.Button(new Rect(inner - 112, y + 22, 104, 28), button, style);
        GUI.enabled = was;
        y += 84;
        return pressed;
    }

    private void DrawSealShop(Rect view, Item.SlotType slot)
    {
        var player = GameData.PlayerStats;
        float inner = view.width - 18;
        int tier = HeroicRewards.ActiveTier;
        string dungeon = DungeonContracts.BestDungeon(player);
        var rows = new[]
        {
            (What: DungeonContracts.Purchase.Piece, Title: $"Gear piece: {DungeonContracts.SlotName(slot)}",
                Note: tier >= 1 && dungeon != null
                    ? $"A Tier {tier} piece from {DungeonContracts.ZoneName(dungeon)} (the tiered dungeon nearest your level) where it has one for this slot; otherwise an ordinary item for your level."
                    : "An ordinary Erenshor item for your level and class. On Heroic Tiers: a tiered dungeon piece."),
            (What: DungeonContracts.Purchase.Scroll, Title: $"Stat scroll: {FusionGameplay.StatScrollStatName(contractStat)}",
                Note: $"Permanently raises {FusionGameplay.StatScrollStatName(contractStat)}; Heroic Tier {tier} strength. Pick the stat above."),
            (What: DungeonContracts.Purchase.Essence, Title: "Essence bundle",
                Note: $"{DungeonContracts.ShopEssenceCount} Enchanting Essence and 1 {EquipmentEnchantments.GemName(EquipmentEnchantments.ContractMaterial(tier))}.")
        };
        GUI.BeginScrollView(view, Vector2.zero, new Rect(0, 0, inner, rows.Length * 84 + 30));
        try
        {
            float y = 0;
            Text(new Rect(3, y, inner, 22), $"You have {DungeonContracts.Seals} Contract Seals", detail, AtlasBoardSkin.Light);
            y += 30;
            foreach (var row in rows)
            {
                int price = DungeonContracts.Price(row.What);
                var item = row.What == DungeonContracts.Purchase.Essence ? null : CachedShopItem(row.What, player, slot);
                Text(new Rect(3, y, inner - 130, 22), $"{row.Title} — {price} seals", detail, AtlasBoardSkin.Light);
                Text(new Rect(3, y + 21, inner - 130, 40), row.Note, detail, AtlasBoardSkin.Muted);
                if (item != null) Text(new Rect(3, y + 58, inner - 130, 22), "You get: " + item.ItemName, detail, AtlasBoardSkin.Gold);
                bool was = GUI.enabled;
                GUI.enabled = was && DungeonContracts.Seals >= price;
                if (GUI.Button(new Rect(inner - 112, y + 22, 104, 28), "Buy", theme.Action))
                {
                    DungeonContracts.Buy(row.What, slot, contractStat, out contractMessage);
                    shopCacheKey = null;
                }
                GUI.enabled = was;
                y += 84;
            }
        }
        finally { GUI.EndScrollView(); }
    }

    private string shopCacheKey;
    private readonly Dictionary<DungeonContracts.Purchase, Item> shopCache = new Dictionary<DungeonContracts.Purchase, Item>();

    private Item CachedShopItem(DungeonContracts.Purchase what, Stats player, Item.SlotType slot)
    {
        string key = $"{slot}|{contractStat}|{HeroicRewards.ActiveTier}|{player?.Level}|{DungeonContracts.Purchases}|{DungeonContracts.CurrentPeriod}";
        if (key != shopCacheKey) { shopCacheKey = key; shopCache.Clear(); }
        if (!shopCache.TryGetValue(what, out var item)) shopCache[what] = item = DungeonContracts.ShopItem(what, player, slot, contractStat);
        return item;
    }
}
