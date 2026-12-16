using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private int selectedHeroicSlot;
    private string slotFeedback = "";
    private GUIStyle slotNameStyle, slotProgressStyle;
    private static readonly string[] AttunementNumerals = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };

    private static string AttunementNumber(int stage) =>
        stage > 0 && stage < AttunementNumerals.Length ? AttunementNumerals[stage] : stage.ToString();

    private void DrawHeroicSlots(Stats player)
    {
        var slots = HeroicSlots.Layout;
        if (!HeroicSlots.Available || slots == null || slots.Length == 0)
        {
            Text(new Rect(22, 238, 750, 30), "Slot Attunement is unavailable with this Heroic provider.", detail, AtlasBoardSkin.Muted);
            return;
        }
        slotNameStyle ??= new GUIStyle(detail) { alignment = TextAnchor.MiddleLeft, wordWrap = false, clipping = TextClipping.Clip };
        slotProgressStyle ??= new GUIStyle(slotNameStyle) { alignment = TextAnchor.MiddleRight };
        selectedHeroicSlot = Mathf.Clamp(selectedHeroicSlot, 0, slots.Length - 1);
        for (int i = 0; i < slots.Length; i++)
        {
            var entry = slots[i];
            var progress = HeroicSlots.Progress(entry.Type, entry.Secondary);
            var row = new Rect(22, 228 + i * 26, 355, 23);
            if (GUI.Button(row, "", selectedHeroicSlot == i ? theme.Action : theme.Tab))
            {
                selectedHeroicSlot = i;
                slotFeedback = "";
            }
            var color = selectedHeroicSlot == i ? AtlasBoardSkin.Ink : AtlasBoardSkin.Light;
            Text(new Rect(row.x + 10, row.y, 150, row.height), entry.Label, slotNameStyle, color);
            string summary = progress.Tier == 0 ? "Locked" : $"Attunement {AttunementNumber(progress.Tier)} · Lv {progress.Level}";
            Text(new Rect(row.x + 166, row.y, 176, row.height), summary, slotProgressStyle, color);
        }

        var selected = slots[selectedHeroicSlot];
        var key = (selected.Type, selected.Secondary);
        var data = HeroicSlots.Progress(key.Type, key.Secondary);
        var item = HeroicSlots.ItemIn(key)?.MyItem;
        Text(new Rect(398, 224, 730, 35), selected.Label, heading, AtlasBoardSkin.Gold);
        Text(new Rect(398, 260, 730, 40), item != null && item != player.MyInv.Empty ? item.ItemName : "Empty equipment slot",
            detail, AtlasBoardSkin.Light);
        string current = data.Tier == 0 ? "Slot Attunement locked"
            : $"Attunement {AttunementNumber(data.Tier)} · Level {data.Level}/{HeroicSlots.LevelsPerTier} · +{data.Percent:0.#}% to base item stats";
        Text(new Rect(398, 302, 730, 24), current, detail, AtlasBoardSkin.Gold);
        Text(new Rect(398, 329, 730, 25), "The bonus stays with this slot when you swap gear. Item enchantments are added separately.",
            detail, AtlasBoardSkin.Muted);

        bool canLevel = data.Tier > 0 && data.Level < HeroicSlots.LevelsPerTier;
        bool canSpend = player.Myself.Alive && !GameData.InCombat && !GameData.Zoning;
        string instruction = data.Tier == 0 ? "Spend a shard below to unlock Attunement I, then use crystals to gain slot XP."
            : canLevel ? $"{data.XP:N0}/{data.Needed:N0} slot XP"
            : data.Tier == HeroicSlots.MaxTier ? "This slot is fully attuned." : "This stage is complete. Spend a shard to advance.";
        Text(new Rect(398, 353, 730, 22), instruction, detail, AtlasBoardSkin.Light);

        const float buttonX = 921, buttonWidth = 210;
        for (int i = 0; i < HeroicSlots.Crystals.Length; i++)
        {
            string id = HeroicSlots.Crystals[i];
            int amount = HeroicSlots.Quantity(id);
            var row = new Rect(398, 379 + i * 28, 730, 26);
            Text(new Rect(row.x, row.y, 515, row.height),
                $"{HeroicSlots.CurrencyName(id, "Crystal of Empowerment")} · +{HeroicSlots.CrystalXP(id):N0} XP · {amount:N0} owned", slotNameStyle, AtlasBoardSkin.Light);
            if (HeroicButton(new Rect(buttonX, row.y, buttonWidth, row.height), "Use crystal", canLevel && canSpend && amount > 0))
                slotFeedback = HeroicSlots.Spend(key, id) ? "Crystal applied." : "Crystal could not be applied.";
        }

        var shard = HeroicSlots.Shard(data.Tier);
        if (shard != null)
        {
            int amount = HeroicSlots.Quantity(shard);
            bool unlocked = heroic.UnlockedTier > data.Tier;
            string next = $"Attunement {AttunementNumber(data.Tier + 1)}";
            string requirement = !unlocked ? $"Requires Heroic progression Tier {data.Tier + 1}."
                : canLevel ? $"Reach slot level {HeroicSlots.LevelsPerTier} to advance." : "Costs 1 shard.";
            Text(new Rect(398, 550, 515, 22), $"{HeroicSlots.CurrencyName(shard, "Shard of Awakening")} · {amount:N0} owned",
                slotNameStyle, AtlasBoardSkin.Light);
            Text(new Rect(398, 572, 515, 20), requirement, slotNameStyle, AtlasBoardSkin.Muted);
            if (HeroicButton(new Rect(buttonX, 551, buttonWidth, 32), data.Tier == 0 ? $"Unlock {next}" : $"Advance to {next}",
                    canSpend && unlocked && amount > 0 && !canLevel))
                slotFeedback = HeroicSlots.Spend(key) ? $"{next} unlocked for {selected.Label}." : $"Could not unlock {next}.";
        }
        Text(new Rect(398, 600, 733, 22), "Earn crystals and shards in Heroic Trials or from eligible enemies after a trial clear.",
            detail, AtlasBoardSkin.Muted);
        Text(new Rect(398, 625, 733, 21), slotFeedback, detail, AtlasBoardSkin.Gold);
    }
}
