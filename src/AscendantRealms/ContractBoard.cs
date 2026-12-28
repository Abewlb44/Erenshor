using System;
using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using HarmonyLib;
using UnityEngine;

// The contract board window, opened from a button beside Well Travel at any well: the area's contracts on one tab, the
// seal shop on the other. Rewards are shown as item icons; hovering one opens the game's own item window with its stats.
public partial class AscendantRealmsPlugin
{
    private static readonly Color EasyColor = new Color(.62f, .92f, .55f), MediumColor = new Color(.98f, .90f, .52f),
        VeteranColor = new Color(.55f, .80f, 1f), EliteColor = new Color(.86f, .62f, 1f),
        ImpossibleColor = new Color(1f, .38f, .38f), GrandColor = new Color(1f, .62f, .36f);
    private const float Cell = 44f, RowHeight = 100f;
    private Rect contractButton, contractWindow;
    private bool contractsOpen, sealShop;
    private int contractStat;
    private string contractMessage;
    // The fusion rank the seal shop's equipment is shown and sold at.
    private int shopRank;
    private Vector2 contractScroll;
    private GUIStyle bossBannerStyle, cellCount;
    // Hover state for the reward icons: what the pointer is over this frame and what the game's item window shows.
    private Item hoveredReward, shownReward;
    private int hoveredQuality = 1;
    private Vector2 hoveredAt;
    private bool viewHovered;
    private static readonly System.Reflection.MethodInfo CloseItemWindow = AccessTools.DeclaredMethod(typeof(ItemInfoWindow), "CloseItemWindow");

    private void UpdateContractButton() =>
        contractButton = travelButton.width > 0
            ? new Rect(Mathf.Min(travelButton.xMax + 6, Screen.width - 154), travelButton.y, 150, 28) : default;

    private bool CloseContractBoard()
    {
        if (!contractsOpen) return false;
        contractsOpen = false;
        contractWindow = default;
        escapeClosedFrame = Time.frameCount;
        ShowRewardTooltip(null);
        return true;
    }

    private void DrawBossBanner()
    {
        bossBannerStyle ??= theme.Label(20, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold, wrap: false);
        TierBossMechanics.Draw(bossBannerStyle);
    }

    internal static Color GradeColor(DungeonContracts.Grade grade) => grade switch
    {
        DungeonContracts.Grade.Easy => EasyColor,
        DungeonContracts.Grade.Medium => MediumColor,
        DungeonContracts.Grade.Veteran => VeteranColor,
        DungeonContracts.Grade.Impossible => ImpossibleColor,
        DungeonContracts.Grade.Elite => EliteColor,
        DungeonContracts.Grade.Grand => GrandColor,
        _ => AtlasBoardSkin.Light
    };

    // The game's own item window beside the board, or closed.
    private void ShowRewardTooltip(Item item)
    {
        if (item == shownReward) return;
        var window = GameData.ItemInfoWindow;
        shownReward = item;
        if (window == null) return;
        if (item == null) { CloseItemWindow?.Invoke(window, null); return; }
        DisplayRewardWindow(item, hoveredAt);
    }

    private static readonly System.Reflection.FieldInfo InspectParent = AccessTools.Field(typeof(ItemInfoWindow), "ParentWindow");

    // The game opens its item window at the mouse, which is over the board, and the board would hide it. It is moved
    // beside the board instead: right of it where it fits, otherwise left, with its top at the hovered icon (screen pixels,
    // y up; the game's interface canvas overlays the screen, so its corners are screen pixels).
    private void DisplayRewardWindow(Item item, Vector2 at)
    {
        var window = GameData.ItemInfoWindow;
        if (window == null || item == null) return;
        window.DisplayItem(item, at, hoveredQuality, GameData.PlayerInv);
        var panel = (InspectParent?.GetValue(window) as GameObject)?.transform as RectTransform;
        if (panel == null) return;
        Canvas.ForceUpdateCanvases();
        var corners = new Vector3[4];
        panel.GetWorldCorners(corners);
        float panelWidth = corners[2].x - corners[0].x, panelHeight = corners[1].y - corners[0].y;
        float left = contractWindow.xMax + 8 + panelWidth <= Screen.width ? contractWindow.xMax + 8 : Mathf.Max(0, contractWindow.x - 8 - panelWidth);
        float top = Mathf.Clamp(at.y, panelHeight, Screen.height);
        panel.position += new Vector3(left - corners[0].x, top - corners[1].y, 0);
    }

