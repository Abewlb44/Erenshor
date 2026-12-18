using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // One class master per class in a ring around the Stowaway wishing well. Each is a copy of a friendly dialog NPC
    // from the zone, turned into a vendor that sells its class's spell scrolls and skill books up to level 12 at the
    // normal price. Hailing a master opens the shop; other classes get a polite rejection, through the game's own
    // NPCDialogManager class gating. Masters are created locally on every visit and unload with the zone.
    internal static class ClassMasters
    {
        internal const string Zone = "Stowaway";
        internal const int MaxTeachLevel = 12;
        private const float RingRadius = 5.2f;
        private static bool installed;

        internal static void Install()
        {
            if (installed) return;
            installed = true;
            SceneManager.sceneLoaded += (scene, _) => Begin(scene);
            Begin(SceneManager.GetActiveScene());
        }

        private static void Begin(Scene scene)
        {
            if (!scene.IsValid() || scene.name != Zone) return;
            var host = new GameObject("Ascendant class masters");
            SceneManager.MoveGameObjectToScene(host, scene);
            host.AddComponent<Spawner>();
        }

        private sealed class Spawner : MonoBehaviour
        {
            private IEnumerator Start()
            {
                // Zone NPCs come in through spawn points shortly after the scene loads.
                for (float waited = 0f; waited < 20f; waited += .5f)
                {
                    if (GameData.ItemDB != null && GameData.ClassDB != null && FindWell() != null && FindTemplate() != null) break;
                    yield return new WaitForSeconds(.5f);
                }
                try { SpawnAll(transform); }
                catch (Exception exception) { Debug.LogError("[AscendantRealms] Could not place the class masters. " + exception); }
            }
        }

        private static Transform FindWell()
        {
            var well = GameObject.Find("WishingWell");
            if (well != null) return well.transform;
            return UnityEngine.Object.FindObjectsOfType<Transform>()
                .FirstOrDefault(candidate => candidate.name.StartsWith("WishingWell", StringComparison.OrdinalIgnoreCase));
        }

        private static NPCDialogManager FindTemplate()
        {
            var well = FindWell();
            Vector3 origin = well != null ? well.position : Vector3.zero;
            return UnityEngine.Object.FindObjectsOfType<NPCDialogManager>()
                .Where(dialog => dialog != null && dialog.isActiveAndEnabled && !Get<bool>(dialog, "isAuctionHouse") && !Get<bool>(dialog, "isBanker"))
                .Select(dialog => (Dialog: dialog, Npc: dialog.GetComponent<NPC>(), Character: dialog.GetComponent<Character>()))
                .Where(entry => entry.Npc != null && entry.Character != null && !entry.Npc.SimPlayer && entry.Character.Alive
                    && entry.Character != GameData.PlayerStats?.Myself && !entry.Dialog.name.EndsWith(" Master", StringComparison.Ordinal))
                .OrderByDescending(entry => entry.Dialog.GetComponent<VendorInventory>() != null)
                .ThenBy(entry => (entry.Dialog.transform.position - origin).sqrMagnitude)
                .Select(entry => entry.Dialog)
                .FirstOrDefault();
        }

        private static (Class Class, string Name, Func<Skill, int> SkillLevel)[] Classes()
        {
            var db = GameData.ClassDB;
            return new (Class, string, Func<Skill, int>)[]
            {
                (db.Paladin, "Paladin", skill => skill.PaladinRequiredLevel),
                (db.Arcanist, "Arcanist", skill => skill.ArcanistRequiredLevel),
                (db.Duelist, "Duelist", skill => skill.DuelistRequiredLevel),
                (db.Druid, "Druid", skill => skill.DruidRequiredLevel),
                (db.Stormcaller, "Stormcaller", skill => skill.StormcallerRequiredLevel),
                (db.Reaver, "Reaver", skill => skill.ReaverRequiredLevel),
                (db.Bard, "Bard", skill => skill.BardRequiredLevel)
            }.Where(entry => entry.Item1 != null).ToArray();
        }

        private static void SpawnAll(Transform holderParent)
        {
            var well = FindWell();
            var template = FindTemplate();
            if (well == null || template == null || GameData.ItemDB?.ItemDB == null)
            {
                Debug.LogWarning("[AscendantRealms] Class masters skipped: no wishing well or friendly NPC to copy in " + Zone + ".");
                return;
            }
            var classes = Classes();
            // The copies are made inside an inactive holder so the game's Awake/Start code only runs after they are set up.
            var holder = new GameObject("Ascendant class master staging");
            holder.SetActive(false);
            holder.transform.SetParent(holderParent, false);
            int placed = 0;
            for (int i = 0; i < classes.Length; i++)
            {
                var (cls, name, skillLevel) = classes[i];
                var stock = Stock(cls, skillLevel);
                if (stock.Count == 0) continue;
                float angle = (360f / classes.Length) * i;
                Vector3 direction = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                Vector3 position = Ground(well.position + direction * RingRadius, well.position);
                var copy = UnityEngine.Object.Instantiate(template.gameObject, position, Quaternion.LookRotation(direction, Vector3.up), holder.transform);
                Configure(copy, cls, name, stock);
                copy.transform.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(copy, holderParent.gameObject.scene);
                placed++;
            }
            UnityEngine.Object.Destroy(holder);
            Debug.Log($"[AscendantRealms] Placed {placed} class masters by the {Zone} wishing well (copied from {template.name}).");
        }

        private static Vector3 Ground(Vector3 wanted, Vector3 well)
        {
            if (NavMesh.SamplePosition(wanted, out var hit, 3f, NavMesh.AllAreas)) return hit.position;
            if (NavMesh.SamplePosition(Vector3.Lerp(well, wanted, .6f), out hit, 3f, NavMesh.AllAreas)) return hit.position;
            return wanted;
        }

        internal static List<Item> Stock(Class cls, Func<Skill, int> skillLevel)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var stock = new List<(Item Item, int Level)>();
            foreach (var item in GameData.ItemDB.ItemDB)
            {
                if (item == null || string.IsNullOrEmpty(item.Id) || item.AssignQuestOnRead != null) continue;
                if (item.TeachSpell is Spell spell)
                {
                    bool forClass = spell.UsedBy?.Contains(cls) == true || item.Classes?.Contains(cls) == true;
                    if (forClass && spell.RequiredLevel <= MaxTeachLevel && seen.Add("spell:" + spell.Id))
                        stock.Add((item, spell.RequiredLevel));
                }
                else if (item.TeachSkill is Skill skill)
                {
                    int level = skillLevel(skill);
                    if (level > 0 && level <= MaxTeachLevel && seen.Add("skill:" + skill.Id))
                        stock.Add((item, level));
                }
            }
            return stock.OrderBy(entry => entry.Level).ThenBy(entry => entry.Item.ItemName, StringComparer.OrdinalIgnoreCase)
                .Select(entry => entry.Item).ToList();
        }

        private static void Configure(GameObject copy, Class cls, string className, List<Item> stock)
        {
            string title = className + " Master";
            copy.name = title;

            // Drop anything another mod attached at runtime (co-op sync, effects) so the copy has no shared identity,
            // plus quest and dialog pieces that belonged to the original NPC.
            foreach (var component in copy.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component is Transform) continue;
                if (IsModComponent(component) || component is NPCDialog || component is QuestManager)
                    UnityEngine.Object.DestroyImmediate(component);
            }

            var npc = copy.GetComponent<NPC>();
            if (npc != null)
            {
                npc.NPCName = title;
                npc.GuildName = $"Trainer · spells and skills to level {MaxTeachLevel}";
                Set(npc, "wander", 0f);
                Get<List<Transform>>(npc, "PatrolPath")?.Clear();
                Set<Transform>(npc, "patrolPoint", null);
                Set<SpawnPoint>(npc, "MySpawnPoint", null);
                Set(npc, "questToAssign", false);
                Set<QuestManager>(npc, "MyQuests", null);
                npc.SpawnEmote = "";
                var marker = Get<GameObject>(npc, "QuestMarker");
                if (marker != null) marker.SetActive(false);
            }
            var character = copy.GetComponent<Character>();
            if (character != null)
            {
                character.Invulnerable = true;
                character.isVendor = true;
            }

            var vendor = copy.GetComponent<VendorInventory>() ?? copy.AddComponent<VendorInventory>();
            vendor.ItemsForSale = stock;
            vendor.QuestRewardsForSale?.Clear();
            vendor.VendorDesc = $"{className} spells and skills up to level {MaxTeachLevel}";

            var greeting = copy.AddComponent<NPCDialog>();
            greeting.Dialog = $"Well met. I train {className}s in every spell and skill up to level {MaxTeachLevel}. Have a look at what I carry.";
            greeting.KeywordToActivate = new List<string>();

            var dialog = copy.GetComponent<NPCDialogManager>();
            if (dialog != null)
            {
                dialog.SpecificClass = new List<Class> { cls };
                dialog.Rejection = $"I only train {className}s. Your own master waits here by the well.";
                Set(dialog, "Keywords", new List<string>());
            }
        }

        private static string managedFolder;

        // Components from DLLs outside the game's own Managed folder were added by mods (co-op sync and the like).
        private static bool IsModComponent(Component component)
        {
            var assembly = component.GetType().Assembly;
            if (assembly == typeof(NPC).Assembly || assembly == typeof(GameObject).Assembly) return false;
            managedFolder ??= System.IO.Path.GetDirectoryName(typeof(NPC).Assembly.Location) ?? "";
            string location;
            try { location = assembly.Location; }
            catch (NotSupportedException) { return true; }
            return string.IsNullOrEmpty(location) || managedFolder.Length == 0
                || !string.Equals(System.IO.Path.GetDirectoryName(location), managedFolder, StringComparison.OrdinalIgnoreCase);
        }

        private static T Get<T>(object owner, string field)
        {
            var info = HarmonyLib.AccessTools.Field(owner.GetType(), field);
            return info != null && info.GetValue(owner) is T value ? value : default;
        }

        private static void Set<T>(object owner, string field, T value)
        {
            var info = HarmonyLib.AccessTools.Field(owner.GetType(), field);
            if (info != null && (value == null ? !info.FieldType.IsValueType : info.FieldType.IsInstanceOfType(value)))
                info.SetValue(owner, value);
        }
    }
}
