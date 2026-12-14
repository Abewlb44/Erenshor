using System;
using System.Globalization;
using System.Net;
using UnityEngine;

namespace ErenshorCoop80Runtime
{
    public sealed partial class TitleCoopMenu
    {
        private enum DirectRequest { None, Host, Join }

        private const int DefaultDirectPort = 7777;
        private const float DirectConnectTimeout = 35f;
        private DirectRequest directRequest;
        private bool showSteam;
        private string addressInput = "";
        private string portInput = DefaultDirectPort.ToString(CultureInfo.InvariantCulture);
        private string directAddress;
        private int directPort;
        private bool directStarted;
        private bool directHostReady;
        private float directDeadline;
        private float directRetryAt;

        private bool CanChooseConnection => directRequest == DirectRequest.None && !creating && !Valid(hosted) && !Valid(queued);

        private void DrawDirectConnection()
        {
            GUILayout.Label("Host or join over UDP");
            GUILayout.Label("Use your friend's reachable IP address or hostname.");
            addressInput = GUILayout.TextField(addressInput, 253);
            GUILayout.BeginHorizontal();
            try
            {
                GUILayout.Label("UDP port", GUILayout.Width(75));
                portInput = GUILayout.TextField(portInput, 5, GUILayout.Width(64));
            }
            finally { GUILayout.EndHorizontal(); }
            if (directRequest == DirectRequest.None)
            {
                using (new GuiEnabled(CanChooseConnection))
                {
                    GUILayout.BeginHorizontal();
                    try
                    {
                        if (GUILayout.Button("Host Direct Game")) QueueDirectHost(portInput);
                        if (GUILayout.Button("Join by Address")) QueueDirectJoin(addressInput, portInput);
                    }
                    finally { GUILayout.EndHorizontal(); }
                }
            }
            else if (GUILayout.Button("Cancel")) ClearDirectConnection("Direct connection canceled.");
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);
        }

        private bool QueueDirectHost(string port) => QueueDirectConnection(DirectRequest.Host, "127.0.0.1", port);
        private bool QueueDirectJoin(string address, string port) => QueueDirectConnection(DirectRequest.Join, address, port);

        private bool QueueDirectConnection(DirectRequest request, string address, string port)
        {
            if (!IsTitleMenu || !CanChooseConnection) return false;
            if (!int.TryParse(port?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || number > 65535)
            {
                status = "Enter a UDP port from 1 to 65535.";
                return false;
            }
            address = address?.Trim() ?? "";
            if (address.StartsWith("[", StringComparison.Ordinal) && address.EndsWith("]", StringComparison.Ordinal))
                address = address.Substring(1, address.Length - 2);
            if ((!IPAddress.TryParse(address, out var ip) && Uri.CheckHostName(address) != UriHostNameType.Dns)
                || IPAddress.Any.Equals(ip) || IPAddress.IPv6Any.Equals(ip))
            {
                status = "Enter an IP address or hostname in the address field and the port separately.";
                return false;
            }

            directRequest = request;
            directHostReady = false;
            directAddress = address;
            directPort = number;
            directStarted = false;
            directDeadline = 0f;
            directRetryAt = 0f;
            showSteam = false;
            open = true;
            status = request == DirectRequest.Host
                ? $"Choose your character to start hosting on UDP port {directPort}."
                : $"Choose your character to connect to {DisplayEndpoint(directAddress, directPort)}.";
            return true;
        }

        private void UpdateDirectConnection(object client)
        {
            var server = DirectServer();
            if (server == null) return;
            var serverType = server.GetType();
            bool hosting = directRequest == DirectRequest.Host;
            bool connected = (bool)clientType.GetProperty("IsConnected", Instance).GetValue(client);
            if (!directStarted)
            {
                if (connected || (bool)clientType.GetProperty("IsRunning", Instance).GetValue(client)
                    || (bool)serverType.GetProperty("IsRunning", Instance).GetValue(server) || SteamReady && InSteamLobby())
                {
                    FinishDirectConnection("Leave the current co-op session before starting another one.");
                    return;
                }
                if (hosting && !(bool)serverType.GetMethod("StartHost", Instance).Invoke(server, new object[] { directPort }))
                {
                    FinishDirectConnection($"Could not listen on UDP port {directPort}. Try another port from the title menu.");
                    return;
                }
                directStarted = true;
                directDeadline = Time.unscaledTime + DirectConnectTimeout;
                ConnectDirect(client);
                return;
            }
            if (connected)
            {
                if (hosting)
                {
                    var ip = (string)serverType.GetMethod("GetLocalIpAddress", Instance).Invoke(server, null);
                    string address = string.IsNullOrEmpty(ip) ? "" : $" Local addresses: {ip}.";
                    FinishDirectConnection($"Direct game is ready on UDP port {directPort}.{address} Share the address your friend can reach.");
                    directHostReady = true;
                }
                else FinishDirectConnection($"Joined the direct game at {DisplayEndpoint(directAddress, directPort)}.");
                return;
            }
            if (Time.unscaledTime >= directDeadline)
            {
                clientType.GetMethod("Disconnect", Instance).Invoke(client, null);
                if (hosting) serverType.GetMethod("Disconnect", Instance).Invoke(server, null);
                FinishDirectConnection("Direct connection timed out. Check the host address and UDP port, then try again from the title menu.");
                return;
            }
            var peer = clientType.GetField("peer", Instance).GetValue(client);
            var state = peer?.GetType().GetProperty("ConnectionState", Instance)?.GetValue(peer)?.ToString();
            if (Time.unscaledTime >= directRetryAt && state != "Outgoing")
                ConnectDirect(client);
        }

        private static object DirectServer()
        {
            var type = clientType.Assembly.GetType("ErenshorCoop.Server.ServerConnectionManager", true);
            return type.GetField("Instance", Static).GetValue(null);
        }

        private void RefreshDirectHostStatus()
        {
            if (!directHostReady) return;
            var server = DirectServer();
            if (!IsTitleMenu && server != null
                && (bool)server.GetType().GetProperty("IsRunning", Instance).GetValue(server)) return;

            directHostReady = false;
            status = "Direct hosting stopped. Choose Host Direct Game to start again.";
        }

        private bool InSteamLobby() => (bool)lobbyType.GetField("isInLobby", Static).GetValue(null);
        private void ConnectDirect(object client)
        {
            directRetryAt = Time.unscaledTime + 2f;
            clientType.GetMethod("Connect", Instance).Invoke(client, new object[] { directAddress, directPort });
        }

        private void FinishDirectConnection(string message)
        {
            ClearDirectConnection(message);
            Notice(message);
        }

        private void ClearDirectConnection(string message)
        {
            directRequest = DirectRequest.None;
            directStarted = false;
            status = message;
        }

        private static string DisplayEndpoint(string address, int port) =>
            address != null && address.Contains(":") ? $"[{address}]:{port}" : $"{address}:{port}";
    }
}
