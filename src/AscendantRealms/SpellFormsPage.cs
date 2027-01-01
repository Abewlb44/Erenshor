using System;
using System.Linq;
using AscendantRealms;
using UnityEngine;

// The second page of Skill Rebirth: what each ability has been made into.
public partial class AscendantRealmsPlugin
{
    private static readonly string[] RebirthPages = { "Rebirth", "Spell choices" };
    private bool showSpellForms;
    private string selectedForm, formSearch = "", formNote = "";
    private Vector2 formRows;
    private GUIStyle formText;

    private void DrawSpellForms(Stats player)
    {
        formText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        Text(new Rect(22, 52, 1110, 27), "At level 10 and at level 30 an ability offers two versions of itself. Each gives something and costs something, so neither is simply stronger.", detail, AtlasBoardSkin.Light);
        Text(new Rect(22, 79, 1110, 27), "Change your mind for free whenever you are not fighting. Choices stay open after you rebirth the ability.", detail, AtlasBoardSkin.Muted);
        AtlasBoardSkin.Rule(22, 110, 1120);
        Text(new Rect(24, 120, 115, 26), "Find a skill", theme.Column, AtlasBoardSkin.Light);
        string query = GUI.TextField(new Rect(142, 120, 406, 26), formSearch ?? "", 72);
        if (query != formSearch) { formSearch = query; formRows = Vector2.zero; }
        var skills = FusionGameplay.RebirthSkills(player).Where(one => FusionGameplay.FormKind(one.Key) != SpellForms.Kind.None
            && one.Spell.SpellName.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        if (skills.Length == 0) { Text(new Rect(24, 169, 525, 26), "No learned attack or heal matches.", detail, AtlasBoardSkin.Muted); return; }
        if (!skills.Any(one => one.Key == selectedForm)) { selectedForm = skills[0].Key; formNote = ""; }
        formRows = GUI.BeginScrollView(new Rect(22, 159, 535, 466), formRows, new Rect(0, 0, 512, Math.Max(465, skills.Length * 39)));
        try
        {
            for (int i = 0; i < skills.Length; i++)
            {
                var skill = skills[i];
                float y = i * 39;
                FusionPanel.DrawIcon(skill.Spell.SpellIcon, new Rect(2, y + 3, 29, 29));
                if (GUI.Button(new Rect(38, y + 3, 301, 30), skill.Spell.SpellName, skill.Key == selectedForm ? theme.SelectedGearRow : theme.GearRow)) { selectedForm = skill.Key; formNote = ""; }
                bool waits = SpellForms.Waiting(skill.Key, skill.Level);
                Text(new Rect(350, y + 9, 88, 24), waits ? "Choose" : "", detail, AtlasBoardSkin.Gold);
                Text(new Rect(441, y + 3, 64, 30), $"{skill.Level}/50", theme.Column, AtlasBoardSkin.Light);
            }
        }
        finally { GUI.EndScrollView(); }

        var selected = skills.First(one => one.Key == selectedForm);
        var kind = FusionGameplay.FormKind(selected.Key);
        Text(new Rect(578, 120, 557, 34), selected.Spell.SpellName, heading, AtlasBoardSkin.Gold);
        for (int step = 0; step < 2; step++)
        {
            float top = 160 + step * 226;
            bool unlocked = SpellForms.Open(selected.Key, step, selected.Level);
            int chosen = SpellForms.Chosen(selected.Key, step);
            Text(new Rect(578, top, 557, 26), unlocked ? $"Level {SpellForms.Levels[step]} choice" : $"Level {SpellForms.Levels[step]} choice · opens at level {SpellForms.Levels[step]}",
                theme.DescriptionHeading, unlocked ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted);
            for (int which = 1; which <= 2; which++)
            {
                var (name, does) = SpellForms.Of(kind, step, which);
                var card = new Rect(578 + (which - 1) * 281, top + 30, 270, 150);
                skin.Panel(card);
                Text(new Rect(card.x + 12, card.y + 8, 246, 26), name, theme.DescriptionHeading, chosen == which ? AtlasBoardSkin.Gold : AtlasBoardSkin.Light);
                Text(new Rect(card.x + 12, card.y + 34, 246, 84), does, formText, unlocked ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
                if (chosen == which) Text(new Rect(card.x + 12, card.y + 119, 246, 24), "Chosen", detail, AtlasBoardSkin.Gold);
                else if (HeroicButton(new Rect(card.x + 12, card.y + 117, 110, 26), "Choose", unlocked && !GameData.InCombat)) SetForm(selected.Key, step, which, selected.Level, name);
            }
            if (chosen > 0 && HeroicButton(new Rect(578, top + 186, 170, 26), "Leave it as it was", !GameData.InCombat)) SetForm(selected.Key, step, 0, selected.Level, null);
        }
        Text(new Rect(578, 612, 553, 30), GameData.InCombat ? "Not while you are fighting." : formNote, detail, AtlasBoardSkin.Muted);
    }

    private void SetForm(string key, int step, int which, int level, string name) =>
        formNote = SpellForms.Choose(key, step, which, level) ?? (name == null ? "It works as it always did." : $"Chosen: {name}.");

    internal void ShowSpellFormsForTest(bool show, string key = null)
    {
        open = showSkillRebirth = showSpellForms = show;
        if (show) { showFusion = showHeroic = showDungeonFinder = showStatSheet = false; selectedForm = key; formSearch = ""; }
    }
}
