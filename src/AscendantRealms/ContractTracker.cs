using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The contract tracker: every contract you hold, on screen like a quest log, with what is left to do and a live countdown
    // for the timed ones. Drag it by its title; the arrow folds it. Its place and state are kept.
    internal static class ContractTracker
    {
        private const float Width = 312f, HeadHeight = 30f, LineHeight = 21f, Gap = 9f;
        private const string Saved = "AscendantRealms.ContractTracker.";
        private static bool loaded, folded, dragging;
        private static Vector2 place, grip;
        private static GUIStyle title, line, right;

        internal sealed class Step
        {
            internal string Text, Count;
            internal float Share;
        }

        // The week's gauntlet is listed once it is under way.
        private static bool Running => DungeonTrials.Ready && DungeonTrials.Weekly.Begun && !DungeonTrials.Weekly.Finished;
        private static bool Shown => DungeonContracts.Ready && (DungeonContracts.Active.Any() || Running) && GameData.PlayerStats != null
            && !GameData.Zoning && !GameData.InCharSelect;

        private static DungeonContracts.Contract[] Listed
        {
            get
            {
                string here = DungeonContracts.OfferScene;
                return DungeonContracts.Active.OrderBy(contract => contract.Done ? 0 : contract.Scene == here ? 1 : contract.Kind == DungeonContracts.Kind.Grand ? 3 : 2).ToArray();
            }
        }

        // What a contract still asks for.
        internal static List<Step> Steps(DungeonContracts.Contract contract)
        {
            var steps = new List<Step>();
            void Add(string text, int done, int needed) => steps.Add(new Step { Text = text, Count = $"{Math.Min(done, needed)}/{needed}", Share = needed <= 0 ? 1f : Mathf.Clamp01((float)done / needed) });
            string goal = contract.Kind switch
            {
                DungeonContracts.Kind.Hunt => contract.Target + " slain",
                DungeonContracts.Kind.Quarry => contract.Target + " slain",
                DungeonContracts.Kind.Relics => "Relics recovered",
                DungeonContracts.Kind.Clear => "Full clears",
                DungeonContracts.Kind.Swift => "Full clear in time",
                DungeonContracts.Kind.Slayer => "Bosses slain",
                DungeonContracts.Kind.Ritual => "Channels broken",
                DungeonContracts.Kind.Untouched => "Bosses beaten without being hit",
                DungeonContracts.Kind.Grand => "Dungeons cleared",
                _ => "Enemies slain"
            };
            Add(goal, contract.Progress, contract.Needed);
            bool clearing = contract.Kind == DungeonContracts.Kind.Clear || contract.Kind == DungeonContracts.Kind.Swift;
            if (clearing && contract.Progress < contract.Needed && contract.Scene == DungeonContracts.OfferScene && DungeonClear.PercentHere is int percent)
                steps.Add(new Step { Text = "This clear", Count = percent + "%", Share = percent / 100f });
            if (contract.Bosses > 0) Add("Bosses slain", contract.BossKills, contract.Bosses);
            return steps;
        }

        // The line under the title: ready to claim, the countdown, or where to go.
        internal static (string Text, Color Color) Status(DungeonContracts.Contract contract)
        {
            if (contract.Done) return ("Complete! Claim it at any well.", new Color(.62f, .92f, .55f));
            string where = contract.Scene == null ? "Any dungeon" : contract.Scene == DungeonContracts.OfferScene ? "Here" : "In " + DungeonContracts.ZoneName(contract.Scene);
            if (contract.Kind == DungeonContracts.Kind.Grand) return ($"Any dungeon · ends in {Clock(DungeonContracts.GrandSecondsLeft)}", AtlasBoardSkin.Muted);
            int limit = DungeonContracts.TimeLimit(contract);
            if (limit <= 0) return (where + (contract.Deathless ? " · dying starts it over" : ""), AtlasBoardSkin.Muted);
            if (contract.Progress >= contract.Needed) return (where + " · beaten in time", AtlasBoardSkin.Muted);
            var left = DungeonContracts.SecondsLeft(contract);
            if (left == null) return ($"{where} · {limit}:00, starts at your first kill", AtlasBoardSkin.Muted);
            if (left <= 0f) return ("Out of time. Clear to 100%, then reset the area.", new Color(1f, .45f, .4f));
            return ($"{Clock(left.Value)} left{(contract.Deathless ? " · don't die" : "")}", left < 60f ? new Color(1f, .45f, .4f) : AtlasBoardSkin.Gold);
        }

        internal static string Clock(float seconds)
        {
            int left = Mathf.Max(0, Mathf.CeilToInt(seconds));
            return left >= 86400 ? $"{left / 86400}d {left % 86400 / 3600}h" : left >= 3600 ? $"{left / 3600}h {left % 3600 / 60}m" : $"{left / 60}:{left % 60:00}";
        }

        private static float HeightOf(DungeonContracts.Contract contract) => 40f + (contract.Done ? 0f : Steps(contract).Count * LineHeight) + Gap;

        internal static Rect Panel
        {
            get
            {
                Restore();
                float height = HeadHeight + (folded ? 6f : Listed.Sum(HeightOf) + (Running ? 40f + LineHeight + Gap : 0f) + 6f);
                return new Rect(Mathf.Clamp(place.x, 0f, Mathf.Max(0f, Screen.width - Width)), Mathf.Clamp(place.y, 0f, Mathf.Max(0f, Screen.height - height)), Width, height);
            }
        }

        private static void Restore()
        {
            if (loaded) return;
            loaded = true;
            // Under the minimap to begin with.
            place = new Vector2(PlayerPrefs.GetFloat(Saved + "x", Screen.width - Width - 28f), PlayerPrefs.GetFloat(Saved + "y", 350f));
            folded = PlayerPrefs.GetInt(Saved + "folded", 0) == 1;
        }

        private static void Keep()
        {
            PlayerPrefs.SetFloat(Saved + "x", place.x);
            PlayerPrefs.SetFloat(Saved + "y", place.y);
            PlayerPrefs.SetInt(Saved + "folded", folded ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal static bool Covers(Vector2 mouse) => Shown && (dragging || !BossMarkers.LargeMapOver(Panel) && Panel.Contains(new Vector2(mouse.x, Screen.height - mouse.y)));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (!Shown) { dragging = false; return; }
            title ??= new GUIStyle(theme.RowName) { wordWrap = false, clipping = TextClipping.Clip };
            line ??= new GUIStyle(theme.Column) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            right ??= new GUIStyle(line) { alignment = TextAnchor.MiddleRight };
            var panel = Panel;
            if (!dragging && (HoverText.Over(panel) || BossMarkers.LargeMapOver(panel))) return;
            var tint = GUI.contentColor;
            var fill = GUI.color;
            skin.Panel(panel);
            var listed = Listed;
            float x = panel.x + 12f, width = panel.width - 24f, y = panel.y + 4f;
            if (GUI.Button(new Rect(panel.xMax - 36f, y + 1f, 26f, 21f), folded ? "+" : "–", theme.Tab)) { folded = !folded; Keep(); }
            Drag(new Rect(panel.x, panel.y, panel.width - 40f, HeadHeight));
            try
            {
                int ready = listed.Count(contract => contract.Done);
                GUI.contentColor = AtlasBoardSkin.Gold;
                GUI.Label(new Rect(x, y, width - 30f, 24f), $"Contracts{(ready > 0 ? $" · {ready} ready" : folded ? $" ({listed.Length})" : "")}", title);
                if (folded) return;
                y = panel.y + HeadHeight;
                void Bar(Step step)
                {
                    GUI.color = new Color(0f, 0f, 0f, .45f);
                    GUI.DrawTexture(new Rect(x, y + 16f, width, 3f), Texture2D.whiteTexture);
                    GUI.color = step.Share >= 1f ? new Color(.45f, .8f, .4f) : new Color(.9f, .66f, .25f);
                    GUI.DrawTexture(new Rect(x, y + 16f, width * step.Share, 3f), Texture2D.whiteTexture);
                    GUI.color = fill;
                    GUI.contentColor = step.Share >= 1f ? new Color(.62f, .92f, .55f) : AtlasBoardSkin.Light;
                    GUI.Label(new Rect(x, y - 2f, width - 64f, 18f), step.Text, line);
                    GUI.Label(new Rect(x + width - 62f, y - 2f, 62f, 18f), step.Count, right);
                    y += LineHeight;
                }
                if (Running)
                {
                    var weekly = DungeonTrials.Weekly;
                    GUI.contentColor = AscendantRealmsPlugin.GradeColor(DungeonContracts.Grade.Grand);
                    GUI.Label(new Rect(x, y, width, 21f), $"Weekly gauntlet · {TierLadder.TierName(weekly.Tier)}", title);
                    GUI.contentColor = weekly.Left == 1 ? new Color(1f, .45f, .4f) : AtlasBoardSkin.Muted;
                    GUI.Label(new Rect(x, y + 20f, width, 18f), $"{weekly.Left} {(weekly.Left == 1 ? "life" : "lives")} left · ends in {Clock(DungeonContracts.GrandSecondsLeft)}", line);
                    y += 40f;
                    Bar(new Step { Text = "Next: " + DungeonContracts.ZoneName(weekly.Next.Scene), Count = $"{weekly.Won}/{weekly.Runs.Count}", Share = (float)weekly.Won / weekly.Runs.Count });
                    y += Gap;
                }
                foreach (var contract in listed)
                {
                    GUI.contentColor = AscendantRealmsPlugin.GradeColor(contract.Grade);
                    GUI.Label(new Rect(x, y, width, 21f), DungeonContracts.Title(contract), title);
                    var (text, color) = Status(contract);
                    GUI.contentColor = color;
                    GUI.Label(new Rect(x, y + 20f, width, 18f), text, line);
                    y += 40f;
                    if (!contract.Done)
                        foreach (var step in Steps(contract)) Bar(step);
                    y += Gap;
                }
            }
            finally { GUI.contentColor = tint; GUI.color = fill; }
        }

        private static void Drag(Rect handle)
        {
            int id = GUIUtility.GetControlID("AscendantContractTracker".GetHashCode(), FocusType.Passive, handle);
            var now = Event.current;
            switch (now.GetTypeForControl(id))
            {
                case EventType.MouseDown when now.button == 0 && handle.Contains(now.mousePosition):
                    GUIUtility.hotControl = id;
                    dragging = true;
                    grip = now.mousePosition - new Vector2(Panel.x, Panel.y);
                    now.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    place = now.mousePosition - grip;
                    now.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    dragging = false;
                    place = new Vector2(Panel.x, Panel.y);
                    Keep();
                    now.Use();
                    break;
            }
        }
    }
}
