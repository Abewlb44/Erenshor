using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Trading between co-op players. ErenshorCoop has no trade, but it delivers whispers to one named player, so trade
    // messages ride on whispers carrying a marker; the receiving side swallows them before they reach chat.
    //
    // Protocol (one trade at a time): REQ -> OPEN (or NO), then each side sends OFFER with a revision whenever its offer
    // changes. Accept sends READY naming both revisions; any change clears both READYs. When both are READY for the
    // same revisions, each side checks it still holds its items and has room, then sends COMMIT. Items move only after
    // a side has sent its COMMIT and received the partner's, so a refusal or cancel before then changes nothing.
    internal static class CoopTrade
    {
        private const string Marker = "[[ar-trade]]";
        private const string ZoneMarker = "[[ar-zone]]";
        private const float CommitTimeout = 15f;
        private const int MaxEntries = 12;

        private enum Stage { None, Requested, Incoming, Open, Committed }

        private sealed class Entry
        {
            internal ItemIcon Slot;     // local offers only
            internal Item Item;
            internal string Id;
            internal int Amount;        // stack count, or quality for gear
        }

        // Networking, resolved from ErenshorCoop by reflection.
        private static bool resolved;
        private static MethodInfo createPacket;
        private static object playerMessageType, whisperType;
        private static FieldInfo messageField, messageTypeField, targetField, entityNameField, clientInstance, localIdField;
        private static readonly List<(string Target, string Text)> outbox = new List<(string, string)>();

        // Trade state.
        private static Stage stage;
        private static string partner;
        private static int session;
        private static readonly List<Entry> mine = new List<Entry>();
        private static readonly List<Entry> theirs = new List<Entry>();
        private static int myGold, theirGold, myRevision, theirRevision;
        private static bool myReady, theirReady, sentCommit, gotCommit, theirOfferValid = true;
        private static float commitStarted;
        private static string status;
        private static Vector2 bagScroll, offerScroll;

        internal static void Install(Harmony harmony)
        {
            if (!Resolve()) return;
            var handle = createPacket.DeclaringType.Assembly.GetType("ErenshorCoop.Logging")
                ?.GetMethod("HandleMessage", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (handle != null)
                harmony.Patch(handle, prefix: new HarmonyMethod(typeof(CoopTrade), nameof(InterceptWhisper)) { priority = Priority.First });
        }

        private static bool Resolve()
        {
            if (resolved) return createPacket != null;
            var client = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ErenshorCoop.Client.ClientConnectionManager"))
                .FirstOrDefault(type => type != null);
            if (client == null) return false;
            resolved = true;
            var assembly = client.Assembly;
            var manager = assembly.GetType("ErenshorCoop.Shared.PacketManager");
            var packet = assembly.GetType("ErenshorCoop.Shared.Packets.PlayerMessagePacket");
            var packetType = assembly.GetType("ErenshorCoop.Shared.PacketType");
            var messageType = assembly.GetType("ErenshorCoop.Shared.MessageType");
            var entity = assembly.GetType("ErenshorCoop.Shared.Entity");
            if (manager == null || packet == null || packetType == null || messageType == null || entity == null) return false;
            createPacket = manager.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .FirstOrDefault(method => method.Name == "GetOrCreatePacket" && method.IsGenericMethodDefinition
                    && method.GetParameters().Length == 3)?.MakeGenericMethod(packet);
            playerMessageType = Enum.Parse(packetType, "PLAYER_MESSAGE");
            whisperType = Enum.Parse(messageType, "WHISPER");
            messageField = AccessTools.Field(packet, "message");
            messageTypeField = AccessTools.Field(packet, "messageType");
            targetField = AccessTools.Field(packet, "target");
            entityNameField = AccessTools.Field(entity, "entityName");
            clientInstance = AccessTools.Field(client, "Instance");
            localIdField = AccessTools.Field(client, "LocalPlayerID");
            if (messageField == null || messageTypeField == null || targetField == null || entityNameField == null) createPacket = null;
            return createPacket != null;
        }

        internal static bool Busy => stage != Stage.None;
        internal static string Partner => partner;

        // --- Messages ---------------------------------------------------------------------------------------------

        // Zone-clear progress shares this hidden whisper channel.
        internal static bool SendZone(string target, params object[] parts)
        {
            if (!Resolve()) return false;
            outbox.Add((target, ZoneMarker + string.Join("|", parts.Select(part => Convert.ToString(part, CultureInfo.InvariantCulture)))));
            return true;
        }

        private static void Send(string target, params object[] parts) =>
            outbox.Add((target, Marker + string.Join("|", parts.Select(part => Convert.ToString(part, CultureInfo.InvariantCulture)))));

        // ErenshorCoop reuses one pending message packet per frame, so send at most one per frame.
        private static void Flush()
        {
            if (outbox.Count == 0 || !CoopInvites.Running || createPacket == null) return;
            var (target, text) = outbox[0];
            outbox.RemoveAt(0);
            try
            {
                var client = clientInstance.GetValue(null);
                short local = localIdField.GetValue(client) is short id ? id : (short)0;
                var packet = createPacket.Invoke(null, new[] { local, playerMessageType, (object)false });
                messageField.SetValue(packet, text);
                messageTypeField.SetValue(packet, whisperType);
                targetField.SetValue(packet, target);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Co-op trade message failed: " + (exception.InnerException ?? exception).Message);
            }
        }

        private static bool InterceptWhisper(object __0, object __1)
        {
            try
            {
                if (__1 == null || !(messageField?.GetValue(__1) is string text)) return true;
                bool zone = text.StartsWith(ZoneMarker, StringComparison.Ordinal);
                if (!zone && !text.StartsWith(Marker, StringComparison.Ordinal)) return true;
                if (!Equals(messageTypeField.GetValue(__1), whisperType)) return false;
                if (!Equals(targetField.GetValue(__1), GameData.CurrentCharacterSlot?.CharName)) return false;
                string from = __0 == null ? null : entityNameField.GetValue(__0) as string;
                if (string.IsNullOrEmpty(from)) return false;
                if (zone && text.Substring(ZoneMarker.Length).StartsWith("STORM|", StringComparison.Ordinal))
                    StormSpells.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("BOSS|", StringComparison.Ordinal))
                    TierBossMechanics.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("CHAMP|", StringComparison.Ordinal))
                    Champions.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (text.StartsWith(ZoneMarker + "VOWS|", StringComparison.Ordinal))
                    RaidVows.Receive(text.Substring(ZoneMarker.Length).Split('|'));
                else if (text.StartsWith(ZoneMarker + "BOON|", StringComparison.Ordinal))
                    BossBoons.Receive(text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("CURSE|", StringComparison.Ordinal))
                    EnemyCurses.Receive(text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("EVENT|", StringComparison.Ordinal))
                    ZoneEvents.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("WORLD|", StringComparison.Ordinal))
                    WorldBoss.Receive(text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("CONTRACT|", StringComparison.Ordinal))
                    DungeonContracts.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone && text.Substring(ZoneMarker.Length).StartsWith("RUN|", StringComparison.Ordinal))
                    DungeonRuns.Receive(from, text.Substring(ZoneMarker.Length).Split('|'));
                else if (zone) DungeonClear.ReceiveShared(from, text.Substring(ZoneMarker.Length).Split('|'));
                else Receive(from, text.Substring(Marker.Length).Split('|'));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Co-op trade message could not be read: " + exception.Message);
            }
            return false;
        }

        private static int Int(string[] parts, int index) =>
            index < parts.Length && int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : -1;

        private static void Receive(string from, string[] parts)
        {
            string kind = parts[0];
            int id = Int(parts, 1);
            if (kind == "REQ")
            {
                if (stage != Stage.None) { Send(from, "NO", id, "busy"); return; }
                Reset();
                stage = Stage.Incoming;
                partner = from;
                session = id;
                Say($"{from} wants to trade. Accept or decline in the trade window.");
                return;
            }
            if (from != partner || id != session || stage == Stage.None) return;
            switch (kind)
            {
                case "OPEN":
                    if (stage == Stage.Requested) { stage = Stage.Open; status = $"Trading with {partner}."; }
                    break;
                case "NO":
                    Close($"{partner} {(parts.Length > 2 && parts[2] == "busy" ? "is busy with another trade" : "declined the trade")}.");
                    break;
                case "CANCEL":
                    Close($"{partner} cancelled the trade{(parts.Length > 2 && parts[2].Length > 0 ? ": " + Uri.UnescapeDataString(parts[2]) : ".")}");
                    break;
                case "OFFER":
                    if (stage != Stage.Open) break;
                    theirRevision = Int(parts, 2);
                    theirGold = Math.Max(0, Int(parts, 3));
                    ReadOffer(parts.Length > 4 ? parts[4] : "");
                    myReady = theirReady = false;
                    break;
                case "READY":
                    if (stage == Stage.Open && Int(parts, 2) == theirRevision && Int(parts, 3) == myRevision) theirReady = true;
                    TryCommit();
                    break;
                case "COMMIT":
                    if (Int(parts, 2) == theirRevision && Int(parts, 3) == myRevision) gotCommit = true;
                    TryComplete();
                    break;
            }
        }

        private static void ReadOffer(string text)
        {
            theirs.Clear();
            theirOfferValid = true;
            foreach (var part in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = part.Split('~');
                string id = Uri.UnescapeDataString(fields[0]);
                int amount = fields.Length > 1 && int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 1;
                var item = GameData.ItemDB?.GetItemByID(id);
                if (item == null || item == GameData.PlayerInv?.Empty) theirOfferValid = false;
                theirs.Add(new Entry { Id = id, Item = item, Amount = Math.Max(1, amount) });
            }
        }

        // --- Actions ----------------------------------------------------------------------------------------------

        internal static void Request(string friend)
        {
            if (!Resolve()) { Say("Trading needs the co-op mod."); return; }
            if (stage != Stage.None) { Say($"You are already trading with {partner}."); return; }
            Reset();
            stage = Stage.Requested;
            partner = friend;
            session = UnityEngine.Random.Range(1, int.MaxValue);
            Send(friend, "REQ", session);
            status = $"Waiting for {friend} to accept…";
            Say($"Trade request sent to {friend}.");
        }

        private static void AcceptRequest()
        {
            stage = Stage.Open;
            Send(partner, "OPEN", session);
            status = $"Trading with {partner}.";
        }

        private static void Cancel(string reason = "")
        {
            if (stage != Stage.None && partner != null)
                Send(partner, stage == Stage.Incoming ? "NO" : "CANCEL", session, Uri.EscapeDataString(reason));
            Close("Trade cancelled.");
        }

        private static void Close(string message)
        {
            Say(message);
            Reset();
        }

        private static void Reset()
        {
            stage = Stage.None;
            partner = null;
            mine.Clear();
            theirs.Clear();
            myGold = theirGold = myRevision = theirRevision = 0;
            myReady = theirReady = sentCommit = gotCommit = false;
            theirOfferValid = true;
            status = null;
        }

        private static void OfferChanged()
        {
            myRevision++;
            myReady = theirReady = false;
            string items = string.Join(";", mine.Select(entry =>
                Uri.EscapeDataString(entry.Id) + "~" + entry.Amount.ToString(CultureInfo.InvariantCulture)));
            Send(partner, "OFFER", session, myRevision, myGold, items);
        }

        private static void Ready()
        {
            if (!theirOfferValid) { status = "Their offer has an item your game does not know."; return; }
            myReady = true;
            Send(partner, "READY", session, myRevision, theirRevision);
            TryCommit();
        }

        private static void TryCommit()
        {
            if (stage != Stage.Open || !myReady || !theirReady || sentCommit) return;
            if (!CanComplete(out string problem))
            {
                Send(partner, "CANCEL", session, Uri.EscapeDataString(problem));
                Close("Trade cancelled: " + problem);
                return;
            }
            sentCommit = true;
            stage = Stage.Committed;
            commitStarted = Time.unscaledTime;
            status = "Completing trade…";
            Send(partner, "COMMIT", session, myRevision, theirRevision);
            TryComplete();
        }

        private static bool CanComplete(out string problem)
        {
            problem = null;
            var inventory = GameData.PlayerInv;
            if (inventory == null) { problem = "inventory unavailable"; return false; }
            foreach (var entry in mine)
                if (!StillHeld(entry)) { problem = $"{entry.Item?.ItemName ?? "an item"} is no longer in your bags"; return false; }
            if (inventory.Gold < myGold) { problem = "you no longer have that much gold"; return false; }
            int free = inventory.StoredSlots.Count(slot => slot != null && !slot.TrashSlot && slot.MyItem == inventory.Empty);
            free += mine.Count(entry => !entry.Item.Stackable || entry.Amount >= entry.Slot.Quantity);
            int needed = theirs.Count(entry => !entry.Item.Stackable
                || !inventory.StoredSlots.Any(slot => slot != null && slot.MyItem == entry.Item));
            if (needed > free) { problem = "not enough free bag space"; return false; }
            return true;
        }

        private static bool StillHeld(Entry entry) => entry.Slot != null && entry.Slot.MyItem == entry.Item
            && (entry.Item.Stackable ? entry.Slot.Quantity >= entry.Amount : entry.Slot.Quantity == entry.Amount)
            && GameData.PlayerInv.StoredSlots.Contains(entry.Slot);

        private static void TryComplete()
        {
            if (!sentCommit || !gotCommit) return;
            var inventory = GameData.PlayerInv;
            foreach (var entry in mine)
            {
                if (entry.Item.Stackable && entry.Amount < entry.Slot.Quantity) entry.Slot.Quantity -= entry.Amount;
                else
                {
                    entry.Slot.MyItem = inventory.Empty;
                    entry.Slot.Quantity = 1;
                }
                entry.Slot.UpdateSlotImage();
            }
            foreach (var entry in theirs)
                if (!inventory.AddItemToInv(entry.Item, entry.Amount)) inventory.ForceItemToInv(entry.Item, entry.Amount);
            inventory.Gold += theirGold - myGold;
            inventory.UpdatePlayerInventory();
            EquipmentEnchantments.Invalidate();
            Close($"Trade with {partner} complete.");
        }

        internal static void Tick()
        {
            Flush();
            if (stage == Stage.None) return;
            if (!CoopInvites.Running) { Reset(); return; }
            if (stage == Stage.Committed && !gotCommit && Time.unscaledTime - commitStarted > CommitTimeout)
            {
                // Nothing has moved yet: our items leave only once the partner's commit arrives.
                Send(partner, "CANCEL", session, "timed out");
                Close("Trade timed out. Nothing was exchanged.");
            }
            // Drop offered stacks that left the bags (sold, moved, equipped) so the offer stays truthful.
            if (stage == Stage.Open && mine.RemoveAll(entry => !StillHeld(entry)) > 0) OfferChanged();
        }

        private static void Say(string message)
        {
            status = message;
            UpdateSocialLog.LogAdd(message, "yellow");
        }

        // --- Window -----------------------------------------------------------------------------------------------

        private static Rect Window
        {
            get
            {
                float width = Mathf.Min(620, Screen.width - 24), height = Mathf.Min(430, Screen.height - 24);
                return new Rect((Screen.width - width) / 2f, (Screen.height - height) / 2f - 40f, width, height);
            }
        }

        internal static bool Covers(Vector2 mouse) => stage != Stage.None && Window.Contains(new Vector2(mouse.x, Screen.height - mouse.y));

        internal static void Draw(AtlasBoardSkin skin, AtlasUiTheme theme)
        {
            if (stage == Stage.None) return;
            var window = Window;
            skin.Panel(window);
            var inner = new Rect(window.x + 14, window.y + 8, window.width - 28, window.height - 16);
            GUILayout.BeginArea(inner);
            try
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Trade · {partner}", theme.RowName, GUILayout.ExpandWidth(true));
                if (GUILayout.Button(stage == Stage.Incoming ? "Decline" : "Cancel", theme.Tab, GUILayout.Width(70), GUILayout.Height(22)))
                {
                    Cancel();
                    return;
                }
                GUILayout.EndHorizontal();
                AtlasBoardSkin.Rule(0, 26, inner.width);
                GUILayout.Space(6);

                if (stage == Stage.Incoming)
                {
                    GUILayout.Label($"{partner} wants to trade with you.", theme.Column);
                    if (GUILayout.Button("Accept trade", theme.Action, GUILayout.Height(28))) AcceptRequest();
                    return;
                }
                if (stage == Stage.Requested)
                {
                    GUILayout.Label(status ?? "Waiting…", theme.Column);
                    return;
                }

                bool locked = stage == Stage.Committed;
                float column = (inner.width - 12) / 2f;
                GUILayout.BeginHorizontal();
                // Left: your offer and your bags.
                GUILayout.BeginVertical(GUILayout.Width(column));
                GUILayout.Label($"Your offer{(myReady ? " · accepted" : "")}", theme.Column);
                foreach (var entry in mine.ToList())
                    if (ItemRow(entry.Item, entry.Amount, locked ? null : "Remove", theme)) { mine.Remove(entry); OfferChanged(); }
                GoldRow(theme, locked);
                GUILayout.Label("Your bags (click to offer)", theme.Column);
                bagScroll = GUILayout.BeginScrollView(bagScroll, GUILayout.Height(Mathf.Max(80, inner.height - 210 - mine.Count * 30)));
                var inventory = GameData.PlayerInv;
                if (inventory != null)
                    foreach (var slot in inventory.StoredSlots)
                    {
                        if (slot == null || slot.TrashSlot || slot.MyItem == null || slot.MyItem == inventory.Empty
                            || slot == GameData.ItemOnCursor || mine.Any(entry => entry.Slot == slot)) continue;
                        bool tradable = !slot.MyItem.NoTradeNoDestroy && !string.IsNullOrEmpty(slot.MyItem.Id);
                        if (ItemRow(slot.MyItem, slot.Quantity, locked || !tradable || mine.Count >= MaxEntries ? null : "Offer", theme, !tradable))
                        {
                            mine.Add(new Entry { Slot = slot, Item = slot.MyItem, Id = slot.MyItem.Id, Amount = Math.Max(1, slot.Quantity) });
                            OfferChanged();
                        }
                    }
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
                GUILayout.Space(12);
                // Right: their offer.
                GUILayout.BeginVertical(GUILayout.Width(column));
                GUILayout.Label($"{partner}'s offer{(theirReady ? " · accepted" : "")}", theme.Column);
                offerScroll = GUILayout.BeginScrollView(offerScroll, GUILayout.Height(inner.height - 150));
                if (theirs.Count == 0 && theirGold == 0) GUILayout.Label("Nothing yet.", theme.Column);
                foreach (var entry in theirs) ItemRow(entry.Item, entry.Amount, null, theme, entry.Item == null, entry.Id);
                if (theirGold > 0) GUILayout.Label($"{theirGold:N0} gold", theme.ResourceAmount);
                GUILayout.EndScrollView();
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();

                GUILayout.FlexibleSpace();
                GUILayout.Label(status ?? "Both players accept to complete. Changing an offer clears both accepts.", theme.Status);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && !locked && !myReady && (mine.Count > 0 || myGold > 0 || theirs.Count > 0 || theirGold > 0);
                if (GUILayout.Button(myReady ? "Waiting for " + partner : "Accept", theme.Action, GUILayout.Height(28))) Ready();
                GUI.enabled = enabled;
            }
            finally { GUILayout.EndArea(); }
        }

        private static void GoldRow(AtlasUiTheme theme, bool locked)
        {
            var inventory = GameData.PlayerInv;
            int held = inventory?.Gold ?? 0;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Gold: {myGold:N0}", theme.ResourceAmount, GUILayout.Width(110));
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && !locked;
            foreach (int step in new[] { -1000, -100, 100, 1000 })
                if (GUILayout.Button((step > 0 ? "+" : "") + step, theme.Tab, GUILayout.Height(22)))
                {
                    int next = Mathf.Clamp(myGold + step, 0, held);
                    if (next != myGold) { myGold = next; OfferChanged(); }
                }
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();
        }

        // Returns true when the row's button was clicked.
        private static bool ItemRow(Item item, int amount, string action, AtlasUiTheme theme, bool dim = false, string fallbackId = null)
        {
            GUILayout.BeginHorizontal(GUILayout.Height(28));
            var iconRect = GUILayoutUtility.GetRect(24, 24, GUILayout.Width(24), GUILayout.Height(24));
            DrawSprite(iconRect, item?.ItemIcon);
            string name = item == null ? $"Unknown item ({fallbackId})" : item.ItemName;
            string count = item == null ? "" : item.Stackable ? (amount > 1 ? $" ×{amount}" : "") : amount > 1 ? $" {(EquipmentFusion.CanFuse(item) ? FusionProgress.Label(amount) : $"(quality {amount})")}" : "";
            var old = GUI.contentColor;
            if (dim) GUI.contentColor = new Color(1, 1, 1, .45f);
            GUILayout.Label(name + count, GUILayout.ExpandWidth(true), GUILayout.Height(24));
            GUI.contentColor = old;
            bool clicked = action != null && GUILayout.Button(action, theme.Tab, GUILayout.Width(62), GUILayout.Height(22));
            GUILayout.EndHorizontal();
            return clicked;
        }

        private static void DrawSprite(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null || Event.current.type != EventType.Repaint) return;
            var texture = sprite.texture;
            var area = sprite.textureRect;
            GUI.DrawTextureWithTexCoords(rect, texture,
                new Rect(area.x / texture.width, area.y / texture.height, area.width / texture.width, area.height / texture.height));
        }
    }
}
