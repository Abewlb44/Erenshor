using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Invite co-op friends (ErenshorCoop) to your group. F7 opens a list of the human players in the session with an
    // Invite button each, so you need not target them. ErenshorCoop's own invite refuses players more than 3 levels
    // apart; that limit is lifted for human friends here (AI companions keep it). The friend still accepts or declines
    // through ErenshorCoop's own invite prompt.
    internal static class CoopInvites
    {
        private const int HumanPlayer = 3; // ErenshorCoop.Shared.EntityType.PLAYER
        private static bool resolved;
        private static Type entityType;
        private static FieldInfo clientInstance, playersField, localIdField, nameField, idField, characterField, kindField, zoneField;
        private static FieldInfo currentGroupField, leaderField, membersField, memberIdField, memberSimField;
        private static PropertyInfo clientRunning;
        private static MethodInfo invitePlayer;
        private static bool open;
        private static Vector2 scroll;
        private static string notice;
        private static float noticeUntil;
        // The stand-in's level while it is matched to yours for ErenshorCoop's level check.
        private static Stats matchedStats;
        private static int matchedLevel;

        internal readonly struct Friend
        {
            internal readonly object Entity;
            internal readonly string Name, Zone;
            internal readonly Character Character;
            internal readonly bool InGroup;
            internal Friend(object entity, string name, string zone, Character character, bool inGroup)
            {
                Entity = entity;
                Name = name;
                Zone = zone;
                Character = character;
                InGroup = inGroup;
            }
        }

        internal static void Install(Harmony harmony)
        {
            var inspect = AccessTools.DeclaredMethod(typeof(SimInspect), "InspectSim");
            if (inspect != null)
                harmony.Patch(inspect, prefix: new HarmonyMethod(typeof(CoopInvites), nameof(PlayerMenuInsteadOfInspect)) { priority = Priority.First });
            var invite = AccessTools.DeclaredMethod(typeof(SimPlayerGrouping), "InviteToGroup");
            if (invite == null) return;
            // Run first and last around ErenshorCoop's own invite hook, so the target's level matches only during its check.
            harmony.Patch(invite,
                prefix: new HarmonyMethod(typeof(CoopInvites), nameof(MatchTargetLevel)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(CoopInvites), nameof(RestoreLevel)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(CoopInvites), nameof(RestoreAfterError)));
        }

        private static bool Resolve()
        {
            if (resolved) return invitePlayer != null;
            var client = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ErenshorCoop.Client.ClientConnectionManager"))
                .FirstOrDefault(type => type != null);
            if (client == null) return false;
            resolved = true;
            var assembly = client.Assembly;
            clientInstance = AccessTools.Field(client, "Instance");
            playersField = AccessTools.Field(client, "Players");
            localIdField = AccessTools.Field(client, "LocalPlayerID");
            clientRunning = AccessTools.Property(client, "IsRunning");
            entityType = assembly.GetType("ErenshorCoop.Shared.Entity");
            if (entityType != null)
            {
                nameField = AccessTools.Field(entityType, "entityName");
                idField = AccessTools.Field(entityType, "entityID");
                characterField = AccessTools.Field(entityType, "character");
                kindField = AccessTools.Field(entityType, "type");
                zoneField = AccessTools.Field(entityType, "zone");
            }
            var group = assembly.GetType("ErenshorCoop.Client.Grouping.ClientGroup");
            currentGroupField = group == null ? null : AccessTools.Field(group, "currentGroup");
            var groupData = assembly.GetType("ErenshorCoop.Shared.SharedGroup+Group");
            leaderField = groupData == null ? null : AccessTools.Field(groupData, "leaderID");
            membersField = groupData == null ? null : AccessTools.Field(groupData, "groupList");
            var member = assembly.GetType("ErenshorCoop.Shared.SharedGroup+Member");
            memberIdField = member == null ? null : AccessTools.Field(member, "entityID");
            memberSimField = member == null ? null : AccessTools.Field(member, "isSim");
            var invites = assembly.GetType("ErenshorCoop.Client.Grouping.Invites");
            invitePlayer = invites == null || entityType == null ? null : invites.GetMethod("InvitePlayer",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { entityType }, null);
            return invitePlayer != null;
        }

        private static object Client => clientInstance?.GetValue(null);

        internal static bool Running => Resolve() && Client is UnityEngine.Object instance && instance != null
            && clientRunning?.GetValue(instance) is true;

        private static bool IsHuman(object entity) => entity != null && kindField != null && Convert.ToInt32(kindField.GetValue(entity)) == HumanPlayer;

        private static short LocalId => localIdField?.GetValue(Client) is short id ? id : (short)-1;

        // -1 when you have no group.
        private static short LeaderId
        {
            get
            {
                var group = currentGroupField?.GetValue(null);
                return group != null && leaderField?.GetValue(group) is short leader ? leader : (short)-1;
            }
        }

        internal static bool CanInvite => LeaderId == -1 || LeaderId == LocalId;

        private static bool InMyGroup(short id)
        {
            var group = currentGroupField?.GetValue(null);
            if (group == null || LeaderId == -1 || !(membersField?.GetValue(group) is IEnumerable members)) return false;
            foreach (var member in members)
                if (member != null && memberIdField?.GetValue(member) is short memberId && memberId == id
                    && memberSimField?.GetValue(member) is false) return true;
            return false;
        }

        internal static List<Friend> Friends()
        {
            var friends = new List<Friend>();
            if (!Running || !(playersField?.GetValue(Client) is IDictionary players)) return friends;
            foreach (var entity in players.Values)
            {
                if (!(entity is Component component) || component == null || !IsHuman(entity)) continue;
                var character = characterField?.GetValue(entity) as Character;
                string zone = zoneField?.GetValue(entity) as string ?? "";
                bool here = character != null && character.gameObject.activeInHierarchy && character.MyStats != null
                    && zone == SceneManager.GetActiveScene().name;
                short id = idField?.GetValue(entity) is short entityId ? entityId : (short)-1;
                friends.Add(new Friend(entity, nameField?.GetValue(entity) as string ?? "Player", zone,
                    here ? character : null, InMyGroup(id)));
            }
            return friends.OrderBy(friend => friend.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static bool Invite(Friend friend)
        {
            if (!Running) return Say("Co-op is not running.");
            if (!CanInvite) return Say("Only your group leader can invite players.");
            if (friend.InGroup) return Say(friend.Name + " is already in your group.");
            if (friend.Character == null) return Say(friend.Name + " must be in your zone to be invited.");
            if (GameData.PlayerStats?.Myself == null || !GameData.PlayerStats.Myself.Alive) return Say("You must be alive to invite players.");
            Match(friend.Character.MyStats);
            try
            {
                if (invitePlayer.Invoke(null, new[] { friend.Entity }) is true)
                    return Say("Invited " + friend.Name + " to your group.");
                return false;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Co-op invite failed: " + (exception.InnerException ?? exception).Message);
                return Say("The invite could not be sent.");
            }
            finally { Restore(); }
        }

        private static bool Say(string message)
        {
            notice = message;
            noticeUntil = Time.unscaledTime + 4f;
            UpdateSocialLog.LogAdd(message, "yellow");
            return false;
        }

        private static void Match(Stats stats)
        {
            Restore();
            var player = GameData.PlayerStats;
            if (stats == null || player == null) return;
            matchedStats = stats;
            matchedLevel = stats.Level;
            stats.Level = player.Level;
        }

        private static void Restore()
        {
            if (matchedStats != null) matchedStats.Level = matchedLevel;
            matchedStats = null;
        }

        // The game's own "invite your target" path: lift ErenshorCoop's level gap check for a human co-op friend.
        private static void MatchTargetLevel()
        {
            try
            {
                var target = GameData.PlayerControl?.CurrentTarget;
                if (target == null || !Running) return;
                var entity = target.GetComponent(entityType);
                if (IsHuman(entity) && target.MyStats != null) Match(target.MyStats);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Co-op invite level match failed: " + exception.Message); }
        }

        private static void RestoreLevel() => Restore();

        private static Exception RestoreAfterError(Exception __exception)
        {
            Restore();
            return __exception;
        }

        // --- Window -----------------------------------------------------------------------------------------------

        internal static void Tick()
        {
            if (Input.GetKeyDown(KeyCode.F7) && !GameData.InCharSelect)
            {
                if (Running) open = !open;
                else
                {
                    open = false;
                    Say("Start or join a co-op session to invite friends.");
                }
            }
            if (open && (!Running || GameData.InCharSelect)) open = false;
            WatchArrivals();
        }

        // A friend who just joined the session gets a short prompt with Invite and Trade.
        private static readonly HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
        private static string arrival;
        private static float arrivalUntil, nextScan;
        private static bool primed;

        private static void WatchArrivals()
        {
            if (!Running) { known.Clear(); arrival = null; primed = false; return; }
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + 1f;
            var names = Friends().Select(friend => friend.Name).ToList();
            foreach (var name in names)
                if (known.Add(name) && primed)
                {
                    arrival = name;
                    arrivalUntil = Time.unscaledTime + 25f;
                    UpdateSocialLog.LogAdd(name + " joined your game. Press F7 to invite or trade.", "yellow");
                }
            known.IntersectWith(names);
            primed = true;
            if (arrival != null && (Time.unscaledTime > arrivalUntil || !names.Contains(arrival))) arrival = null;
        }

        private static Rect ArrivalPanel => new Rect((Screen.width - 340) / 2f, 70, 340, 74);

        private static void DrawArrival(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (arrival == null) return;
            var friend = Friends().FirstOrDefault(entry => entry.Name == arrival);
            if (friend.Name == null) { arrival = null; return; }
            var panel = ArrivalPanel;
            skin.Panel(panel);
            GUILayout.BeginArea(new Rect(panel.x + 12, panel.y + 7, panel.width - 24, panel.height - 14));
            try
            {
                GUILayout.Label($"{arrival} joined your game", theme.RowName);
                GUILayout.BeginHorizontal();
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && !friend.InGroup && friend.Character != null && CanInvite;
                if (GUILayout.Button("Invite to group", theme.Action, GUILayout.Height(26))) { Invite(friend); arrival = null; }
                GUI.enabled = enabled && !CoopTrade.Busy;
                if (arrival != null && GUILayout.Button("Trade", theme.Tab, GUILayout.Height(26))) { CoopTrade.Request(arrival); arrival = null; }
                GUI.enabled = enabled;
                if (GUILayout.Button("Dismiss", theme.Tab, GUILayout.Width(70), GUILayout.Height(26))) arrival = null;
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndArea(); }
        }

        private static Rect Panel
        {
            get
            {
                float width = Mathf.Min(320, Screen.width - 24);
                return new Rect(Screen.width - width - 16, 120, width, 268);
            }
        }

        // Right-clicking a co-op player opens this menu in place of the sim inspect window (which also breaks on them).
        private static string menuFor;
        private static Vector2 menuAt;
        private static int menuOpenedFrame;

        private static bool PlayerMenuInsteadOfInspect(SimPlayer sim)
        {
            try
            {
                if (sim == null || !Running) return true;
                var character = sim.GetComponent<Character>();
                var friend = Friends().FirstOrDefault(entry => entry.Character != null && entry.Character == character);
                if (friend.Name == null) return true;
                menuFor = friend.Name;
                var mouse = Input.mousePosition;
                menuAt = new Vector2(Mathf.Clamp(mouse.x, 4, Screen.width - 184), Mathf.Clamp(Screen.height - mouse.y, 4, Screen.height - 140));
                menuOpenedFrame = Time.frameCount;
                return false;
            }
            catch (Exception) { return true; }
        }

        private static Rect MenuRect => new Rect(menuAt.x, menuAt.y, 180, 132);

        private static void DrawPlayerMenu(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (menuFor == null) return;
            var friend = Friends().FirstOrDefault(entry => entry.Name == menuFor);
            var current = Event.current;
            if (friend.Name == null || !Running
                || current.type == EventType.MouseDown && Time.frameCount > menuOpenedFrame + 1 && !MenuRect.Contains(current.mousePosition))
            {
                menuFor = null;
                return;
            }
            var rect = MenuRect;
            skin.Panel(rect);
            GUILayout.BeginArea(new Rect(rect.x + 10, rect.y + 6, rect.width - 20, rect.height - 12));
            try
            {
                GUILayout.Label(friend.Name, theme.RowName);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && !CoopTrade.Busy;
                if (GUILayout.Button("Trade", theme.Tab, GUILayout.Height(26))) { CoopTrade.Request(friend.Name); menuFor = null; }
                GUI.enabled = enabled && !friend.InGroup && friend.Character != null && CanInvite;
                if (menuFor != null && GUILayout.Button(friend.InGroup ? "In your group" : "Invite to group", theme.Tab, GUILayout.Height(26)))
                {
                    Invite(friend);
                    menuFor = null;
                }
                GUI.enabled = enabled;
                if (menuFor != null && GUILayout.Button("Close", theme.Tab, GUILayout.Height(26))) menuFor = null;
            }
            finally { GUILayout.EndArea(); }
        }

        internal static bool Covers(Vector2 mouse)
        {
            var point = new Vector2(mouse.x, Screen.height - mouse.y);
            return open && Panel.Contains(point) || arrival != null && ArrivalPanel.Contains(point) || menuFor != null && MenuRect.Contains(point);
        }

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            DrawArrival(skin, theme);
            DrawPlayerMenu(skin, theme);
            if (!open) return;
            var panel = Panel;
            skin.Panel(panel);
            var inner = new Rect(panel.x + 12, panel.y + 7, panel.width - 24, panel.height - 14);
            GUILayout.BeginArea(inner);
            try
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Co-op Friends", theme.RowName, GUILayout.ExpandWidth(true));
                if (GUILayout.Button("Close", theme.Tab, GUILayout.Width(60), GUILayout.Height(22))) open = false;
                GUILayout.EndHorizontal();
                AtlasBoardSkin.Rule(0, 26, inner.width);
                GUILayout.Space(6);
                if (!CanInvite) GUILayout.Label("Only your group leader can invite players.", theme.Column);
                var friends = Friends();
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(inner.height - 62));
                if (friends.Count == 0) GUILayout.Label("No other players are in this session.", theme.Column);
                foreach (var friend in friends)
                {
                    GUILayout.BeginHorizontal();
                    string where = friend.InGroup ? "In your group" : friend.Character != null
                        ? $"Level {friend.Character.MyStats.Level} · here" : $"In {friend.Zone}";
                    GUILayout.Label($"{friend.Name}\n<size=11>{where}</size>", GUILayout.ExpandWidth(true));
                    bool enabled = GUI.enabled;
                    GUI.enabled = enabled && !friend.InGroup && friend.Character != null && CanInvite;
                    if (GUILayout.Button("Invite", theme.Tab, GUILayout.Width(64), GUILayout.Height(26))) Invite(friend);
                    GUI.enabled = enabled && !CoopTrade.Busy;
                    if (GUILayout.Button("Trade", theme.Tab, GUILayout.Width(58), GUILayout.Height(26))) CoopTrade.Request(friend.Name);
                    GUI.enabled = enabled;
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
                GUILayout.Label(notice != null && Time.unscaledTime < noticeUntil ? notice
                    : "Invites use the co-op prompt. Trades open a trade window.", theme.Status);
            }
            finally { GUILayout.EndArea(); }
        }
    }
}
