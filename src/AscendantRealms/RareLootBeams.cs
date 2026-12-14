using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly int[] SpellXpBeamRanks = { 1, 2, 3, 5, 7, 9 };

        internal static int LootBeamRarity(Item item, int quality)
        {
            if (item == null) return 0;
            if (TrySpellExperienceScroll(item.Id, out int xp)) return SpellXpBeamRanks[xp];
            if (TryStatScroll(item.Id, out _)) return 6;
            int rank = EquipmentFusion.CanFuse(item) ? Math.Max(0, EquipmentFusion.RankOf(quality)) : 0;
            return Math.Max(rank, DungeonLoot.Rarity(item));
        }

        private static void ShowRareLootBeam(LootTable loot, Character defeated)
        {
            var player = GameData.PlayerStats;
            var prefab = GameData.GM?.SpecialLootBeam;
            if (prefab == null || !FusionTestSession.IsActive(player) || !IsCombatNpc(defeated)
                || !Friendly(defeated.LastHitBy, player.Myself) || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var drops = new Dictionary<Item, int>();
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                var item = loot.ActualDrops[i];
                int rarity = LootBeamRarity(item, loot.ActualDropsQual[i]);
                if (rarity == 0) continue;
                drops.TryGetValue(item, out int previous);
                drops[item] = Math.Max(previous, rarity);
            }
            if (drops.Count == 0) return;
            var beam = UnityEngine.Object.Instantiate(prefab, defeated.transform.position, prefab.transform.rotation);
            beam.name = "Ascendant Realms rare loot";
            beam.AddComponent<RareLootBeam>().Initialize(drops, loot, defeated);
        }
    }

    internal sealed class RareLootBeam : MonoBehaviour
    {
        private static readonly Color32[] Colors =
        {
            new Color32(0, 0, 0, 0),
            new Color32(81, 232, 103, 255), new Color32(53, 246, 202, 255), new Color32(72, 152, 255, 255),
            new Color32(123, 108, 255, 255), new Color32(199, 98, 255, 255), new Color32(255, 226, 103, 255),
            new Color32(255, 148, 48, 255), new Color32(255, 66, 153, 255), new Color32(255, 54, 53, 255),
            new Color32(251, 242, 255, 255), new Color32(255, 189, 53, 255)
        };
        internal static Color32 ColorFor(int rarity) => Colors[Mathf.Clamp(rarity, 0, Colors.Length - 1)];
        private static readonly int Tint = Shader.PropertyToID("_TintColor");
        private static readonly HarmonyLib.AccessTools.FieldRef<LootWindow, LootTable> WindowSource =
            HarmonyLib.AccessTools.FieldRefAccess<LootWindow, LootTable>("parent");
        private Dictionary<Item, int> drops;
        private LootTable source;
        private Character defeated;
        private float expires, nextCheck;
        private int showing;
        private ParticleSystem[] particles;

        internal void Initialize(Dictionary<Item, int> eligible, LootTable loot, Character owner)
        {
            drops = eligible;
            source = loot;
            defeated = owner;
            expires = Time.time + 60f;
            particles = GetComponentsInChildren<ParticleSystem>(true);
            var properties = new MaterialPropertyBlock();
            foreach (var renderer in GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (renderer.sharedMaterial == null || !renderer.sharedMaterial.HasProperty(Tint)) continue;
                renderer.GetPropertyBlock(properties);
                properties.SetColor(Tint, new Color(1f, 1f, 1f, renderer.sharedMaterial.GetColor(Tint).a));
                renderer.SetPropertyBlock(properties);
            }
            int rarity = 0;
            foreach (int candidate in drops.Values) rarity = Math.Max(rarity, candidate);
            Show(rarity);
        }

        private void Update()
        {
            if (Time.time >= expires || GameData.Zoning || source == null || defeated == null || defeated.Alive
                || !source.gameObject.activeInHierarchy) { Destroy(gameObject); return; }
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + .2f;
            int rarity = 0;
            var window = GameData.LootWindow;
            if (window != null && window.WindowParent.activeSelf && WindowSource(window) == source)
            {
                foreach (var slot in window.LootSlots)
                    if (slot != null && slot.MyItem != null && drops.TryGetValue(slot.MyItem, out int candidate))
                        rarity = Math.Max(rarity, candidate);
            }
            else if (source.ActualDrops != null)
                foreach (var item in source.ActualDrops)
                    if (item != null && drops.TryGetValue(item, out int candidate)) rarity = Math.Max(rarity, candidate);
            if (rarity == 0) { Destroy(gameObject); return; }
            if (rarity != showing) Show(rarity);
        }

        private void Show(int rarity)
        {
            showing = rarity;
            foreach (var particle in particles)
            {
                var settings = particle.main;
                settings.stopAction = ParticleSystemStopAction.None;
                particle.Stop(withChildren: false, ParticleSystemStopBehavior.StopEmittingAndClear);
                settings.startColor = (Color)ColorFor(rarity);
                settings.loop = true;
                particle.Play(withChildren: false);
            }
        }
    }
}