    // One reward icon with an optional count or note in its corner; hovering it shows the item's details.
    private void RewardCell(float x, float y, Item item, string corner, int quality = 1)
    {
        var rect = new Rect(x, y, Cell, Cell);
        if (Event.current.type == EventType.Repaint)
        {
            var previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .45f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = new Color(AtlasBoardSkin.Gold.r, AtlasBoardSkin.Gold.g, AtlasBoardSkin.Gold.b, .55f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1, rect.width, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 1, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.xMax - 1, rect.y, 1, rect.height), Texture2D.whiteTexture);
            GUI.color = previous;
            var sprite = item?.ItemIcon;
            if (sprite != null && sprite.texture != null)
            {
                var area = sprite.textureRect;
                var texture = sprite.texture;
                GUI.DrawTextureWithTexCoords(new Rect(rect.x + 3, rect.y + 3, Cell - 6, Cell - 6), texture,
                    new Rect(area.x / texture.width, area.y / texture.height, area.width / texture.width, area.height / texture.height));
            }
        }
        if (!string.IsNullOrEmpty(corner))
        {
            cellCount ??= theme.Label(13, Color.white, TextAnchor.LowerRight, FontStyle.Bold, wrap: false);
            var shadow = new Rect(rect.x, rect.y, Cell - 2, Cell - 1);
            Text(new Rect(shadow.x + 1, shadow.y + 1, shadow.width, shadow.height), corner, cellCount, Color.black);
            Text(shadow, corner, cellCount, Color.white);
        }
        if (item != null && viewHovered && Event.current.type == EventType.Repaint && rect.Contains(Event.current.mousePosition))
        {
            hoveredReward = item;
            hoveredQuality = quality;
            // The game places its window from a slot position in screen pixels with y up: just right of the board.
            var top = GUIUtility.GUIToScreenPoint(new Vector2(rect.xMax, rect.y));
            hoveredAt = new Vector2(contractWindow.xMax + 8, Screen.height - top.y);
        }
    }

    // The reward as icons (gear piece, essence, material, stat scroll) followed by gold, experience and seals.
    private void RewardRow(float x, float y, float width, DungeonContracts.Reward reward, bool grand)
    {
        if (reward.Item != null) { RewardCell(x, y, reward.Item, reward.Quality > 1 ? $"+{EquipmentFusion.RankOf(reward.Quality)}" : null, reward.Quality); x += Cell + 6; }
        RewardCell(x, y, EquipmentEnchantments.Essence(), reward.Essence.ToString()); x += Cell + 6;
        if (reward.Materials > 0)
        {
            RewardCell(x, y, EquipmentEnchantments.Material(reward.Material), reward.Materials.ToString());
            x += Cell + 6;
        }
        if (reward.ScrollChance > 0f)
        {
            // The Grand Contract pays the stat picked above; the others roll a random stat, so their icon cycles.
            int turn = (int)(Time.realtimeSinceStartup / 1.2f), shown = grand ? contractStat : reward.Stats != null ? reward.Stats[turn % reward.Stats.Length] : turn % FusionGameplay.StatScrollStats;
            var scroll = FusionGameplay.ContractStatScroll(shown, reward.Tier);
            string odds = reward.ScrollChance >= 1f ? "?" : $"{reward.ScrollChance * 100:0}%";
            RewardCell(x, y, scroll, grand ? null : reward.Scrolls > 1 ? $"{reward.Scrolls}×{odds}" : odds);
            x += Cell + 6;
        }
        string extra = $"{reward.Gold:N0} gold\n{reward.Experience:N0} xp · {reward.Seals} seal{(reward.Seals == 1 ? "" : "s")}";
        Text(new Rect(x + 4, y, width - x, Cell), extra, detail, AtlasBoardSkin.Gold);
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
        bool repaint = Event.current.type == EventType.Repaint;
        if (repaint) hoveredReward = null;
        float width = Mathf.Min(820, Screen.width - 20);
        float height = Mathf.Min(700, Screen.height - 20);
        contractWindow = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        skin.Panel(contractWindow);
        GUI.BeginGroup(contractWindow);
        try
        {
            string zone = DungeonContracts.OfferScene != null ? DungeonContracts.ZoneName(DungeonContracts.OfferScene) : "this area";
            Text(new Rect(15, 7, width - 65, 34), $"Contract Board · {zone}", heading, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(width - 43, 9, 29, 24), "×", theme.Tab)) { CloseContractBoard(); return; }
            var left = DungeonContracts.UntilRotation;
            var weekLeft = DungeonContracts.UntilWeek;
            Text(new Rect(15, 41, width - 30, 22), $"New contracts in {(int)left.TotalHours}h {left.Minutes}m · New Grand Contract in {weekLeft.Days}d {weekLeft.Hours}h"
                + $" · {TierLadder.TierName(DungeonContracts.ContractTier)} seals: {DungeonContracts.Seals}", detail, AtlasBoardSkin.Gold);

            if (GUI.Button(new Rect(15, 68, 130, 27), "Contracts", sealShop ? theme.Tab : theme.ActiveTab)) { sealShop = false; contractScroll = Vector2.zero; }
            if (GUI.Button(new Rect(151, 68, 130, 27), "Seal shop", sealShop && !raidMarks ? theme.ActiveTab : theme.Tab)) { sealShop = true; raidMarks = false; contractScroll = Vector2.zero; }
            if (GUI.Button(new Rect(287, 68, 130, 27), "Raid marks", sealShop && raidMarks ? theme.ActiveTab : theme.Tab)) { sealShop = raidMarks = true; contractScroll = Vector2.zero; }

            // The shop shows every stat at once; only the Grand Contract's scroll needs one picked.
            if (!sealShop)
            {
                int stats = FusionGameplay.StatScrollStats;
                Text(new Rect(424, 69, 170, 26), "Grand Contract scroll:", detail, AtlasBoardSkin.Light);
                if (GUI.Button(new Rect(596, 69, 26, 26), "‹", theme.Tab)) contractStat = (contractStat + stats - 1) % stats;
                Text(new Rect(626, 69, 96, 26), FusionGameplay.StatScrollStatName(contractStat), detail, AtlasBoardSkin.Gold);
                if (GUI.Button(new Rect(722, 69, 26, 26), "›", theme.Tab)) contractStat = (contractStat + 1) % stats;
            }

            var view = new Rect(13, 104, width - 26, height - 150);
            viewHovered = view.Contains(Event.current.mousePosition);
            if (sealShop && raidMarks) DrawRaidMarks(view);
            else if (sealShop) DrawSealShop(view);
            else DrawContracts(view);
            Text(new Rect(15, height - 42, width - 30, 36), contractMessage ?? (sealShop && raidMarks
                ? "Raid bosses leave marks on Heroic Tiers, the last boss more, and one more for each vow sworn. Every raid and every tier has its own."
                : sealShop ? $"This shop takes only {TierLadder.TierName(DungeonContracts.ContractTier)} seals, earned on that difficulty. Every Heroic Tier has its own."
                    + (DungeonContracts.AllSeals() is string held && held.Length > 0 ? $" You have: {held}." : "")
                : "Each contract pays the random piece of equipment shown, better on harder contracts and higher Heroic Tiers. Hover an icon for its details."),
                detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndGroup(); }
        if (repaint) ShowRewardTooltip(hoveredReward);
    }

    private void DrawContracts(Rect view)
    {
        var player = GameData.PlayerStats;
        var activeList = DungeonContracts.Active.OrderBy(contract => contract.Kind != DungeonContracts.Kind.Grand).ToArray();
        var offers = DungeonContracts.Available.ToArray();
        var grand = DungeonContracts.GrandOffer;
        bool grandHeld = activeList.Any(contract => contract.Kind == DungeonContracts.Kind.Grand);
        float content = (activeList.Length + offers.Length + (grand != null && !grandHeld ? 1 : 0)) * RowHeight + 172;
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
                string where = contract.Scene != null && contract.Scene != DungeonContracts.OfferScene ? $" · {DungeonContracts.ZoneName(contract.Scene)}" : "";
                if (ContractRow(contract, ref y, inner, $" — {contract.State} · {DungeonContracts.SlotName(DungeonContracts.PaidSlot(contract, player))}{where}",
                    done ? "Claim" : "Abandon", true, done ? theme.Action : theme.Tab, player))
                {
                    if (done) DungeonContracts.Claim(contract, contractStat, out contractMessage);
                    else { DungeonContracts.Abandon(contract); contractMessage = "Contract abandoned. You can accept it again on its board."; }
                }
            }
            if (activeList.Length == 0) { Text(new Rect(3, y, inner, 22), "None. Accept one below.", detail, AtlasBoardSkin.Muted); y += 26; }
            if (grand != null && !grandHeld)
            {
                Text(new Rect(3, y + 4, inner, 22), "This week", detail, AtlasBoardSkin.Light);
                y += 30;
                bool can = DungeonContracts.CanAccept(grand, out string reason);
                if (ContractRow(grand, ref y, inner, can ? "" : " — " + reason, "Accept", can, theme.Action, player))
                    DungeonContracts.Accept(grand, out contractMessage);
            }
            Text(new Rect(3, y + 4, inner, 22), "Available here", detail, AtlasBoardSkin.Light);
            y += 26;
            if (offers.Length > 0 && player != null)
            {
                string here = DungeonContracts.OfferScene;
                string dungeons = DungeonContracts.ContractTier >= 1 && DungeonContracts.Synced(offers[0]) && DungeonLoot.HasTable(here)
                    ? $" Equipment from {DungeonContracts.ZoneName(DungeonContracts.BestDungeon(player))} (level sync)."
                    : DungeonContracts.ContractTier >= 1 ? $" Equipment is what drops here, at Tier {DungeonContracts.ContractTier}." : " Equipment is what drops here.";
                Text(new Rect(3, y, inner, 42), $"This area pays extra {AreaRewards.ExtraName(here)}; its scrolls are {AreaRewards.StatNames(here)}.{dungeons}", detail, AtlasBoardSkin.Gold);
                y += 44;
            }
            else y += 4;
            if (offers.Length == 0)
                Text(new Rect(3, y, inner, 40), "No contracts at this well: this area has no enemies to fight. The Grand Contract and seal shop are still open.",
                    detail, AtlasBoardSkin.Muted);
            foreach (var offer in offers)
            {
                bool can = DungeonContracts.CanAccept(offer, out string reason);
                if (ContractRow(offer, ref y, inner, can ? "" : " — " + reason, "Accept", can, theme.Action, player))
                    DungeonContracts.Accept(offer, out contractMessage);
            }
        }
        finally { GUI.EndScrollView(); }
    }

    // One contract: grade and title, description, reward icons and its button. True when the button was pressed.
    private bool ContractRow(DungeonContracts.Contract contract, ref float y, float inner, string suffix, string button, bool enabled,
        GUIStyle style, Stats player)
    {
        var grade = contract.Grade;
        var reward = DungeonContracts.Preview(contract, player);
        string tierTag = reward.Tier > 0 ? $" · Tier {reward.Tier}" : "";
        Text(new Rect(3, y, inner - 130, 22), $"[{DungeonContracts.GradeName(grade)}{tierTag}] {DungeonContracts.Title(contract)}{suffix}", detail,
            enabled ? GradeColor(grade) : AtlasBoardSkin.Muted);
        Text(new Rect(3, y + 21, inner - 6, 22), DungeonContracts.Describe(contract), detail, AtlasBoardSkin.Muted);
        RewardRow(3, y + 47, inner - 130, reward, grade == DungeonContracts.Grade.Grand);
        bool was = GUI.enabled;
        GUI.enabled = was && enabled;
        bool pressed = GUI.Button(new Rect(inner - 112, y + 40, 104, 28), button, style);
        GUI.enabled = was;
        y += RowHeight;
        return pressed;
    }

    // Everything the shop sells on one page, two to a row: a piece for every slot, every stat scroll, then the rest.
    private void DrawSealShop(Rect view)
    {
        var player = GameData.PlayerStats;
        const float entry = 52f;
        float inner = view.width - 18, column = inner / 2;
        int tier = DungeonContracts.ContractTier;
        string dungeon = player == null ? "" : AreaRewards.DungeonNames(DungeonContracts.OfferScene, player.Level);
        var slots = DungeonContracts.RewardSlots;
        int stats = FusionGameplay.StatScrollStats;
        shopBuilt = false;
        float content = 3 * 32 + 34 + entry * ((slots.Length + 1) / 2 + (stats + 1) / 2 + 1) + 8;
        contractScroll = GUI.BeginScrollView(view, contractScroll, new Rect(0, 0, inner, content));
        try
        {
            float y = 0;
            void Header(string text) { Text(new Rect(3, y + 4, inner, 22), text, detail, AtlasBoardSkin.Light); y += 32; }
            Header(tier >= 1 && dungeon.Length > 0
                ? $"Equipment · Tier {tier}, what drops here. Slots it has nothing for come from nearby dungeons."
                : "Equipment · what drops here, for your class. New stock when the contracts change. Heroic Tiers sell tiered pieces.");
            Text(new Rect(3, y + 2, 92, 24), "Fusion rank", detail, AtlasBoardSkin.Muted);
            float cell = Mathf.Min(46f, (inner - 250f) / 11f);
            for (int rank = 0; rank <= EquipmentFusion.MaxRank; rank++)
                if (GUI.Button(new Rect(97 + rank * (cell + 2), y, cell, 25), "+" + rank, rank == shopRank ? theme.Action : theme.Tab)) shopRank = rank;
            Text(new Rect(97 + 11 * (cell + 2) + 6, y + 2, 150, 24), shopRank == 0 ? "" : $"+{EquipmentFusion.Growth(shopRank) * 100f:0}% strength", detail, AtlasBoardSkin.Gold);
            y += 34;
            for (int i = 0; i < slots.Length; i++)
                ShopEntry(i % 2 * column, y + i / 2 * entry, column, DungeonContracts.Purchase.Piece, slots[i], 0, DungeonContracts.SlotName(slots[i]), null, player);
            y += (slots.Length + 1) / 2 * entry;
            Header(tier >= 1 ? $"Stat scrolls · permanent, at Heroic Tier {tier} strength."
                : "Stat scrolls · permanent, stronger on Heroic Tiers.");
            for (int i = 0; i < stats; i++)
                ShopEntry(i % 2 * column, y + i / 2 * entry, column, DungeonContracts.Purchase.Scroll, slots[0], i, FusionGameplay.StatScrollStatName(i), null, player);
            y += (stats + 1) / 2 * entry;
            Header("Other");
            ShopEntry(0, y, column, DungeonContracts.Purchase.Essence, slots[0], 0, "Essence bundle", DungeonContracts.ShopEssenceCount.ToString(), player,
                $"With 1 {EquipmentEnchantments.GemName(EquipmentEnchantments.ContractMaterial(tier))}");
            ShopEntry(column, y, column, DungeonContracts.Purchase.Rebirth, slots[0], 0, "Rebirth Scroll", null, player, "Rebirths a skill below level 50");
        }
        finally { GUI.EndScrollView(); }
    }

    // One thing for sale: icon, what it is, the item's name and a button with its price.
    private void ShopEntry(float x, float y, float width, DungeonContracts.Purchase what, Item.SlotType slot, int stat, string title, string corner,
        Stats player, string note = null)
    {
        var item = ShopStock(what, player, slot, stat);
        int rank = what == DungeonContracts.Purchase.Piece ? DungeonContracts.ShopRank(item, shopRank) : 0;
        int price = DungeonContracts.Price(what, rank);
        RewardCell(x + 3, y, item, rank > 0 ? "+" + rank : corner, EquipmentFusion.StandardQuality(rank));
        float left = x + Cell + 11, room = width - Cell - 11 - 92;
        Text(new Rect(left, y, room, 21), title, detail, AtlasBoardSkin.Light);
        shopName ??= theme.Label(12, Color.white, TextAnchor.UpperLeft, FontStyle.Normal, wrap: false);
        Text(new Rect(left, y + 22, room, 20), note ?? item?.ItemName ?? "Nothing for this slot yet", shopName, AtlasBoardSkin.Gold);
        bool was = GUI.enabled;
        GUI.enabled = was && item != null && DungeonContracts.Seals >= price;
        if (GUI.Button(new Rect(x + width - 88, y + 8, 80, 28), $"{price} seals", theme.Action))
            DungeonContracts.Buy(what, slot, stat, out contractMessage, rank);
        GUI.enabled = was;
    }

    private GUIStyle shopName;
    private string shopStockKey;
    private bool shopBuilt;
    private readonly Dictionary<string, Item> shopStock = new Dictionary<string, Item>();

    // Drawing a tiered piece's icon takes a moment, so the stock is made one item at a time instead of all in one frame.
    private Item ShopStock(DungeonContracts.Purchase what, Stats player, Item.SlotType slot, int stat)
    {
        string stock = $"{DungeonContracts.OfferScene}|{DungeonContracts.ContractTier}|{player?.Level}|{player?.CharacterClass?.name}|{DungeonContracts.CurrentPeriod}";
        if (stock != shopStockKey) { shopStockKey = stock; shopStock.Clear(); }
        string key = $"{what}|{slot}|{stat}";
        if (shopStock.TryGetValue(key, out var item) && (item != null || (object)item == null)) return item;
        if (shopBuilt) return null;
        shopBuilt = true;
        return shopStock[key] = DungeonContracts.ShopItem(what, player, slot, stat);
    }
}