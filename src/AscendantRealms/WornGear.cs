using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // What each player on screen has in hand and on the chest: this player first, then the other co-op players.
    // The co-op mod already sends every item with its fusion rank, so nothing extra goes over the network.
    internal sealed class WornGear
    {
        internal ModularParts Body;
        internal Item Main, Off, Chest;
        internal int MainQuality, OffQuality, ChestQuality;
        internal bool Near;
        // A bow is the main weapon, but it is carried in the left hand.
        internal Transform MainHand => Main != null && Main.IsBow ? Body.WeaponL : Body.WeaponR;
        internal Transform OffHand => Main != null && Main.IsBow ? Body.WeaponR : Body.WeaponL;

        // Lights and sparks are only worth drawing on people close enough to see.
        private const float Sight = 45f;
        private static readonly AccessTools.FieldRef<ItemIcon, Item.SlotType> SlotOf = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
        private static readonly List<WornGear> None = new List<WornGear>();
        private static List<WornGear> all = None;
        private static ModularParts own;
        private static FieldInfo connection, players, remoteBody;
        private static bool searched;
        private static float nextRead;

        internal static List<WornGear> All()
        {
            if (GameData.InCharSelect || GameData.Zoning || GameData.PlayerStats?.MyInv?.EquipmentSlots == null) { own = null; nextRead = 0f; return all = None; }
            if (Time.unscaledTime < nextRead) return all;
            nextRead = Time.unscaledTime + .2f;
            var found = new List<WornGear>();
            var me = GameData.PlayerStats.transform;
            if (own == null || !own.gameObject.activeInHierarchy)
                own = me.GetComponentsInChildren<ModularParts>().FirstOrDefault(body => !body.isSimPlayer)
                    ?? UnityEngine.Object.FindObjectsOfType<ModularParts>().FirstOrDefault(body => !body.isSimPlayer && body.GetComponentInParent<SimPlayer>() == null);
            if (own != null)
            {
                var slots = GameData.PlayerStats.MyInv.EquipmentSlots;
                ItemIcon At(Item.SlotType type) => slots.FirstOrDefault(slot => slot != null && SlotOf(slot) == type);
                ItemIcon main = At(Item.SlotType.Primary), off = At(Item.SlotType.Secondary), chest = At(Item.SlotType.Chest);
                found.Add(new WornGear
                {
                    Body = own, Near = true, Main = main?.MyItem, MainQuality = main?.Quantity ?? 0,
                    Off = off?.MyItem, OffQuality = off?.Quantity ?? 0, Chest = chest?.MyItem, ChestQuality = chest?.Quantity ?? 0
                });
            }
            foreach (var other in Others())
            {
                // Not Inventory.Modulars: on a co-op player the game points that at this player's own body.
                var body = remoteBody?.GetValue(other) as ModularParts;
                var gear = other.GetComponent<SimPlayer>()?.MyEquipment;
                if (body == null || gear == null || body == own || !body.gameObject.activeInHierarchy) continue;
                SimInvSlot At(Item.SlotType type) => gear.FirstOrDefault(slot => slot != null && slot.ThisSlotType == type);
                SimInvSlot main = At(Item.SlotType.Primary), off = At(Item.SlotType.Secondary), chest = At(Item.SlotType.Chest);
                found.Add(new WornGear
                {
                    Body = body, Near = (other.transform.position - me.position).sqrMagnitude < Sight * Sight, Main = main?.MyItem, MainQuality = main?.Quant ?? 0,
                    Off = off?.MyItem, OffQuality = off?.Quant ?? 0, Chest = chest?.MyItem, ChestQuality = chest?.Quant ?? 0
                });
            }
            return all = found;
        }

        internal static Type CoopType(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType("ErenshorCoop." + name)).FirstOrDefault(type => type != null);

        private static IEnumerable<Component> Others()
        {
            if (!searched)
            {
                searched = true;
                var client = CoopType("Client.ClientConnectionManager");
                if (client != null) { connection = AccessTools.Field(client, "Instance"); players = AccessTools.Field(client, "Players"); remoteBody = AccessTools.Field(CoopType("NetworkedPlayer"), "mod"); }
            }
            if (!(connection?.GetValue(null) is MonoBehaviour manager) || manager == null || !(players?.GetValue(manager) is IDictionary known)) yield break;
            foreach (var value in known.Values)
                if (value is Component other && other != null) yield return other;
        }
    }
}
