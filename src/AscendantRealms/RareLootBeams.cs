using System;
using System.Collections.Generic;
using System.Linq;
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
            if (IsKeystoneScroll(item)) return 5;
            int rank = EquipmentFusion.CanFuse(item) ? Math.Max(0, EquipmentFusion.RankOf(quality)) : 0;
            return Math.Max(rank, DungeonLoot.Rarity(item));
        }

        // What this enemy rarely carries glows too: its own rare lists, and the game's rare finds from any enemy.
        internal static int LootBeamRarity(LootTable loot, Item item, int quality)
        {
            int rarity = LootBeamRarity(item, quality);
            if (rarity > 0 || item == null) return rarity;
            var game = GameData.GM;
            if (game != null)
            {
                if (item == game.Sivak || item == game.PlanarShard || item == game.Planar || item == game.CrystallizedBalance || item == game.InertDiamond
                    || game.WorldDropMolds != null && game.WorldDropMolds.Contains(item)) return 5;
                if (item == game.XPPot || GameData.Misc?.Masks != null && GameData.Misc.Masks.Contains(item) || GameData.Misc != null && item == GameData.Misc.MoloraiMask) return 3;
                if (game.Maps != null && game.Maps.Contains(item)) return 1;
            }
            bool From(List<Item> list) => list != null && list.Contains(item);
            if (loot == null || From(loot.CommonDrop) || From(loot.UncommonDrop) || From(loot.GuaranteeOneDrop)) return 0;
            return From(loot.UltraRareDrop) ? 5 : From(loot.LegendaryDrop) ? 3 : From(loot.RareDrop) && item.RequiredSlot != Item.SlotType.General ? 1 : 0;
        }

        // What a glow is for: a find that is rare for its tier. Ordinary tiered pieces keep the colour of their name but do not glow.
        internal static int GlowRarity(LootTable loot, Item item, int quality)
        {
            if (item == null) return 0;
            if (TrySpellExperienceScroll(item.Id, out int xp)) return xp < 2 ? 0 : SpellXpBeamRanks[xp];
            int rank = EquipmentFusion.CanFuse(item) ? Math.Max(0, EquipmentFusion.RankOf(quality)) : 0;
            if (rank < 3) rank = 0;
            if (DungeonLoot.IsDungeonGear(item)) return Math.Max(rank, DungeonLoot.Prize(item));
            int rarity = LootBeamRarity(loot, item, 1);
            return Math.Max(rank, rarity < 3 ? 0 : rarity);
        }

        // What stands over a corpse and is named on screen: only the few finds of a clear worth running to. Attuned, set and companion
        // pieces and the scrolls that drop on every clear keep their colours in the loot window instead.
        internal const int BeamRank = 5;
        internal static int BeamRarity(LootTable loot, Item item, int quality)
        {
            int rarity = GlowRarity(loot, item, quality);
            if (rarity == 0) return 0;
            if (TrySpellExperienceScroll(item.Id, out int xp)) return xp < 4 ? 0 : rarity;
            if (TryStatScroll(item.Id, out _) || IsKeystoneScroll(item)) return 0;
            // The materials any enemy may carry turn up about once a clear, and Planar Stones several times in a raid.
            if (GameData.GM != null && (item == GameData.GM.Sivak || item == GameData.GM.PlanarShard || item == GameData.GM.Planar)) return 0;
            int rank = EquipmentFusion.CanFuse(item) ? EquipmentFusion.RankOf(quality) : 0;
            if (rank >= BeamRank) return rarity;
            if (DungeonLoot.IsDungeonGear(item)) return DungeonLoot.Prize(item) >= GreatFind ? rarity : 0;
            return LootBeamRarity(loot, item, 1) >= 5 ? rarity : 0;
        }

        internal const int GreatFind = 7;
        private AudioClip findSound;
        // A great find is heard and named as it drops.
        private static void TellGreatFind(Dictionary<Item, int> drops)
        {
            var best = drops.OrderByDescending(pair => pair.Value).First();
            if (best.Value < GreatFind) return;
            string kind = DungeonLoot.IsTrophy(best.Key, out _, out _, out _) ? "Boss trophy" : RareLootBeam.NameFor(best.Value) + " find";
            LastFindForTest = best.Key;
            TierBossMechanics.Tell($"{kind}: {best.Key.ItemName}", RareLootBeam.ColorFor(best.Value));
            var game = active;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * .7f);
            if (game == null || GameData.PlayerAud == null || volume <= .001f) return;
            if (game.findSound == null)
            {
                var samples = new float[(int)(1.5 * SoundSampleRate)];
                for (int i = 0; i < samples.Length; i++)
                {
                    double time = (double)i / SoundSampleRate, fade = Math.Min(1, (1.5 - time) / .2);
                    samples[i] = (float)(fade * (Bell(time, 392) * .26 + Bell(time - .11, 523.25) * .26 + Bell(time - .22, 659.25) * .28 + Bell(time - .36, 1046.5) * .34));
                }
                game.findSound = AudioClip.Create("Great find", samples.Length, 1, SoundSampleRate, false);
                game.findSound.hideFlags = HideFlags.HideAndDontSave;
                game.findSound.SetData(samples, 0);
            }
            GameData.PlayerAud.PlayOneShot(game.findSound, volume);
        }
        internal static Item LastFindForTest;

        internal static bool OrdinaryEnemy(Character target) => IsCombatNpc(target);

        // Loot from other corpses joined this one: its glow covers those items too.
        internal static void RefreshLootBeam(LootTable loot, List<(Item Item, int Quality)> items)
        {
            foreach (var old in UnityEngine.Object.FindObjectsOfType<RareLootBeam>())
                if (old.Belongs(loot)) UnityEngine.Object.Destroy(old.gameObject);
            var prefab = GameData.GM?.SpecialLootBeam;
            var body = loot.GetComponent<Character>();
            var drops = new Dictionary<Item, int>();
            foreach (var (item, quality) in items)
            {
                int rarity = BeamRarity(loot, item, quality);
                if (rarity == 0) continue;
                drops.TryGetValue(item, out int previous);
                drops[item] = Math.Max(previous, rarity);
            }
            if (prefab == null || body == null || drops.Count == 0) return;
            var beam = UnityEngine.Object.Instantiate(prefab, body.transform.position, prefab.transform.rotation);
            beam.name = "Ascendant Realms rare loot";
            beam.AddComponent<RareLootBeam>().Initialize(drops, loot, body);
        }

        // The game marks a corpse special when it rolls its drops at spawn, but those drops are swapped later: its yellow beam
        // then stood over ordinary items. Every glow now comes from what the corpse really holds.
        private static void ShowRareLootBeam(LootTable loot, Character defeated)
        {
            if (loot != null && FusionTestSession.IsActive(GameData.PlayerStats)) loot.special = false;
            var player = GameData.PlayerStats;
            var prefab = GameData.GM?.SpecialLootBeam;
            if (prefab == null || !FusionTestSession.IsActive(player) || !IsCombatNpc(defeated)
                || !Friendly(defeated.LastHitBy, player.Myself) || loot.ActualDrops == null || loot.ActualDropsQual == null
                || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var drops = new Dictionary<Item, int>();
            for (int i = 0; i < loot.ActualDrops.Count; i++)
            {
                var item = loot.ActualDrops[i];
                int rarity = BeamRarity(loot, item, loot.ActualDropsQual[i]);
                if (rarity == 0) continue;
                drops.TryGetValue(item, out int previous);
                drops[item] = Math.Max(previous, rarity);
            }
            if (drops.Count == 0) return;
            var beam = UnityEngine.Object.Instantiate(prefab, defeated.transform.position, prefab.transform.rotation);
            beam.name = "Ascendant Realms rare loot";
            beam.AddComponent<RareLootBeam>().Initialize(drops, loot, defeated);
            TellGreatFind(drops);
        }
    }

    internal sealed class RareLootBeam : MonoBehaviour
    {
        // Six rarities, two ranks each: Uncommon +1/+2, Rare +3/+4, Epic +5/+6, Legendary +7/+8, Mythic +9/+10, Ascendant above.
        private static readonly (string Name, Color32 Color)[] Grades =
        {
            ("Common", new Color32(0, 0, 0, 0)),
            ("Uncommon", new Color32(81, 232, 103, 255)), ("Rare", new Color32(72, 152, 255, 255)),
            ("Epic", new Color32(199, 98, 255, 255)), ("Legendary", new Color32(255, 138, 40, 255)),
            ("Mythic", new Color32(255, 54, 73, 255)), ("Ascendant", new Color32(255, 214, 96, 255))
        };
        internal const int GradeCount = 6;
        internal static int GradeOf(int rarity) => rarity <= 0 ? 0 : Mathf.Min(GradeCount, (rarity + 1) / 2);
        internal static Color32 ColorFor(int rarity) => Grades[GradeOf(rarity)].Color;
        internal static string NameFor(int rarity) => Grades[GradeOf(rarity)].Name;
        internal static string HexFor(int rarity) => ColorUtility.ToHtmlStringRGB(ColorFor(rarity));
        private static readonly int Tint = Shader.PropertyToID("_TintColor");
        private static readonly HarmonyLib.AccessTools.FieldRef<LootWindow, LootTable> WindowSource =
            HarmonyLib.AccessTools.FieldRefAccess<LootWindow, LootTable>("parent");
        private Dictionary<Item, int> drops;
        private LootTable source;
        private Character defeated;
        private float expires, nextCheck;
        private int showing;
        private ParticleSystem[] particles;
        private float[] sizes;
        internal int Showing => showing;
        internal bool Belongs(LootTable loot) => source == loot;

        internal void Initialize(Dictionary<Item, int> eligible, LootTable loot, Character owner)
        {
            drops = eligible;
            source = loot;
            defeated = owner;
            expires = Time.time + 60f;
            particles = GetComponentsInChildren<ParticleSystem>(true);
            sizes = Array.ConvertAll(particles, particle => particle.main.startSizeMultiplier);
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
            for (int i = 0; i < particles.Length; i++)
            {
                var particle = particles[i];
                var settings = particle.main;
                // The rarer the drop, the bigger its glow.
                settings.startSizeMultiplier = sizes[i] * (.75f + .15f * GradeOf(rarity));
                settings.stopAction = ParticleSystemStopAction.None;
                particle.Stop(withChildren: false, ParticleSystemStopBehavior.StopEmittingAndClear);
                settings.startColor = (Color)ColorFor(rarity);
                settings.loop = true;
                particle.Play(withChildren: false);
            }
        }
    }
}
