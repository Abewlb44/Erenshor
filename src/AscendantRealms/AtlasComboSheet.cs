using System.Collections.Generic;
using System.Linq;
using AscendantRealms;
using UnityEngine;

// The "Combos" sheet of the class guide: the order of each combo, what it does, and which abilities count for each step.
// For the character's own class, those it already has stand first.
public partial class AscendantRealmsPlugin
{
    private List<(string Name, ClassCombos.Kind Kind, bool Mine)> comboAbilities;
    private ClassCombos.Folk comboFolk;
    private float comboReadAt;

    internal static Color ComboTint(ClassCombos.Kind kind) => kind switch
    {
        ClassCombos.Kind.Open => new Color(.95f, .70f, .36f), ClassCombos.Kind.Build => new Color(.52f, .74f, .98f),
        ClassCombos.Kind.Finish => new Color(.96f, .50f, .48f), _ => new Color(.55f, .87f, .60f)
    };

    private void DrawComboSheet(Rect panel, ClassCombos.Folk folk)
    {
        if (comboAbilities == null || comboFolk != folk || Time.unscaledTime > comboReadAt + 2f || Time.unscaledTime < comboReadAt)
        {
            comboFolk = folk;
            comboReadAt = Time.unscaledTime;
            comboAbilities = FusionGameplay.ComboAbilities(folk);
        }
        bool mine = folk == ClassCombos.Mine;
        float width = panel.width - 40;
        Text(new Rect(20, 50, width, 22), $"Use one ability of each kind in this order, each within {ClassCombos.Between:0} seconds of the last, with no other kind in between.", detail, AtlasBoardSkin.Muted);

        var combos = ClassCombos.Of(folk);
        float card = (width - 12 * (combos.Length - 1)) / combos.Length;
        for (int i = 0; i < combos.Length; i++)
        {
            var combo = combos[i];
            var area = new Rect(20 + i * (card + 12), 78, card, 130);
            AtlasBoardSkin.Fill(area, new Color(.13f, .145f, .215f));
            AtlasBoardSkin.Fill(new Rect(area.x, area.y, area.width, 2), AtlasBoardSkin.Bronze);
            Text(new Rect(area.x + 12, area.y + 7, area.width - 120, 24), combo.Name, theme.RowName, AtlasBoardSkin.Gold);
            Text(new Rect(area.xMax - 122, area.y + 7, 110, 24), $"every {(combo.Free ? ClassCombos.FreeRest : ClassCombos.Rest):0} s", theme.ResourceAmount, AtlasBoardSkin.Muted);
            float chip = (area.width - 24 - 2 * 20) / 3f;
            for (int step = 0; step < combo.Steps.Length; step++)
            {
                var spot = new Rect(area.x + 12 + step * (chip + 20), area.y + 37, chip, 26);
                var tint = ComboTint(combo.Steps[step]);
                AtlasBoardSkin.Fill(spot, new Color(tint.r * .3f, tint.g * .3f, tint.b * .3f));
                Text(spot, $"{step + 1}. {ClassCombos.Word(folk, combo.Steps[step])}", centered, tint);
                if (step > 0) Text(new Rect(spot.x - 20, spot.y, 20, 26), ">", centered, AtlasBoardSkin.Muted);
            }
            GUI.Label(new Rect(area.x + 12, area.y + 70, area.width - 24, 58), ClassCombos.Effect(combo), theme.DescriptionBody);
        }

        var kinds = ClassCombos.Kinds(folk);
        float column = (width - 18 - 12 * (kinds.Length - 1)) / kinds.Length;
        for (int i = 0; i < kinds.Length; i++)
        {
            float x = 20 + i * (column + 12);
            Text(new Rect(x, 216, column, 22), ClassCombos.Word(folk, kinds[i]), theme.RowName, ComboTint(kinds[i]));
            Text(new Rect(x, 236, column, 20), ClassCombos.Which(folk, kinds[i]), theme.Column, AtlasBoardSkin.Muted);
        }
        AtlasBoardSkin.Rule(20, 259, width);

        const float Row = 21f;
        var lists = kinds.Select(kind => (Own: comboAbilities.Where(one => one.Kind == kind && one.Mine).ToArray(), Others: comboAbilities.Where(one => one.Kind == kind && !one.Mine).ToArray())).ToArray();
        float Height(int own, int rest) => (mine ? 22f + Mathf.Max(1, own) * Row + 8f : 0f) + (rest > 0 ? 22f + rest * Row : 0f);
        var view = new Rect(20, 265, width, panel.height - 277);
        float tall = lists.Max(list => Height(list.Own.Length, list.Others.Length));
        classGuideScroll = GUI.BeginScrollView(view, classGuideScroll, new Rect(0, 0, width - 18, Mathf.Max(view.height - 1, tall)));
        for (int i = 0; i < kinds.Length; i++)
        {
            float x = i * (column + 12), y = 0f;
            if (mine)
            {
                Text(new Rect(x, y, column, 20), "You have", theme.DescriptionHeading, AtlasBoardSkin.Gold);
                y += 22f;
                if (lists[i].Own.Length == 0) { Text(new Rect(x, y, column, Row), "none yet", detail, AtlasBoardSkin.Muted); y += Row; }
                foreach (var one in lists[i].Own) { Text(new Rect(x, y, column, Row), one.Name, theme.RowName, AtlasBoardSkin.Light); y += Row; }
                y += 8f;
            }
            if (lists[i].Others.Length == 0) continue;
            Text(new Rect(x, y, column, 20), mine ? "Other keystones" : "Keystones", theme.DescriptionHeading, AtlasBoardSkin.Gold);
            y += 22f;
            foreach (var one in lists[i].Others) { Text(new Rect(x, y, column, Row), one.Name, detail, AtlasBoardSkin.Muted); y += Row; }
        }
        GUI.EndScrollView();
    }
}
