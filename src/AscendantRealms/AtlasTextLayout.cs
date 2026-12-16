using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

public partial class AscendantRealmsPlugin
{
    private void DrawKeystoneRankTabs()
    {
        int preview = theme.Tabs(new Rect(19, 122, 317, 24), rankPreview, AtlasRankPreview.RankLabels, gap: 1);
        if (preview != rankPreview) nodeScroll = Vector2.zero;
        rankPreview = preview;
    }

    private static IEnumerable<AtlasTextSection> KeystoneDescriptionSections(IEnumerable<AtlasTextSection> effects,
        Spell spell, Stats player)
    {
        var sections = effects.ToArray();
        return sections.Take(1).Concat(FusionGameplay.KeystoneMasteryPanels(spell, player)).Concat(sections.Skip(1));
    }

    private void DrawTextSections(Rect area, ref Vector2 scroll, IEnumerable<AtlasTextSection> sections)
    {
        float width = area.width - 22;
        float contentHeight = LayoutSections(sections, width, draw: false);
        scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, width + 3, Mathf.Max(area.height - 1, contentHeight)));
        LayoutSections(sections, width, draw: true);
        GUI.EndScrollView();
    }

    private float LayoutSections(IEnumerable<AtlasTextSection> sections, float width, bool draw)
    {
        float y = 0;
        var body = theme.DescriptionBody;
        foreach (var section in sections)
        {
            if (section.Lines.Length == 0) continue;
            if (!string.IsNullOrEmpty(section.Title))
            {
                if (draw && y > 0) AtlasBoardSkin.Rule(0, y, width);
                if (draw) GUI.Label(new Rect(0, y + 3, width, 20), section.Title, theme.DescriptionHeading);
                y += 26;
            }
            bool list = section.Lines.Length > 1;
            float indent = list ? 15 : 0;
            foreach (var item in section.Lines)
            {
                var text = new GUIContent(item);
                float height = Mathf.Max(18, body.CalcHeight(text, width - indent));
                if (draw)
                {
                    if (list) Text(new Rect(1, y - 1, 13, height), "•", detail, AtlasBoardSkin.Gold);
                    GUI.Label(new Rect(indent, y, width - indent, height + 1), text, body);
                }
                y += height + 4;
            }
            y += 9;
        }
        return y;
    }
}
