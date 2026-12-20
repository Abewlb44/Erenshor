using System.Linq;
using AscendantRealms;
using UnityEngine;

// The contract board window, opened from a button beside Well Travel at any well.
public partial class AscendantRealmsPlugin
{
    private Rect contractButton, contractWindow;
    private bool contractsOpen;
    private int contractSlot;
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
        float width = Mathf.Min(640, Screen.width - 20);
        float height = Mathf.Min(560, Screen.height - 20);
        contractWindow = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        skin.Panel(contractWindow);
        GUI.BeginGroup(contractWindow);
        try
        {
            Text(new Rect(15, 7, width - 65, 34), "Contract Board", heading, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(width - 43, 9, 29, 24), "×", theme.Tab)) { CloseContractBoard(); return; }
            var left = DungeonContracts.UntilRotation;
            Text(new Rect(15, 41, width - 30, 22), $"New contracts in {(int)left.TotalHours}h {left.Minutes}m · Heroic Tier {HeroicRewards.ActiveTier}",
                detail, AtlasBoardSkin.Gold);
            var slot = DungeonContracts.RewardSlots[contractSlot];
            Text(new Rect(15, 66, 160, 26), "Reward slot:", detail, AtlasBoardSkin.Light);
            if (GUI.Button(new Rect(130, 66, 28, 26), "‹", theme.Tab))
                contractSlot = (contractSlot + DungeonContracts.RewardSlots.Length - 1) % DungeonContracts.RewardSlots.Length;
            Text(new Rect(164, 66, 120, 26), DungeonContracts.SlotName(slot), detail, AtlasBoardSkin.Gold);
            if (GUI.Button(new Rect(286, 66, 28, 26), "›", theme.Tab))
                contractSlot = (contractSlot + 1) % DungeonContracts.RewardSlots.Length;
            var player = GameData.PlayerStats;
            var preview = player != null ? DungeonContracts.RewardItem(player, slot, 0) : null;
            Text(new Rect(322, 66, width - 337, 26), preview != null ? $"e.g. {preview.ItemName}" : "No item for this slot yet: gold and experience only",
                detail, AtlasBoardSkin.Muted);

            var activeList = DungeonContracts.Active.ToArray();
            var offers = DungeonContracts.Available.ToArray();
            const int row = 66;
            float content = (activeList.Length + offers.Length) * row + 60;
            contractScroll = GUI.BeginScrollView(new Rect(13, 98, width - 26, height - 140), contractScroll, new Rect(0, 0, width - 44, content));
            try
            {
                float y = 0;
                Text(new Rect(3, y, width - 50, 22), $"Active ({activeList.Length}/{DungeonContracts.MaxActive})", detail, AtlasBoardSkin.Light);
                y += 24;
                foreach (var contract in activeList)
                {
                    Text(new Rect(3, y, width - 190, 22), $"{DungeonContracts.Title(contract)} — {contract.Progress}/{contract.Needed} · {DungeonContracts.SlotName(contract.Slot)}",
                        detail, contract.Done ? AtlasBoardSkin.Gold : AtlasBoardSkin.Light);
                    Text(new Rect(3, y + 22, width - 190, 40), DungeonContracts.Describe(contract), detail, AtlasBoardSkin.Muted);
                    if (contract.Done)
                    {
                        if (GUI.Button(new Rect(width - 150, y + 14, 100, 27), "Claim", theme.Action))
                            DungeonContracts.Claim(contract, out contractMessage);
                    }
                    else if (GUI.Button(new Rect(width - 150, y + 14, 100, 27), "Abandon", theme.Tab))
                    {
                        DungeonContracts.Abandon(contract);
                        contractMessage = "Contract abandoned.";
                    }
                    y += row;
                }
                if (activeList.Length == 0) { Text(new Rect(3, y, width - 50, 22), "None. Accept one below.", detail, AtlasBoardSkin.Muted); y += 26; }
                Text(new Rect(3, y + 6, width - 50, 22), "Available", detail, AtlasBoardSkin.Light);
                y += 30;
                foreach (var offer in offers)
                {
                    bool can = DungeonContracts.CanAccept(offer, out string reason);
                    Text(new Rect(3, y, width - 190, 22), DungeonContracts.Title(offer), detail, can ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
                    Text(new Rect(3, y + 22, width - 190, 40), DungeonContracts.Describe(offer) + (can ? "" : " " + reason), detail, AtlasBoardSkin.Muted);
                    bool enabled = GUI.enabled;
                    GUI.enabled = enabled && can;
                    if (GUI.Button(new Rect(width - 150, y + 14, 100, 27), "Accept", theme.Action))
                        DungeonContracts.Accept(offer, slot, out contractMessage);
                    GUI.enabled = enabled;
                    y += row;
                }
            }
            finally { GUI.EndScrollView(); }
            Text(new Rect(15, height - 38, width - 30, 30), contractMessage ?? "Rewards: gold, experience and an Erenshor item for your chosen slot. Claim at any well.",
                detail, AtlasBoardSkin.Muted);
        }
        finally { GUI.EndGroup(); }
    }
}
