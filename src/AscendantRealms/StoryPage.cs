using System.Collections.Generic;
using AscendantRealms;
using UnityEngine;

// The story page of the Atlas, under Heroic: the chapters on the left, what has been found in the chosen one on the right.
public partial class AscendantRealmsPlugin
{
    private static readonly Color StoryInk = new Color(.13f, .08f, .02f);
    private int storyChapter;
    private Vector2 storyScroll;
    private string storyNote = "";
    private GUIStyle storyText;

    private void DrawStory(Stats player)
    {
        storyText ??= new GUIStyle(detail) { wordWrap = true, alignment = TextAnchor.UpperLeft };
        if (!VillainStory.Ready) { Text(new Rect(22, 238, 700, 30), "Your character is still loading.", detail, AtlasBoardSkin.Muted); return; }
        int current = VillainStory.Current, reached = current == 0 ? VillainStory.Last : current;
        if (storyChapter < 1 || storyChapter > reached) storyChapter = reached;
        Text(new Rect(22, 224, 320, 30), StoryText.King, heading, AtlasBoardSkin.Gold);
        for (int i = 1; i <= VillainStory.Last; i++)
        {
            var row = new Rect(22, 260 + (i - 1) * 34, 320, 30);
            bool known = i <= reached;
            var old = GUI.enabled;
            GUI.enabled = old && known;
            if (GUI.Button(row, "", i == storyChapter ? theme.ActiveTab : theme.Tab)) { storyChapter = i; storyScroll = Vector2.zero; storyNote = ""; }
            GUI.enabled = old;
            Text(new Rect(32, row.y + 6, 225, 24), known ? $"{i}. {VillainStory.Of(i).Title}" : $"{i}. Not yet told", detail, i == storyChapter ? StoryInk : known ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
            Text(new Rect(272, row.y + 6, 66, 24), !known ? $"Tier {i}" : i == current ? "Now" : "Told", detail, i == storyChapter ? StoryInk : i == current ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted);
        }

        var told = VillainStory.Of(storyChapter);
        Text(new Rect(372, 224, 760, 30), $"Chapter {storyChapter} · {told.Title}", heading, AtlasBoardSkin.Gold);
        Text(new Rect(372, 254, 760, 44), VillainStory.Next(), storyText, AtlasBoardSkin.Light);
        bool end = storyChapter == VillainStory.Last;
        float height = end ? 276f : 328f, width = 738f;
        var parts = StoryParts(storyChapter);
        float total = 0f;
        foreach (var (head, text, _) in parts) total += (head == null ? 0f : 24f) + storyText.CalcHeight(new GUIContent(text), width) + 10f;
        storyScroll = GUI.BeginScrollView(new Rect(372, 302, 760, height), storyScroll, new Rect(0, 0, width, total));
        try
        {
            float y = 0f;
            foreach (var (head, text, done) in parts)
            {
                if (head != null) { Text(new Rect(0, y, width, 24), head, detail, done ? AtlasBoardSkin.Gold : AtlasBoardSkin.Muted); y += 24f; }
                float tall = storyText.CalcHeight(new GUIContent(text), width);
                Text(new Rect(0, y, width, tall + 2f), text, storyText, done ? AtlasBoardSkin.Light : AtlasBoardSkin.Muted);
                y += tall + 10f;
            }
        }
        finally { GUI.EndScrollView(); }
        if (!end) return;
        if (VillainStory.Owed)
        {
            if (HeroicButton(new Rect(372, 590, 185, 32), "Take the lamp", true)) { VillainStory.Take(out string message); storyNote = message ?? ""; }
            Text(new Rect(572, 586, 560, 42), storyNote.Length > 0 ? storyNote : "The Lamplighter's Last Lamp waits for you.", storyText, AtlasBoardSkin.Gold);
            return;
        }
        string blocked = TierTrial.Blocked(player, true);
        if (HeroicButton(new Rect(372, 590, 185, 32), "Enter the Night", blocked == null) && TierTrial.Begin(true) == null) this.open = false;
        string pays = VillainStory.PaysAgain ? $"{TierTrial.FinalSquads} squads, {TierTrial.LordOf(VillainStory.Last)}, then {StoryText.King}. Win for {DungeonContracts.SealName(VillainStory.Wins == 0 ? VillainStory.FinalSeals : VillainStory.AgainSeals, VillainStory.Last)} and {VillainStory.FinalGold(player.Level):N0} gold{(VillainStory.Wins == 0 ? ", and his lamp" : "")}."
            : "You have been paid today. You can still fight for the joy of it.";
        Text(new Rect(572, 586, 560, 42), blocked ?? pays, storyText, AtlasBoardSkin.Muted);
    }

    private static List<(string Head, string Text, bool Done)> StoryParts(int chapter)
    {
        var told = VillainStory.Of(chapter);
        var parts = new List<(string, string, bool)> { (null, told.Opening, true) };
        for (int page = 0; page < 3; page++)
        {
            bool found = VillainStory.HasPage(chapter, page);
            parts.Add(($"{(found ? "Found" : "Missing")} page · {VillainStory.ZoneName(told.Pages[page].Scene)}", found ? told.Pages[page].Text : "Carried by any boss there.", found));
        }
        bool envoy = VillainStory.EnvoyDone(chapter), trail = VillainStory.Pages(chapter) == 3;
        parts.Add((trail ? $"{told.Envoy} · {VillainStory.ZoneName(told.EnvoyScene)}" : "An envoy", envoy ? told.EnvoyFalls : trail ? "Comes for you once a boss of that place has fallen." : "The three pages lead to them.", envoy));
        if (VillainStory.Meets(chapter))
        {
            bool met = VillainStory.Met(chapter);
            parts.Add((met ? "You met the King" : "A meeting", met ? "\"" + told.KingLeaves + "\"" : "Somebody will look for you outdoors after this.", met));
        }
        bool host = VillainStory.HostDone(chapter);
        string lord = TierTrial.LordOf(chapter);
        if (chapter < VillainStory.Last) parts.Add((lord, host ? "\"" + told.LordFalls + "\"" : $"Keeps this world for the King. Face them in the trial of Tier {chapter}.", host));
        else parts.Add(("The last fight", host ? told.LordFalls : "Both of them are waiting in there: the Night, and the King.", host));
        if (VillainStory.Done(chapter)) parts.Add(("How it ended", told.Closing, true));
        return parts;
    }

    internal static void ShowStoryForTest(int chapter) { if (activeAtlas != null) { activeAtlas.storyChapter = chapter; activeAtlas.storyScroll = Vector2.zero; } }
}
