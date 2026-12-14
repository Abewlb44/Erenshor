using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ErenshorCoop80Runtime
{
    public sealed partial class TitleCoopMenu : MonoBehaviour
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const string ProtocolKey = "ascendant-coop-menu";
        private const string ReadyKey = "ascendant-coop-ready";
        private const string Protocol = "1";
        private const int SteamVirtualPort = 7777;
        private static TitleCoopMenu menu;
        private static Type lobbyType;
        private static Type networkingType;
        private static Type clientType;
        private static FieldInfo titleConfirmed;
        private readonly Dictionary<CSteamID, string> friends = new Dictionary<CSteamID, string>();
        private CallResult<LobbyCreated_t> creation;
        private ELobbyType hostVisibility;
        private CSteamID hosted;
        private CSteamID queued;
        private bool creating;
        private bool open;
        private bool worldNotice;
        private float refreshAt;
        private float joinDeadline;
        private Vector2 scroll;
        private string status = "";

        internal static void Install(Harmony harmony, Assembly coop)
        {
            if (menu != null) return;
            lobbyType = coop.GetType("ErenshorCoop.Steam.Lobby", true);
            networkingType = coop.GetType("ErenshorCoop.Steam.Networking", true);
            clientType = coop.GetType("ErenshorCoop.Client.ClientConnectionManager", true);
            titleConfirmed = AccessTools.Field(typeof(InputListener), "confirmed");
            var container = new GameObject("Erenshor Co-op title menu");
            DontDestroyOnLoad(container);
            menu = container.AddComponent<TitleCoopMenu>();
            foreach (var route in new[] { "OnLobbyJoinRequested", "OnRichJoinRequested" })
            {
                var hook = route == "OnLobbyJoinRequested" ? nameof(QueueFriendInvite) : nameof(QueueRichInvite);
                harmony.Patch(lobbyType.GetMethod(route, Static),
                    prefix: new HarmonyMethod(typeof(TitleCoopMenu), hook) { priority = Priority.First });
            }
            harmony.Patch(lobbyType.GetMethod("JoinLobby", Static),
                prefix: new HarmonyMethod(typeof(TitleCoopMenu), nameof(DeferBeforeWorld)) { priority = Priority.First });
        }

        private static bool SteamReady => (bool)lobbyType.GetField("isInit", Static).GetValue(null);
        private static bool IsTitleMenu => SceneManager.GetActiveScene().name == "Menu" && FindObjectOfType<MainMenu>() != null;
        private static bool InWorld => SceneManager.GetActiveScene().name != "Menu" && GameData.PlayerStats != null
            && GameData.PlayerControl != null && !GameData.InCharSelect;
        private static bool Valid(CSteamID room) => room.IsValid() && room.IsLobby();

        private static bool QueueFriendInvite(GameLobbyJoinRequested_t __0) => DeferBeforeWorld(__0.m_steamIDLobby);

        private static bool QueueRichInvite(GameRichPresenceJoinRequested_t __0)
        {
            if (InWorld || !SteamLobbyCommands.TryLobbyCode(__0.m_rgchConnect, out var room)) return true;
            return DeferBeforeWorld(room);
        }

        private static bool DeferBeforeWorld(CSteamID __0)
        {
            if (InWorld) return true;
            if (menu != null && Valid(__0)) menu.QueueJoin(__0);
            return false;
        }

        private void Update()
        {
            RefreshDirectHostStatus();
            if (!InWorld)
            {
                if (SteamReady && open && showSteam && Time.unscaledTime >= refreshAt) Refresh();
                if (directStarted && IsTitleMenu) ClearDirectConnection("Direct connection canceled when you returned to the title.");
                return;
            }
            if (directRequest == DirectRequest.None && (!SteamReady || !Valid(hosted) && !Valid(queued))) return;
            var connection = clientType.GetField("Instance", Static).GetValue(null);
            if (connection == null || !(clientType.GetField("LocalPlayer", Instance).GetValue(connection) is Component local)
                || !local || local.gameObject != GameData.PlayerStats.Myself.gameObject)
                return;

            if (directRequest != DirectRequest.None) UpdateDirectConnection(connection);
            else if (Valid(hosted)) StartWorldHost();
            else PollWorldJoin();
        }

        private void OnGUI()
        {
            if (!IsTitleMenu) return;
            var input = FindObjectOfType<InputListener>();
            if (input != null && titleConfirmed != null && !(bool)titleConfirmed.GetValue(input)) return;
            if (GUI.Button(new Rect(22, 18, 140, 34), "Co-op"))
            {
                open = !open;
                if (open && SteamReady && showSteam) Refresh();
            }
            if (!open) return;
            int width = Math.Min(430, Screen.width - 44);
            int height = Math.Min(414, Screen.height - 70);
            GUILayout.BeginArea(new Rect(22, 59, width, height), GUI.skin.box);
            try
            {
                GUILayout.BeginHorizontal();
                try
                {
                    if (GUILayout.Toggle(!showSteam, "Direct Connection", GUI.skin.button)) showSteam = false;
                    if (GUILayout.Toggle(showSteam, "Steam Friends", GUI.skin.button) && !showSteam)
                    {
                        showSteam = true;
                        if (SteamReady) Refresh();
                    }
                }
                finally { GUILayout.EndHorizontal(); }
                if (!showSteam)
                {
                    DrawDirectConnection();
                    return;
                }
                GUILayout.Label("Steam co-op");
                if (!SteamReady)
                {
                    GUILayout.Label("Steam is unavailable. Launch Erenshor through Steam.");
                    return;
                }

                GUILayout.BeginHorizontal();
                try
                {
                    using (new GuiEnabled(CanChooseConnection))
                        if (GUILayout.Button(creating ? "Creating lobby…" : "Host a Game")) BeginHosting(ELobbyType.k_ELobbyTypeFriendsOnly);
                    if (GUILayout.Button("Refresh Games")) Refresh();
                }
                finally { GUILayout.EndHorizontal(); }

                if (Valid(hosted))
                {
                    GUILayout.Label("Lobby open. Choose your character to start the game.");
                    GUILayout.BeginHorizontal();
                    try
                    {
                        if (GUILayout.Button("Invite Friends")) SteamFriends.ActivateGameOverlayInviteDialog(hosted);
                        if (GUILayout.Button("Cancel Hosting")) CancelHost();
                    }
                    finally { GUILayout.EndHorizontal(); }
                }
                else if (Valid(queued))
                {
                    GUILayout.Label("Game selected. Choose your character to join.");
                    if (GUILayout.Button("Cancel Join")) ClearJoin("Join canceled.");
                }

                if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);
                GUILayout.Space(8);
                GUILayout.Label("Friends' hosted games");
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(Math.Max(80, height - 185)));
                try
                {
                    bool any = false;
                    foreach (var row in friends.OrderBy(pair => pair.Value, StringComparer.CurrentCultureIgnoreCase))
                    {
                        if (SteamMatchmaking.GetLobbyData(row.Key, ProtocolKey) != Protocol) continue;
                        any = true;
                        DrawGame(row);
                    }
                    if (!any) GUILayout.Label("No compatible games from Steam friends yet.");
                }
                finally { GUILayout.EndScrollView(); }
            }
            finally { GUILayout.EndArea(); }
        }

        private void DrawGame(KeyValuePair<CSteamID, string> row)
        {
            string name = SteamMatchmaking.GetLobbyData(row.Key, "name");
            if (string.IsNullOrWhiteSpace(name)) name = row.Value + "'s game";
            bool ready = SteamMatchmaking.GetLobbyData(row.Key, ReadyKey) == "1";
            int members = SteamMatchmaking.GetNumLobbyMembers(row.Key);
            int limit = SteamMatchmaking.GetLobbyMemberLimit(row.Key);
            GUILayout.BeginHorizontal(GUI.skin.box);
            try
            {
                GUILayout.Label($"{name}\n{(ready ? "Ready" : "Host choosing a character")} · {members}/{Math.Max(1, limit)}");
                using (new GuiEnabled(CanChooseConnection && (limit == 0 || members < limit)))
                    if (GUILayout.Button("Join", GUILayout.Width(72))) QueueJoin(row.Key);
            }
            finally { GUILayout.EndHorizontal(); }
        }

        private void Refresh()
        {
            refreshAt = Time.unscaledTime + 4f;
            friends.Clear();
            const EFriendFlags flags = EFriendFlags.k_EFriendFlagImmediate;
            var app = SteamUtils.GetAppID();
            int count = SteamFriends.GetFriendCount(flags);
            for (int index = 0; index < count; index++)
            {
                var friend = SteamFriends.GetFriendByIndex(index, flags);
                if (!SteamFriends.GetFriendGamePlayed(friend, out var game) || game.m_gameID.AppID() != app) continue;
                var room = game.m_steamIDLobby;
                if (!Valid(room))
                    SteamLobbyCommands.TryLobbyCode(SteamFriends.GetFriendRichPresence(friend, "connect"), out room);
                if (!Valid(room) || room == hosted || friends.ContainsKey(room)) continue;
                friends.Add(room, SteamFriends.GetFriendPersonaName(friend));
                SteamMatchmaking.RequestLobbyData(room);
            }
        }

        private void BeginHosting(ELobbyType visibility)
        {
            if (!CanChooseConnection) return;
            creating = true;
            hostVisibility = visibility;
            status = "";
            creation?.Dispose();
            creation = CallResult<LobbyCreated_t>.Create(HostCreated);
            creation.Set(SteamMatchmaking.CreateLobby(visibility, 4));
        }

        private void HostCreated(LobbyCreated_t result, bool networkError)
        {
            creating = false;
            var room = new CSteamID(result.m_ulSteamIDLobby);
            if (networkError || result.m_eResult != EResult.k_EResultOK || !Valid(room))
            {
                status = "Steam could not create the lobby. Try again.";
                return;
            }
            hosted = room;
            string name = SteamFriends.GetPersonaName() + "'s Erenshor game";
            if (!SteamMatchmaking.SetLobbyData(room, "name", name)
                || !SteamMatchmaking.SetLobbyData(room, "hasPassword", "false")
                || !SteamMatchmaking.SetLobbyData(room, "port", SteamVirtualPort.ToString())
                || !SteamMatchmaking.SetLobbyData(room, ReadyKey, "0")
                || !SteamMatchmaking.SetLobbyData(room, ProtocolKey, Protocol))
            {
                CancelHost();
                status = "Steam could not publish the hosted game.";
                return;
            }
            if (hostVisibility != ELobbyType.k_ELobbyTypePrivate)
                SteamFriends.SetRichPresence("connect", "+connect_lobby " + room);
        }

        private void StartWorldHost()
        {
            var room = hosted;
            hosted = default;
            lobbyType.GetField("lobbyID", Static).SetValue(null, room);
            lobbyType.GetField("isInLobby", Static).SetValue(null, true);
            lobbyType.GetField("isLobbyHost", Static).SetValue(null, true);
            lobbyType.GetField("lobbyPassword", Static).SetValue(null, "");
            networkingType.GetMethod("StartHost", Static).Invoke(null, new object[] { SteamVirtualPort, false });
            var socket = (HSteamListenSocket)networkingType.GetField("_listenSocket", Static).GetValue(null);
            if (socket != HSteamListenSocket.Invalid && SteamMatchmaking.SetLobbyData(room, ReadyKey, "1"))
            {
                if (hostVisibility != ELobbyType.k_ELobbyTypePrivate)
                    SteamFriends.SetRichPresence("connect", "+connect_lobby " + room);
                Notice("Your Steam lobby is ready. Friends can join from the Co-op menu.");
            }
            else
            {
                networkingType.GetMethod("Cleanup", Static).Invoke(null, null);
                Notice("Steam could not start the hosted game.");
            }
        }

        private void QueueJoin(CSteamID room)
        {
            if (!Valid(room) || creating || Valid(hosted) || directRequest != DirectRequest.None) return;
            queued = room;
            joinDeadline = 0;
            worldNotice = false;
            open = true;
            SteamMatchmaking.RequestLobbyData(room);
        }

        private void PollWorldJoin()
        {
            string protocol = SteamMatchmaking.GetLobbyData(queued, ProtocolKey);
            bool ready = SteamMatchmaking.GetLobbyData(queued, ReadyKey) == "1";
            // Steam invites from the previous in-game host flow have the original port but no menu marker.
            if (protocol == Protocol ? ready : protocol == "" && SteamMatchmaking.GetLobbyData(queued, "port") == SteamVirtualPort.ToString())
            {
                var room = queued;
                ClearJoin("");
                lobbyType.GetMethod("JoinLobby", Static).Invoke(null, new object[] { room, "" });
                return;
            }
            if (!worldNotice)
            {
                worldNotice = true;
                joinDeadline = Time.unscaledTime + 90f;
                Notice("Waiting for your friend to finish loading the hosted game.");
            }
            if (Time.unscaledTime >= joinDeadline)
            {
                ClearJoin("");
                Notice("The host did not become ready. Rejoin using a fresh invite or return to the title menu.");
            }
            else if (Time.unscaledTime >= refreshAt)
            {
                refreshAt = Time.unscaledTime + 4f;
                SteamMatchmaking.RequestLobbyData(queued);
            }
        }

        private void CancelHost()
        {
            if (Valid(hosted))
            {
                SteamMatchmaking.LeaveLobby(hosted);
                if (hostVisibility != ELobbyType.k_ELobbyTypePrivate) SteamFriends.ClearRichPresence();
            }
            hosted = default;
            status = "Lobby closed.";
        }

        private void ClearJoin(string message)
        {
            queued = default;
            worldNotice = false;
            status = message;
        }

        private void OnDestroy()
        {
            if (SteamReady && Valid(hosted)) CancelHost();
            creation?.Dispose();
        }

        private static void Notice(string text) => UpdateSocialLog.LogAdd(new ChatLogLine(text, ChatLogLine.LogType.SystemMessages, ""));

        private readonly struct GuiEnabled : IDisposable
        {
            private readonly bool original;
            internal GuiEnabled(bool allowed)
            {
                original = GUI.enabled;
                GUI.enabled = original && allowed;
            }
            public void Dispose() => GUI.enabled = original;
        }
    }
}
