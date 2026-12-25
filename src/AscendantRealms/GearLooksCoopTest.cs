using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        // looks=1, second half: a stand-in made by the co-op mod's own player code wears the gear, as another player would.
        internal static IEnumerable<object> CheckCoopLooks(Stats player, Action<string> log, Action<bool, string> check)
        {
            var hooks = WornGear.CoopType("GameHooks");
            var client = WornGear.CoopType("Client.ClientConnectionManager");
            var remote = WornGear.CoopType("NetworkedPlayer");
            check(hooks != null && client != null && remote != null, "the co-op mod is loaded");
            if (hooks == null || client == null || remote == null) yield break;
            var instanceField = AccessTools.Field(client, "Instance");
            var manager = instanceField.GetValue(null) as MonoBehaviour;
            GameObject made = null;
            if (manager == null)
            {
                // Not running outside a session: only its list of players is needed.
                made = new GameObject("coop list"); made.SetActive(false);
                manager = (MonoBehaviour)made.AddComponent(client);
                instanceField.SetValue(null, manager);
            }
            var playersField = AccessTools.Field(client, "Players");
            var had = playersField.GetValue(manager);
            var players = (IDictionary)Activator.CreateInstance(playersField.FieldType);
            playersField.SetValue(manager, players);

            string scene = player.gameObject.scene.name;
            var at = player.transform.position + player.transform.right * 2f;
            object Fill(Type type) => type == typeof(Vector3) ? at : type == typeof(Quaternion) ? player.transform.rotation : type == typeof(string) ? "Standin"
                : type == typeof(short) ? (short)7 : type.IsValueType ? Activator.CreateInstance(type) : null;
            var create = AccessTools.DeclaredMethod(hooks, "CreatePlayer");
            log("CreatePlayer(" + string.Join(", ", create.GetParameters().Select(found => found.ParameterType.Name + " " + found.Name)) + ") -> " + create.ReturnType.Name);
            var result = create.Invoke(null, create.GetParameters().Select(found => Fill(found.ParameterType)).ToArray());
            var other = (result as GameObject)?.GetComponent(remote) ?? result as Component ?? (UnityEngine.Object.FindObjectOfType(remote) as Component);
            check(other != null, "a co-op stand-in exists");
            if (other != null)
            {
                AccessTools.DeclaredMethod(remote, "_Init").Invoke(other, new object[] { at, player.transform.rotation, "Standin", UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, (short)7 });
                players[(short)7] = other;
                var sim = other.GetComponent<SimPlayer>();
                sim.MyStats.CharacterClass = GameData.ClassDB.Arcanist;
                check(GarbOf(other.GetComponentsInChildren<ModularParts>(true)[0]) == Garb.Robe, "an Arcanist who has only just appeared is dressed in robes, not like this player");

                Item Piece(int tier, int gear) => Enumerable.Range(0, Families.Length).SelectMany(family => Enumerable.Range(0, Families[family].Boss ? Bases.Length : 3).Select(entry => (family, entry)))
                    .Where(found => BaseIndex(Krakengard, found.family, tier, found.entry) == gear).Select(found => Drop(found.family, tier, found.entry)).First(item => item != null);
                var gearType = WornGear.CoopType("Shared.Packets.GearData");
                var lookType = WornGear.CoopType("Shared.Packets.LookData");
                void Wear(params (Item.SlotType Slot, string Id, int Quality)[] worn)
                {
                    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(gearType));
                    foreach (var (slot, id, quality) in worn)
                    {
                        object piece = Activator.CreateInstance(gearType);
                        AccessTools.Field(gearType, "slotType").SetValue(piece, slot); AccessTools.Field(gearType, "itemID").SetValue(piece, id); AccessTools.Field(gearType, "quality").SetValue(piece, quality);
                        list.Add(piece);
                    }
                    object look = Activator.CreateInstance(lookType);
                    AccessTools.Field(lookType, "isMale").SetValue(look, true); AccessTools.Field(lookType, "hairName").SetValue(look, "");
                    AccessTools.DeclaredMethod(remote, "UpdateLooks").Invoke(other, new[] { look, list });
                }
                IEnumerator Wait(float seconds) { for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until;) yield return null; }
                Item blade = Piece(10, TwoHandedBase), coat = Piece(10, 7), dull = Piece(1, TwoHandedBase);
                string empty = GameData.PlayerInv.Empty.Id;
                bool Has(ModularParts body, string name) => new[] { body.WeaponR, body.WeaponL }.Any(side => side.GetComponentsInChildren<Transform>(true).Any(found => found.name == name));
                ModularParts Body() => (ModularParts)AccessTools.Field(remote, "mod").GetValue(other);
                Transform Held(Item item) => Body().WeaponR.Cast<Transform>().FirstOrDefault(found => found.gameObject.activeInHierarchy && found.name == item.EquipmentToActivate + "(Clone)");
                var mine = UnityEngine.Object.FindObjectsOfType<ModularParts>().First(found => found.GetComponentInParent<SimPlayer>() == null);
                bool mineLit = Has(mine, "AscendantRealms Blade Energy");

                Wear((Item.SlotType.Primary, blade.Id, 1), (Item.SlotType.Chest, coat.Id, 1));
                for (var wait = Wait(1.5f); wait.MoveNext();) yield return null;
                var held = Held(blade);
                check(held != null, $"the stand-in holds {blade.ItemName} as {blade.EquipmentToActivate}");
                check(Has(Body(), "AscendantRealms Blade Energy"), "their blade is lit");
                check(Body().ShoulderR.GetComponentsInChildren<SkinnedMeshRenderer>().Any(found => (found.sharedMesh.hideFlags & HideFlags.HideAndDontSave) != 0), "their shoulder guards are widened");
                string robe = Cuts[(int)Garb.Robe][ThemeOf(Krakengard).Cut[(int)Garb.Robe]].Models[7][4];
                check(Body().Chest.Cast<Transform>().Any(found => found.gameObject.activeSelf && found.name == robe), $"an Arcanist stand-in wears the coat as {robe}");
                check(Has(mine, "AscendantRealms Blade Energy") == mineLit, "this player's own weapon is not affected");
                float grown = held == null ? 0f : held.localScale.x;

                var attuned = Enumerable.Range(0, Tables.Length).Select(index => EmpoweredSample(Tables[index].Scene, 10, out _, out _)).First(item => item != null && GlowOf(item) != null && item.RequiredSlot != Item.SlotType.Secondary);
                Wear((Item.SlotType.Primary, attuned.Id, 1));
                for (var wait = Wait(1.5f); wait.MoveNext();) yield return null;
                check(Has(Body(), "AscendantRealms Weapon Glow"), $"their attuned weapon glows ({attuned.ItemName})");
                check(held == null || held.localScale.x < grown, "the weapon they put away does not stay large");

                Wear((Item.SlotType.Primary, dull.Id, EquipmentFusion.AscendedQuality));
                for (var wait = Wait(1.5f); wait.MoveNext();) yield return null;
                check(Has(Body(), "AscendantRealms Blade Energy") && !Has(Body(), "AscendantRealms Weapon Glow"), "their fusion rank lights a Tier 1 blade");

                // Both hold the same blade: the copy is taken from an already enlarged one and must not grow twice.
                var slots = GameData.PlayerInv.EquipmentSlots;
                var slotType = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
                var hand = slots.First(slot => slot != null && slotType(slot) == Item.SlotType.Primary);
                var before = (hand.MyItem, hand.Quantity);
                hand.MyItem = blade; hand.Quantity = 1; mine.UpdatePlayerVisuals(slots);
                for (var wait = Wait(1.2f); wait.MoveNext();) yield return null;
                Wear((Item.SlotType.Primary, blade.Id, 1));
                for (var wait = Wait(1.2f); wait.MoveNext();) yield return null;
                var ownBlade = mine.WeaponR.Cast<Transform>().FirstOrDefault(found => found.gameObject.activeInHierarchy && found.name == blade.EquipmentToActivate);
                held = Held(blade);
                check(ownBlade != null && held != null && Mathf.Abs(ownBlade.localScale.x - held.localScale.x) < .001f && Mathf.Abs(held.localScale.x - grown) < .001f,
                    $"the same blade is the same size on both ({ownBlade?.localScale.x:0.000}, {held?.localScale.x:0.000}, alone {grown:0.000})");

                var bow = Piece(10, 2);
                hand.MyItem = bow; hand.Quantity = 1; mine.UpdatePlayerVisuals(slots);
                Wear((Item.SlotType.Primary, bow.Id, 1));
                for (var wait = Wait(1.5f); wait.MoveNext();) yield return null;
                bool LitBow(ModularParts body) => body.WeaponL.GetComponentsInChildren<Transform>(true).Any(found => found.name == "AscendantRealms Blade Energy")
                    && body.WeaponL.Cast<Transform>().Any(found => found.gameObject.activeInHierarchy && found.name.StartsWith(bow.EquipmentToActivate, StringComparison.Ordinal));
                check(LitBow(mine), $"this player's bow is lit ({bow.EquipmentToActivate})");
                check(LitBow(Body()), "their bow is lit");
                (hand.MyItem, hand.Quantity) = before; mine.UpdatePlayerVisuals(slots);
                Wear((Item.SlotType.Primary, dull.Id, EquipmentFusion.AscendedQuality));
                for (var wait = Wait(1f); wait.MoveNext();) yield return null;

                sim.transform.position = player.transform.position + Vector3.right * 90f;
                AccessTools.Field(remote, "pos").SetValue(other, sim.transform.position);
                for (var wait = Wait(1f); wait.MoveNext();) yield return null;
                check(!Has(Body(), "AscendantRealms Blade Energy"), "far away, the light is saved");
                AccessTools.Field(remote, "pos").SetValue(other, at);
                for (var wait = Wait(1f); wait.MoveNext();) yield return null;
                check(Has(Body(), "AscendantRealms Blade Energy"), "and it is back when they come near");
                Wear((Item.SlotType.Primary, dull.Id, 1));
                for (var wait = Wait(1.2f); wait.MoveNext();) yield return null;
                check(!Has(Body(), "AscendantRealms Blade Energy"), "a plain Tier 1 blade is not lit");

                players.Clear();
                UnityEngine.Object.Destroy(other.gameObject);
                for (var wait = Wait(1f); wait.MoveNext();) yield return null;
                check(WornGear.All().Count == 1, "nothing is left when they leave");
            }
            playersField.SetValue(manager, had);
            if (made != null) { instanceField.SetValue(null, null); UnityEngine.Object.Destroy(made); }
        }
    }
}
