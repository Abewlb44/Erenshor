using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Steamworks;

namespace ErenshorCoop80Runtime
{
    internal static class SteamLobbyCommands
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Type lobby;
        private static FieldInfo steamReady;

        internal static void Install(Harmony harmony, Assembly coop)
        {
            lobby = coop.GetType("ErenshorCoop.Steam.Lobby", true);
            steamReady = coop.GetType("ErenshorCoop.ErenshorCoopMod", true).GetField("CompatibilitySteamReady", Static);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(TypeText), "CheckCommands"),
                prefix: new HarmonyMethod(typeof(SteamLobbyCommands), nameof(CheckCommands)) { priority = Priority.First });
            harmony.Patch(lobby.GetMethod("OnRichJoinRequested", Static),
                prefix: new HarmonyMethod(typeof(SteamLobbyCommands), nameof(RichJoin)));
            harmony.Patch(lobby.GetMethod("OnLobbyJoin", Static),
                prefix: new HarmonyMethod(typeof(SteamLobbyCommands), nameof(ValidateLobbyEntry)));
        }

        internal static bool TryLobbyCode(string value, out CSteamID id)
        {
            id = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            value = value.Trim();
            const string invitePrefix = "+connect_lobby ";
            if (value.StartsWith(invitePrefix, StringComparison.OrdinalIgnoreCase))
                value = value.Substring(invitePrefix.Length).Trim();
            if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong numeric))
                return false;
            id = new CSteamID(numeric);
            return id.IsValid() && id.IsLobby();
        }

        private static bool CheckCommands(TypeText __instance)
        {
            string input = __instance.typed?.text?.Trim();
            if (string.IsNullOrEmpty(input)) return true;
            var parts = input.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string command = parts[0].ToLowerInvariant();
            if (command != "/coophost" && command != "/coopjoin" && command != "/coopinvite" && command != "/coopcode")
                return true;

            __instance.typed.text = "";
            if (GameData.PlayerStats == null || GameData.InCharSelect)
            {
                Notice("Enter the world before using Erenshor Co-op commands.");
                return false;
            }
            if (!(bool)steamReady.GetValue(null) || !Flag("isInit"))
            {
                Notice("Steam lobbies are unavailable. Open Erenshor from Steam, or use the Direct Connection tab.");
                return false;
            }
            switch (command)
            {
                case "/coophost":
                    if (Flag("isInLobby") || lobby.GetField("lobbyCreatedCallback", Static).GetValue(null) != null)
                    {
                        Notice("Leave your current lobby or wait for hosting to finish.");
                        break;
                    }
                    string name = GameData.PlayerStats.MyName + "'s Co-op";
                    Invoke("CreateLobby", name, "", ELobbyType.k_ELobbyTypeFriendsOnly, 4);
                    Notice("Creating a friends-only Steam lobby. Use /coopinvite when it is ready.");
                    break;
                case "/coopjoin":
                    if (parts.Length == 2 && TryLobbyCode(parts[1], out var id)) Join(id);
                    else Notice("Usage: /coopjoin <Steam lobby code>");
                    break;
                case "/coopinvite":
                case "/coopcode":
                    if (!Flag("isInLobby"))
                    {
                        Notice("Start or join a Steam lobby first.");
                        break;
                    }
                    if (command == "/coopinvite") Invoke("InviteFriends");
                    else Notice($"Steam lobby code: {lobby.GetField("lobbyID", Static).GetValue(null)}");
                    break;
            }
            return false;
        }

        private static bool RichJoin(GameRichPresenceJoinRequested_t __0)
        {
            if (!TryLobbyCode(__0.m_rgchConnect, out var id))
            {
                Notice("The Steam invitation did not contain a valid Erenshor lobby code.");
                return false;
            }
            Join(id);
            return false;
        }

        private static bool ValidateLobbyEntry(LobbyEnter_t __0)
        {
            if (Flag("isLobbyHost")) return true;
            if (__0.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Notice($"Steam could not join the lobby ({(EChatRoomEnterResponse)__0.m_EChatRoomEnterResponse}).");
                return false;
            }
            var requested = (CSteamID)lobby.GetField("lobbyID", Static).GetValue(null);
            return requested.m_SteamID == __0.m_ulSteamIDLobby;
        }

        private static void Join(CSteamID id)
        {
            if (!(bool)steamReady.GetValue(null) || !Flag("isInit")) return;
            if (Flag("isInLobby"))
            {
                Notice("Leave your current Steam lobby before joining another.");
                return;
            }
            Invoke("JoinLobby", id, "");
            Notice("Joining the Steam lobby…");
        }

        private static bool Flag(string name) => (bool)lobby.GetField(name, Static).GetValue(null);
        private static void Invoke(string name, params object[] args) => lobby.GetMethod(name, Static).Invoke(null, args);
        private static void Notice(string text) => UpdateSocialLog.LogAdd(new ChatLogLine(text, ChatLogLine.LogType.SystemMessages, ""));
    }
}
