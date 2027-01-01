using System;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private string rebirthSearch = "", selectedRebirthSkill, rebirthFeedback;
    private Vector2 rebirthRows, rebirthDetails;
    private (string Key, long Count, int Level) rebirthConfirmation;

    private void DrawSkillRebirth()
    {
        var area = new Rect(18, 68, 1164, 653);
        skin.Panel(area);
        GUI.BeginGroup(area);
        try
        {
            PanelHeading(showSpellForms ? "Spell choices" : "Skill Rebirth", area.width);
            var player = GameData.PlayerStats;
            showSpellForms = theme.Tabs(new Rect(884, 10, 260, 28), showSpellForms ? 1 : 0, RebirthPages) == 1;
            if (showSpellForms) { DrawSpellForms(player); return; }
            int scrolls = FusionGameplay.RebirthScrollCount(GameData.PlayerInv);
            Text(new Rect(22, 46, 850, 27), $"Reset mastery to level 0. Bank {SpellMasteryBook.RebirthRetention}% of this run’s gains. Summons bank flat damage and {SpellMasteryBook.CompanionStatRetention}% of original stats.",
                detail, AtlasBoardSkin.Light);
            Text(new Rect(894, 46, 245, 27), $"Rebirth Scrolls · {scrolls:N0}", theme.ResourceAmount, AtlasBoardSkin.Gold);
            Text(new Rect(22, 75, 1100, 27), "Level 50 skills rebirth for free. Earlier rebirths use one scroll.",
                detail, AtlasBoardSkin.Muted);
            AtlasBoardSkin.Rule(22, 110, 1120);
            Text(new Rect(24, 120, 115, 26), "Find a skill", theme.Column, AtlasBoardSkin.Light);
            string query = GUI.TextField(new Rect(142, 120, 406, 26), rebirthSearch ?? "", 72);
            if (query != rebirthSearch) { rebirthSearch = query; rebirthRows = Vector2.zero; }
            var skills = FusionGameplay.RebirthSkills(player)
                .Where(entry => entry.Spell.SpellName.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            if (skills.Length == 0)
            {
                Text(new Rect(24, 169, 525, 26), "No learned skills match.", detail, AtlasBoardSkin.Muted);
                return;
            }
            if (!skills.Any(entry => entry.Key == selectedRebirthSkill)) SelectSkillForRebirth(skills[0].Key);
            rebirthRows = GUI.BeginScrollView(new Rect(22, 159, 535, 466), rebirthRows,
                new Rect(0, 0, 512, Math.Max(465, skills.Length * 39)));
            try
            {
                for (int i = 0; i < skills.Length; i++)
                {
                    var skill = skills[i];
                    float y = i * 39;
                    FusionPanel.DrawIcon(skill.Spell.SpellIcon, new Rect(2, y + 3, 29, 29));
                    if (GUI.Button(new Rect(38, y + 3, 391, 30), skill.Spell.SpellName,
                        skill.Key == selectedRebirthSkill ? theme.SelectedGearRow : theme.GearRow))
                        SelectSkillForRebirth(skill.Key);
                    Text(new Rect(441, y + 3, 64, 30), $"{skill.Level}/50", theme.Column, AtlasBoardSkin.Light);
                }
            }
            finally { GUI.EndScrollView(); }

            var selected = skills.First(entry => entry.Key == selectedRebirthSkill);
            Text(new Rect(578, 84, 551, 24), "Spell XP Scrolls · Choose a spell, then spend a scroll",
                theme.DescriptionHeading, AtlasBoardSkin.Gold);
            bool scrollButtonsEnabled = GUI.enabled;
            bool canSpendScroll = fusion.CanUseSpellExperienceScroll(player, selected.Level);
            for (int i = 0; i < FusionGameplay.SpellExperienceScrollAwards.Length; i++)
            {
                int award = FusionGameplay.SpellExperienceScrollAwards[i];
                int count = FusionGameplay.SpellExperienceScrollCount(i);
                GUI.enabled = scrollButtonsEnabled && canSpendScroll && count > 0;
                var button = new GUIContent($"+{award:N0} · {count}", $"Use one of your {count} scrolls to give {selected.Spell.SpellName} up to {award:N0} mastery XP.");
                if (GUI.Button(new Rect(578 + i * 92, 120, 88, 26), button, theme.Tab))
                {
                    rebirthConfirmation = default;
                    fusion.UseSpellExperienceScroll(player, selected.Key, i, out rebirthFeedback);
                }
            }
            GUI.enabled = scrollButtonsEnabled;
            Text(new Rect(578, 155, 557, 34), selected.Spell.SpellName, heading, AtlasBoardSkin.Gold);
            Text(new Rect(578, 196, 557, 26), $"Mastery level {selected.Level} / 50 · {selected.Rebirths:N0} individual rebirths",
                detail, AtlasBoardSkin.Light);
            AtlasBoardSkin.Rule(578, 231, 551);
            var (current, permanent) = FusionGameplay.MasteryBreakdown(selected.Spell, player);
            var gains = FusionGameplay.SkillRebirthGains(selected.Spell, player).ToArray();
            float previewTop = 34 + Math.Max(1, Math.Max(current.Length, permanent.Length)) * 27 + 14;
            float contentHeight = previewTop + 29 + Math.Max(1, gains.Length) * 29;
            rebirthDetails = GUI.BeginScrollView(new Rect(578, 239, 551, 275), rebirthDetails,
                new Rect(0, 0, 531, Mathf.Max(274, contentHeight)));
            try
            {
                DrawRebirthColumn(0, "Current mastery", current);
                DrawRebirthColumn(265, "Permanent rebirths", permanent);
                Text(new Rect(0, previewTop, 531, 27), "Banks from this run", theme.DescriptionHeading, AtlasBoardSkin.Gold);
                if (gains.Length == 0)
                    Text(new Rect(0, previewTop + 29, 531, 27), "This run has no gains to bank yet.", detail, AtlasBoardSkin.Muted);
                for (int i = 0; i < gains.Length; i++)
                    Text(new Rect(0, previewTop + 29 + i * 29, 531, 27), "• " + gains[i], detail, AtlasBoardSkin.Light);
            }
            finally { GUI.EndScrollView(); }
            bool free = selected.Level == SpellMasteryBook.MaxLevel;
            bool ready = FusionGameplay.ReadyForSkillRebirth(player);
            bool confirming = rebirthConfirmation == (selected.Key, selected.Rebirths, selected.Level);
            string cost = free ? "Free at mastery level 50" : "Costs 1 Rebirth Scroll";
            // A grey button always says what it is waiting for.
            string waiting = !ready ? "Available outside combat with an empty cursor."
                : !free && scrolls == 0 ? $"Needs a Rebirth Scroll now, or mastery level 50 for a free rebirth (it is {selected.Level})."
                : gains.Length == 0 ? "Gain at least one mastery level first." : null;
            Text(new Rect(578, 523, 551, 27), waiting ?? cost, detail, waiting == null ? AtlasBoardSkin.Muted : AtlasBoardSkin.Gold);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && ready && (free || scrolls > 0) && gains.Length > 0;
            if (GUI.Button(new Rect(578, 559, 252, 32), confirming ? "Confirm skill rebirth" : "Rebirth skill", theme.Action))
            {
                if (!confirming) rebirthConfirmation = (selected.Key, selected.Rebirths, selected.Level);
                else
                {
                    fusion.RebirthSkill(player, selected.Key, selected.Rebirths, out rebirthFeedback);
                    rebirthConfirmation = default;
                }
            }
            GUI.enabled = enabled;
            if (confirming && GUI.Button(new Rect(844, 559, 118, 32), "Cancel", theme.Tab))
                rebirthConfirmation = default;
            Text(new Rect(578, 598, 553, 40), rebirthFeedback ?? "", theme.EnchantDetail, AtlasBoardSkin.Light);
        }
        finally { GUI.EndGroup(); }
    }

    private void DrawRebirthColumn(float x, string title, string[] gains)
    {
        Text(new Rect(x, 0, 258, 28), title, theme.DescriptionHeading, AtlasBoardSkin.Gold);
        if (gains.Length == 0) Text(new Rect(x, 32, 258, 27), "—", detail, AtlasBoardSkin.Muted);
        for (int i = 0; i < gains.Length; i++)
            Text(new Rect(x, 32 + i * 27, 258, 27), gains[i], detail, AtlasBoardSkin.Light);
    }

    private void SelectSkillForRebirth(string key)
    {
        selectedRebirthSkill = key;
        rebirthDetails = Vector2.zero;
        rebirthConfirmation = default;
        rebirthFeedback = null;
    }
}
