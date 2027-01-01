using System;
using System.Linq;
using System.Reflection;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private HeroicProgression heroic;
    private static readonly string[] HeroicSections = { "Your AAs", "Companion AAs", "Trials", "Slot Attunement", "Rebirth", "Story" };
    private static readonly string[] HeroicCategories = { "General", "Support", "Class", "Activated" };
    private string heroicConnection = "", heroicSearch = "", heroicFeedback = "", heroicDifficultyFeedback = "";
    private string heroicCompanion;
    private HeroicProgression.Ability selectedHeroicAbility;
    private int heroicAbilityTab, heroicSection;
    private float nextHeroicDiscovery;
    private Vector2 heroicRowsScroll, heroicDetailsScroll;

    private void DrawHeroicProgression()
    {
        var area = new Rect(18, 68, 1164, 653);
        skin.Panel(area);
        GUI.BeginGroup(area);
        try
        {
            PanelHeading("Heroic progression", area.width);
            if (Time.unscaledTime >= nextHeroicDiscovery)
            {
                nextHeroicDiscovery = Time.unscaledTime + 1f;
                heroic = HeroicProgression.Connect(out heroicConnection);
                heroic?.EnsureProfile(GameData.PlayerStats);
            }
            if (heroic?.Active != true)
            {
                Text(new Rect(22, 56, area.width - 44, 44), heroicConnection, detail, AtlasBoardSkin.Light);
                return;
            }
            DrawHeroicDifficulty(GameData.PlayerStats);
            if (heroic.ProfileReady(GameData.PlayerStats)) DrawHeroicWorkspace(GameData.PlayerStats);
            else Text(new Rect(22, 202, 700, 30), "Loading this character's Heroic profile.",
                detail, AtlasBoardSkin.Muted);
        }
        catch (Exception exception) when (exception is TargetInvocationException || exception is ArgumentException
            || exception is InvalidCastException || exception is InvalidOperationException)
        {
            Text(new Rect(22, 151, area.width - 44, 36), "Heroic controls are unavailable. See the game log for details.",
                detail, AtlasBoardSkin.Muted);
            if (heroicFeedback != exception.Message)
            {
                heroicFeedback = exception.Message;
                Debug.LogWarning("[AscendantRealms] Heroic panel: " + exception);
            }
        }
        finally { GUI.EndGroup(); }
    }

    private void DrawHeroicDifficulty(Stats player)
    {
        int tier = heroic.Difficulty;
        int max = heroic.UnlockedTier;
        string difficulty = tier == 0 ? "Normal" : $"Tier {tier} · {TierWorlds.NameOf(tier)}";
        Text(new Rect(22, 47, 675, 31), $"{difficulty} active · AA progression Tier {max}",
            heading, AtlasBoardSkin.Gold);
        bool ready = heroic.ProfileReady(player);
        string xp = ready ? $"{heroic.Points:N0} AA points · {heroic.Experience:N0}/{HeroicProgression.ExperiencePerPoint:N0} Heroic XP" : "";
        Text(new Rect(22, 80, 650, 28), xp, detail, AtlasBoardSkin.Light);
        Text(new Rect(22, 112, 725, 27), TierLadder.Summary(), detail, AtlasBoardSkin.Gold);
        if (ready && !FusionGameplay.HasReachedSpellResetLevel(player))
            Text(new Rect(22, 137, 730, 25), "Reach character level 35 once to unlock Heroic XP.", detail, AtlasBoardSkin.Muted);
        else if (ready)
            Text(new Rect(22, 137, 730, 25), "Heroic XP stays unlocked after character resets.", detail, AtlasBoardSkin.Muted);

        int requested = tier;
        if (HeroicButton(new Rect(753, 52, 175, 29), "Lower difficulty", heroic.CanChangeTier(player, tier - 1) && TierLadder.Allowed(tier - 1) && !TierTrial.Going))
            requested--;
        if (HeroicButton(new Rect(943, 52, 190, 29), "Raise difficulty", heroic.CanChangeTier(player, tier + 1) && TierLadder.Allowed(tier + 1) && !TierTrial.Going))
            requested++;
        if (requested != tier) heroicDifficultyFeedback = heroic.ChangeTier(player, requested)
            ? $"Difficulty set to {(requested == 0 ? "Normal" : $"Tier {requested}")}." : "Difficulty could not be changed.";
        string feedback = heroic.InTrial ? "This trial uses its own difficulty."
            : heroicDifficultyFeedback.Length == 0 && tier < heroic.MaximumDifficulty && !TierLadder.Allowed(tier + 1)
                ? $"Tier {tier + 1} is locked. Clear Tier {TierLadder.Unlocked} and win its trial to open it." : heroicDifficultyFeedback;
        Text(new Rect(753, 88, 380, 46), feedback, detail, AtlasBoardSkin.Muted);
        bool synced = LevelSync.On;
        if (HeroicButton(new Rect(943, 137, 190, 28), synced ? "Level sync: on" : "Level sync: off", ready))
            heroicDifficultyFeedback = LevelSync.Set(!synced) ?? (synced ? "Level sync is off." : "Level sync is on: enemies below your level fight and reward you as enemies of your level.");
        AtlasBoardSkin.Rule(22, 171, 1111);
    }

    private void DrawHeroicWorkspace(Stats player)
    {
        int section = heroic.Slots ? theme.Tabs(new Rect(22, 184, 740, 29), heroicSection, HeroicSections) : 0;
        if (section != heroicSection)
        {
            heroicSection = section;
            heroicRowsScroll = Vector2.zero;
            SelectHeroicAbility(null);
        }
        if (section == 2)
        {
            DrawTierTrial(player);
            DrawAtlasTrial(player);
            return;
        }
        if (section == 5)
        {
            DrawStory(player);
            return;
        }
        if (section == 4)
        {
            DrawRebirth(player);
            return;
        }
        if (section == 3)
        {
            DrawHeroicSlots(player);
            return;
        }
        string companion = null;
        if (section == 1)
        {
            var companions = heroic.Companions().OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (companions.Length == 0)
            {
                Text(new Rect(22, 238, 680, 54), "Group with a SimPlayer to see their Heroic AAs.", detail, AtlasBoardSkin.Muted);
                return;
            }
            int current = Math.Max(0, Array.IndexOf(companions, heroicCompanion));
            int next = current;
            if (HeroicButton(new Rect(680, 185, 35, 29), "‹", companions.Length > 1)) next = (current + companions.Length - 1) % companions.Length;
            if (HeroicButton(new Rect(1099, 185, 34, 29), "›", companions.Length > 1)) next = (current + 1) % companions.Length;
            companion = companions[next];
            if (companion != heroicCompanion)
            {
                heroicCompanion = companion;
                heroicRowsScroll = Vector2.zero;
                SelectHeroicAbility(null);
            }
            Text(new Rect(721, 185, 372, 29), companion, centered, AtlasBoardSkin.Light);
        }
        DrawHeroicAbilities(player, companion);
    }

    private void DrawAtlasTrial(Stats player)
    {
        Text(new Rect(760, 226, 370, 32), "AA trial", heading, AtlasBoardSkin.Gold);
        Text(new Rect(760, 262, 370, 48), "A separate trial that only raises the tier your Heroic AAs may ask for.",
            rebirthText ?? detail, AtlasBoardSkin.Light);
        bool ready = heroic.CanPrepareTrial(player, out string message);
        if (HeroicButton(new Rect(760, 320, 185, 32), "Prepare next trial", ready))
        {
            bool prepared = heroic.PrepareTrial(player, out heroicFeedback);
            if (string.IsNullOrEmpty(heroicFeedback)) heroicFeedback = prepared ? "Enter the trial portal to begin." : "The trial is unavailable.";
        }
        Text(new Rect(760, 360, 370, 80), string.IsNullOrEmpty(heroicFeedback) ? message : heroicFeedback, rebirthText ?? detail, AtlasBoardSkin.Muted);
    }

    private void DrawHeroicAbilities(Stats player, string companion)
    {
        var categories = heroic.Slots ? HeroicCategories : HeroicCategories.Take(3).ToArray();
        int tab = theme.Tabs(new Rect(22, 225, 390, 28), Mathf.Clamp(heroicAbilityTab, 0, categories.Length - 1), categories);
        if (tab != heroicAbilityTab)
        {
            heroicRowsScroll = Vector2.zero;
            SelectHeroicAbility(null);
        }
        heroicAbilityTab = tab;
        Text(new Rect(429, 226, 68, 27), "Find an AA", theme.Column, AtlasBoardSkin.Muted);
        string query = GUI.TextField(new Rect(505, 226, 150, 27), heroicSearch, 64);
        if (query != heroicSearch)
        {
            heroicSearch = query;
            heroicRowsScroll = Vector2.zero;
            SelectHeroicAbility(null);
        }
        var entries = heroic.Abilities(player, tab == 3, companion)
            .Where(item => item.Category == categories[tab] && !string.IsNullOrEmpty(item.Name)
                && item.Name.IndexOf(query.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        var selected = entries.FirstOrDefault(entry => ReferenceEquals(entry.Definition, selectedHeroicAbility?.Definition));
        if (selected == null && entries.Length > 0) SelectHeroicAbility(selected = entries[0]);
        const int rowHeight = 40;
        Text(new Rect(34, 253, 450, 15), "Ability", theme.Column, AtlasBoardSkin.Muted);
        Text(new Rect(570, 253, 52, 15), "Rank", theme.Column, AtlasBoardSkin.Muted);
        var rowName = theme.Label(14, AtlasBoardSkin.Light, TextAnchor.MiddleLeft, wrap: true);
        var rowRank = theme.Label(13, AtlasBoardSkin.Gold, TextAnchor.MiddleRight, FontStyle.Bold);
        heroicRowsScroll = GUI.BeginScrollView(new Rect(22, 270, 635, 356), heroicRowsScroll,
            new Rect(0, 0, 612, Mathf.Max(355, rowHeight * entries.Length)));
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var row = new Rect(0, i * rowHeight, 610, rowHeight - 3);
            if (GUI.Button(row, new GUIContent("", entry.Name), entry == selected ? theme.ActiveTab : theme.Tab))
                SelectHeroicAbility(selected = entry);
            bool active = entry == selected;
            Color ink = active ? new Color32(45, 28, 12, 255) : AtlasBoardSkin.Light;
            Text(new Rect(12, row.y + 2, 478, row.height - 4), entry.Name, rowName, ink);
            Text(new Rect(497, row.y, 99, row.height), entry.Uncapped ? $"{entry.Rank} / ∞" : $"{entry.Rank} / {entry.MaxRank}",
                rowRank, active ? ink : AtlasBoardSkin.Gold);
        }
        GUI.EndScrollView();
        if (selected == null)
        {
            Text(new Rect(22, 272, 625, 30), "No matching abilities.", detail, AtlasBoardSkin.Muted);
            return;
        }

        float headingHeight = Mathf.Max(30, heading.CalcHeight(new GUIContent(selected.Name), 449));
        Text(new Rect(682, 261, 449, headingHeight), selected.Name, heading, AtlasBoardSkin.Gold);
        var description = AtlasTextSection.LinesOf(selected.Description ?? "");
        var requirements = new System.Collections.Generic.List<string>();
        if (selected.Rank == selected.MaxRank) requirements.Add("Fully trained.");
        else
        {
            if (selected.Uncapped) requirements.Add("No rank limit.");
            requirements.Add($"Cost: {selected.Cost:N0} AA");
            requirements.Add($"AA progression: Tier {selected.Tier}");
            if (!string.IsNullOrEmpty(selected.Prerequisite))
                requirements.Add(selected.PrerequisiteRank > 0
                    ? $"Requires {selected.Prerequisite} rank {selected.PrerequisiteRank}" : $"Requires {selected.Prerequisite}");
        }
        if (companion != null) requirements.Add($"Banked by {companion}: {selected.CompanionPoints:N0} AA");
        if (companion != null && selected.Activated) requirements.Add("Companions manage their own activated AAs.");
        float detailsY = 269 + headingHeight;
        DrawTextSections(new Rect(682, detailsY, 451, 552 - detailsY), ref heroicDetailsScroll,
            new[] { new AtlasTextSection("Effects", description), new AtlasTextSection("Next rank", requirements.ToArray()) });
        if ((companion == null || !selected.Activated) && HeroicButton(new Rect(682, 561, 178, 33), "Buy next rank", heroic.CanBuy(player, selected)))
            heroicFeedback = heroic.Buy(player, selected) ? $"{selected.Name} advanced to rank {selected.Rank + 1}."
                : "The purchase could not be completed.";
        if (companion == null && selected.Activated)
        {
            if (HeroicButton(new Rect(870, 561, 108, 33), "Activate", selected.Rank > 0))
                heroicFeedback = heroic.Activate(player, selected) ? $"{selected.Name} activated." : "The ability is unavailable right now.";
            if (HeroicButton(new Rect(988, 561, 145, 33), "Make hotkey", selected.Rank > 0) && heroic.TakeHotkey(player, selected))
                open = false;
        }
        Text(new Rect(682, 604, 451, 39), heroicFeedback, detail, AtlasBoardSkin.Gold);
    }

    private void SelectHeroicAbility(HeroicProgression.Ability ability)
    {
        selectedHeroicAbility = ability;
        heroicDetailsScroll = Vector2.zero;
        heroicFeedback = "";
    }

    private bool HeroicButton(Rect rect, string label, bool enabled)
    {
        bool previous = GUI.enabled;
        GUI.enabled = enabled && previous;
        bool clicked = GUI.Button(rect, label, theme.Action);
        GUI.enabled = previous;
        return clicked;
    }
}
