using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The choice of a boon, as cards in the middle of the screen, and the list of those held, under the other panels.
    internal static class BoonPanel
    {
        private const float CardWidth = 226f, CardHeight = 218f, Gap = 10f, ListWidth = 330f;
        private static bool open, listed;
        private static string message;
        private static float messageUntil;
        private static GUIStyle body, kind, name;

        internal static void Open() { open = true; message = null; }

        internal static Color ColorOf(BossBoons.Sort sort) => sort switch
        {
            BossBoons.Sort.Pact => new Color(1f, .42f, .36f),
            BossBoons.Sort.Reaver => new Color(.78f, .56f, 1f),
            BossBoons.Sort.Paladin => new Color(1f, .86f, .5f),
            BossBoons.Sort.Druid => new Color(.6f, .92f, .5f),
            BossBoons.Sort.Keystone => new Color(.5f, .8f, 1f),
            BossBoons.Sort.Duo => new Color(1f, .6f, .85f),
            _ => AtlasBoardSkin.Gold
        };

        private static string KindOf(BossBoons.Held one) => one.Entry.Sort switch
        {
            BossBoons.Sort.Pact => "Pact · it has a price",
            BossBoons.Sort.Keystone => "Keystone boon",
            BossBoons.Sort.Duo => "Duo · joins two of yours",
            BossBoons.Sort.Blessing => "Blessing",
            _ => one.Entry.Sort + " boon"
        };

        private static bool Playing => !GameData.Zoning && !GameData.InCharSelect && GameData.PlayerStats != null;
        // In a fight the cards come up only when asked for.
        internal static bool Choosing => Playing && open && BossBoons.Offer != null && (!GameData.InCombat || asked);
        private static bool asked;
        private static bool Listing => Playing && (BossBoons.Mine.Count > 0 || BossBoons.Waiting > 0);
        private static bool Expanded => listed && !GameData.InCombat && BossBoons.Mine.Count > 0;

        private static Rect Cards
        {
            get
            {
                int count = BossBoons.Offer?.Count ?? 0;
                float width = Mathf.Max(3, count) * (CardWidth + Gap) - Gap + 32f, height = CardHeight + 96f;
                return new Rect((Screen.width - width) / 2f, Mathf.Max(8f, (Screen.height - height) / 2f - 40f), width, height);
            }
        }

        private static float Shrink => Mathf.Min(1f, (Screen.width - 16f) / Cards.width);

        private static Rect List
        {
            get
            {
                float height = 38f;
                if (Expanded && body != null) height += 4f + BossBoons.Mine.Sum(one => 22f + body.CalcHeight(new GUIContent(one.Text), ListWidth - 24f) + 4f);
                float top = Mathf.Max(RaidVows.PanelBottom, DungeonRuns.PanelBottom) + 6f, width = Mathf.Min(ListWidth, Screen.width - 24f);
                return new Rect((Screen.width - width) / 2f, top, width, Mathf.Min(height, Screen.height - top - 60f));
            }
        }

        internal static float Bottom => Listing ? List.yMax : Mathf.Max(RaidVows.PanelBottom, DungeonRuns.PanelBottom);

        internal static bool Covers(Vector2 mouse)
        {
            var at = new Vector2(mouse.x, Screen.height - mouse.y);
            return Choosing && Cards.Contains(at) || Listing && List.Contains(at);
        }

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Playing) return;
            if (!GameData.InCombat && BossBoons.Offer == null) asked = false;
            if (!Listing) { listed = false; return; }
            body ??= new GUIStyle(theme.Status) { wordWrap = true, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip };
            kind ??= new GUIStyle(theme.Status) { alignment = TextAnchor.MiddleCenter };
            name ??= new GUIStyle(theme.RowName) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            var tint = GUI.contentColor;
            var matrix = GUI.matrix;
            try
            {
                if (Choosing) DrawCards(skin, theme); else DrawList(skin, theme);
            }
            finally { GUI.contentColor = tint; GUI.matrix = matrix; }
        }

        private static void DrawCards(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            var panel = Cards;
            if (Shrink < 1f) GUIUtility.ScaleAroundPivot(new Vector2(Shrink, Shrink), panel.center);
            skin.Panel(panel);
            float x = panel.x + 16f, y = panel.y + 10f, width = panel.width - 32f;
            GUI.contentColor = AtlasBoardSkin.Gold;
            GUI.Label(new Rect(x, y, width - 90f, 26f), BossBoons.Picks > 1 ? $"Choose {BossBoons.Picks} boons" : BossBoons.Waiting > 1 ? $"Choose a boon · {BossBoons.Waiting - 1} more after this" : "Choose a boon", theme.RowName);
            GUI.contentColor = Color.white;
            if (GUI.Button(new Rect(panel.xMax - 96f, y, 80f, 24f), "Later", theme.Tab)) { open = asked = false; return; }
            y += 34f;
            var cards = BossBoons.Offer.ToArray();
            x = panel.center.x - (cards.Length * (CardWidth + Gap) - Gap) / 2f;
            foreach (var one in cards)
            {
                var card = new Rect(x, y, CardWidth, CardHeight);
                skin.Panel(card);
                GUI.contentColor = ColorOf(one.Entry.Sort);
                GUI.Label(new Rect(card.x + 10f, card.y + 8f, CardWidth - 20f, 40f), one.Name, name);
                GUI.Label(new Rect(card.x + 10f, card.y + 47f, CardWidth - 20f, 18f), KindOf(one), kind);
                GUI.contentColor = Color.white;
                AtlasBoardSkin.Rule(card.x + 14f, card.y + 67f, CardWidth - 28f);
                GUI.Label(new Rect(card.x + 12f, card.y + 73f, CardWidth - 24f, 106f), one.Text, body);
                if (GUI.Button(new Rect(card.x + 12f, card.yMax - 36f, CardWidth - 24f, 27f), "Take", theme.Action)) { BossBoons.Choose(one); return; }
                x += CardWidth + Gap;
            }
            y += CardHeight + 8f;
            x = panel.x + 16f;
            if (GUI.Button(new Rect(x, y, 210f, 28f), $"New choices · {BossBoons.RerollCost} essence", theme.Tab) && !BossBoons.Reroll(out message)) messageUntil = Time.unscaledTime + 4f;
            GUI.contentColor = AtlasBoardSkin.Muted;
            GUI.Label(new Rect(x + 222f, y + 4f, width - 222f, 22f), message != null && Time.unscaledTime < messageUntil ? message : "A boon lasts until you leave or reset the area.", theme.Status);
        }

        private static void DrawList(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            var panel = List;
            if (HoverText.Over(panel)) return;
            skin.Panel(panel);
            float x = panel.x + 12f, y = panel.y + 7f, width = panel.width - 24f;
            int mine = BossBoons.Mine.Count, waits = BossBoons.Waiting;
            GUI.contentColor = Color.white;
            GUI.Label(new Rect(x, y, width - 130f, 24f), mine == 0 ? "Boons" : $"Boons · {mine}{Extra()}", theme.RowName);
            if (waits > 0 && GUI.Button(new Rect(x + width - 126f, y, 66f, 22f), "Choose", theme.Action)) { open = asked = true; return; }
            if (!GameData.InCombat && mine > 0 && GUI.Button(new Rect(x + width - 56f, y, 56f, 22f), listed ? "Hide" : "Show", theme.Tab)) listed = !listed;
            if (!Expanded) return;
            y += 27f;
            AtlasBoardSkin.Rule(x, y, width);
            y += 3f;
            foreach (var one in BossBoons.Mine)
            {
                float height = body.CalcHeight(new GUIContent(one.Text), width);
                if (y + 22f + height > panel.yMax) break;
                GUI.contentColor = ColorOf(one.Entry.Sort);
                GUI.Label(new Rect(x, y, width, 21f), one.Name, theme.Column);
                GUI.contentColor = Color.white;
                GUI.Label(new Rect(x, y + 20f, width, height + 2f), one.Text, body);
                y += 26f + height;
            }
        }

        // What is building up.
        private static string Extra()
        {
            var parts = new List<string>();
            if (BossBoons.Has(BossBoons.Boon.KillingSpree) && BossBoons.Spree > 0) parts.Add($"spree +{BossBoons.Spree * 6}%");
            if (BossBoons.Has(BossBoons.Boon.RollingThunder)) parts.Add(BossBoons.Charge >= 1f ? "thunder ready" : $"thunder {BossBoons.Charge * 100f:0}%");
            if (BossBoons.Wisps > 0) parts.Add($"{BossBoons.Wisps} wisp{(BossBoons.Wisps == 1 ? "" : "s")}");
            if (BossBoons.Has(BossBoons.Boon.TurningSeasons) && BossBoons.Season > 0) parts.Add(new[] { "spring", "summer", "autumn", "winter" }[BossBoons.Season - 1]);
            return parts.Count == 0 ? "" : " · " + string.Join(" · ", parts.Take(2));
        }

        internal static void ShowForTest(bool list) { listed = list; open = !list; }
    }
}
