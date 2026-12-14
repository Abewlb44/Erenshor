#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static Spell observedRelicProc;
        private static int observedRelicDamage;
        private static int observedRelicHealing;
        private static void BeforeRelicProc(Spell ___spell, Stats ___targ, out int __state) =>
            __state = ___spell == observedRelicProc && ___targ != null ? ___targ.CurrentHP : -1;
        private static void AfterRelicProc(Stats ___targ, int __state)
        {
            if (__state < 0 || ___targ == null) return;
            observedRelicDamage += Math.Max(0, __state - ___targ.CurrentHP);
        }
        private static void AfterRelicHeal(Spell __0, int __result)
        {
            if (__0 == observedRelicProc) observedRelicHealing += Math.Max(0, __result);
        }

        private static (Spell Spell, float Chance) KrakenEffect(Item item)
        {
            if (item.IsBow) return (item.BowEffect, item.BowProcChance);
            if (item.IsWand) return (item.WandEffect, item.WandProcChance);
            return (item.WeaponProcOnHit, item.WeaponProcChance);
        }

        private static string KrakenStatProfile(Item item)
        {
            var effect = KrakenEffect(item);
            return string.Join("|", item.RequiredSlot, item.WeaponDmg, item.WeaponDly, item.HP, item.Mana, item.AC,
                item.Str, item.End, item.Dex, item.Agi, item.Int, item.Wis, item.Cha, item.Res, item.MR, item.ER, item.PR, item.VR,
                item.HarmonyMod, item.DissonanceMod, item.WandRange, item.BowRange,
                effect.Spell?.MyDamageType, effect.Spell?.TargetDamage, effect.Spell?.TargetHealing, effect.Chance);
        }

        private static ulong KrakenIconHash(Sprite icon)
        {
            ulong hash = 14695981039346656037ul;
            foreach (var color in icon.texture.GetPixels32())
                hash = unchecked((hash ^ ((uint)color.r | (uint)color.g << 8 | (uint)color.b << 16 | (uint)color.a << 24))
                    * 1099511628211ul);
            return hash;
        }

        private static void VerifyKrakengardShowcase(Action<string> log)
        {
            var tiers = new[] { 1, 3, 6, 9 };
            const int size = 96;
            var showcase = new Texture2D(size * 8, size * 8, TextureFormat.RGBA32, false);
            var newShapes = new HashSet<Texture>();
            for (int style = 0; style < tiers.Length; style++)
            for (int basis = 0; basis < 16; basis++)
            {
                var profile = new KrakengardRelicProfile(1, tiers[style], 0, basis, true);
                var icon = KrakengardArt.Gear(profile);
                if (icon == null || !icon.name.StartsWith($"Krakengard artwork {style}/") || !newShapes.Add(icon.texture))
                    throw new InvalidOperationException("An equipment collection is missing its own artwork.");
                int x = style % 2 * 4 + basis % 4;
                int y = 7 - (style / 2 * 4 + basis / 4);
                showcase.SetPixels32(x * size, y * size, size, size, icon.texture.GetPixels32());
            }
            showcase.Apply(false);
            string directory = Directory.GetParent(Application.dataPath).FullName;
            File.WriteAllBytes(Path.Combine(directory, "Krakengard-gear-collections.png"), showcase.EncodeToPNG());
            UnityEngine.Object.Destroy(showcase);
            log("PASS All four art collections resolved 16 independently drawn archetypes.");
        }

        private static IEnumerable<object> VerifyKrakengardProc(Stats player, NPC[] enemies, Action<string> log)
        {
            var caster = player.Myself;
            caster.Invulnerable = true;
            var relic = DungeonLoot.Drop(0, 1, 0);
            var proc = relic?.WeaponProcOnHit;
            if (proc == null || proc.TargetDamage < 1 || relic.WeaponProcChance <= 0f || relic.WeaponProcChance > 7f)
                throw new InvalidOperationException("Orlok's saber has no bounded damage proc.");
            var target = enemies.Where(npc => npc && npc.NPCName == "Molorai Militia Warrior")
                .Select(npc => npc.GetComponent<Character>()).First(character => character != null && character.Alive
                    && character.isActiveAndEnabled && character.MyStats.CurrentHP > 0);
            if (!NavMesh.SamplePosition(target.transform.position + 2f * Vector3.forward, out var stand, 4f, NavMesh.AllAreas))
                throw new InvalidOperationException("Could not reach the proc target.");
            caster.transform.position = stand.position + .2f * Vector3.up;
            Physics.SyncTransforms();
            GameData.PlayerControl.CurrentTarget = target;
            var native = AccessTools.Method(typeof(CastSpell), "StartSpellFromProc",
                new[] { typeof(Spell), typeof(Stats), typeof(float), typeof(bool), typeof(float) });
            var monitor = new Harmony("atlas.fixture.krakengard-relic-proc");
            observedRelicDamage = 0;
            observedRelicProc = proc;
            monitor.Patch(AccessTools.Method(typeof(SpellVessel), "ResolveSpell"),
                prefix: new HarmonyMethod(typeof(KrakengardFixture), nameof(BeforeRelicProc)),
                postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterRelicProc)));
            monitor.Patch(AccessTools.Method(typeof(Stats), "HealMe",
                new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) }),
                postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterRelicHeal)));
            try
            {
                for (int attempt = 0; attempt < 4 && observedRelicDamage == 0; attempt++)
                {
                    if (!target.Alive) throw new InvalidOperationException("The native target died before the proc check finished.");
                    native.Invoke(caster.MySpells, new object[] { proc, target.MyStats, 1f, false, 1f });
                    yield return new WaitForSecondsRealtime(1.8f);
                }
                // Native target vulnerability and critical hits may modify the capped base input after the patch.
                if (observedRelicDamage <= 0 || observedRelicDamage > 3 * proc.TargetDamage)
                    throw new InvalidOperationException($"The generated saber proc landed outside its budget ({observedRelicDamage}, base {proc.TargetDamage}).");
                log($"PASS Native proc cast · {proc.SpellName} hit {target.MyNPC.NPCName} for {observedRelicDamage} actual damage (base {proc.TargetDamage}).");
                var bracer = DungeonLoot.Drop(1, 6, 0);
                var mend = bracer.WeaponProcOnHit;
                if (bracer.RequiredSlot != Item.SlotType.Bracer || mend == null || mend.TargetHealing <= 0 || bracer.WeaponProcChance <= 0f)
                    throw new InvalidOperationException("The Captain's bracer has no healing proc.");
                observedRelicProc = mend;
                observedRelicHealing = 0;
                GameData.PlayerControl.CurrentTarget = caster;
                for (int attempt = 0; attempt < 4 && observedRelicHealing == 0; attempt++)
                {
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP - 150);
                    native.Invoke(caster.MySpells, new object[] { mend, player, 1f, true, 1f });
                    var assigned = AccessTools.Field(typeof(SpellVessel), "spell");
                    var vessel = UnityEngine.Object.FindObjectsOfType<SpellVessel>()
                        .FirstOrDefault(candidate => assigned.GetValue(candidate) as Spell == mend);
                    if (vessel != null)
                    {
                        AccessTools.Method(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null);
                        UnityEngine.Object.Destroy(vessel.gameObject);
                    }
                    yield return new WaitForSecondsRealtime(1.8f);
                }
                // Native healing-received modifiers still apply after the proc's base heal is set.
                if (observedRelicHealing <= 0 || observedRelicHealing > 2 * mend.TargetHealing)
                    throw new InvalidOperationException($"The generated bracer proc healed outside its budget ({observedRelicHealing}, base {mend.TargetHealing}).");
                log($"PASS Native proc cast · {mend.SpellName} restored {observedRelicHealing} HP (base {mend.TargetHealing}).");
            }
            finally
            {
                monitor.UnpatchSelf();
                observedRelicProc = null;
            }
        }

        private static void VerifyKrakengardRarity(Action<string> log)
        {
            for (int tier = 1; tier <= 10; tier++)
            {
                var boss = DungeonLoot.Drop(0, tier, 0);
                var field = DungeonLoot.Drop(11, tier, 0);
                if (FusionGameplay.LootBeamRarity(field, 1) != tier || FusionGameplay.LootBeamRarity(boss, 1) != tier + 1)
                    throw new InvalidOperationException("The generated equipment does not expose the expected loot beam rank.");
                if (boss.ItemIcon == null || field.ItemIcon == null)
                    throw new InvalidOperationException("A Heroic gear icon failed to load.");
                if (RareLootBeam.ColorFor(tier).Equals(RareLootBeam.ColorFor(tier + 1)))
                    throw new InvalidOperationException("Two adjacent rarities have the same beam color.");
            }
            var firstProfile = new KrakengardRelicProfile(12, 1, 0, 0, false);
            var lastProfile = new KrakengardRelicProfile(0, 10, 0, 0, true);
            var first = KrakengardArt.Gear(firstProfile);
            var last = KrakengardArt.Gear(lastProfile);
            if (first == null || last == null || first == last || first.texture.GetPixels32().SequenceEqual(last.texture.GetPixels32())
                || KrakengardArt.Gear(lastProfile) != last)
                throw new InvalidOperationException("Icon appearance did not progress with rarity or reuse cached art.");
            log("PASS All ten chest/drop ranks and the final boss rank match the painted icon progression.");

            var preview = new Texture2D(96 * 5, 96 * 2, TextureFormat.RGBA32, false);
            for (int i = 0; i < 10; i++)
                preview.SetPixels32(i % 5 * 96, (1 - i / 5) * 96, 96, 96,
                    KrakengardArt.Gear(new KrakengardRelicProfile(0, i + 1, 0, 0, true)).texture.GetPixels32());
            preview.Apply(false);
            string directory = Directory.GetParent(Application.dataPath).FullName;
            File.WriteAllBytes(Path.Combine(directory, "Krakengard-icon-rarity.png"), preview.EncodeToPNG());
            UnityEngine.Object.Destroy(preview);

            var equipment = new Texture2D(96 * 4, 96 * 4, TextureFormat.RGBA32, false);
            for (int basis = 0; basis < 16; basis++)
            {
                var art = KrakengardArt.Gear(new KrakengardRelicProfile(basis % 15, 7 + basis % 4, 0, basis, basis < 7));
                if (art == null) throw new InvalidOperationException("Missing gear art for archetype " + basis);
                equipment.SetPixels32(basis % 4 * 96, (3 - basis / 4) * 96, 96, 96, art.texture.GetPixels32());
            }
            equipment.Apply(false);
            File.WriteAllBytes(Path.Combine(directory, "Krakengard-equipment.png"), equipment.EncodeToPNG());
            UnityEngine.Object.Destroy(equipment);
            log("PASS All sixteen weapon, armor, and accessory icons render with their rarity frames.");
        }

        private static IEnumerable<object> VerifyGearBeam(Character corpse, Action<string> log, bool tomb, bool bonepits = false)
        {
            var loot = corpse.GetComponent<LootTable>();
            var drops = loot.ActualDrops;
            var qualities = loot.ActualDropsQual;
            var field = bonepits ? DungeonLoot.DropBonepits(3, 10, 0)
                : tomb ? DungeonLoot.DropTomb(4, 10, 0) : DungeonLoot.Drop(11, 10, 0);
            var boss = bonepits ? DungeonLoot.DropBonepits(0, 10, 0)
                : tomb ? DungeonLoot.DropTomb(0, 10, 0) : DungeonLoot.Drop(0, 10, 0);
            var existing = UnityEngine.Object.FindObjectsOfType<RareLootBeam>();
            try
            {
                loot.ActualDrops = new List<Item> { field, boss };
                loot.ActualDropsQual = new List<int> { 1, 1 };
                AccessTools.Method(typeof(FusionGameplay), "ShowRareLootBeam").Invoke(null, new object[] { loot, corpse });
                var beam = UnityEngine.Object.FindObjectsOfType<RareLootBeam>().Except(existing).Single();
                var particles = beam.GetComponentInChildren<ParticleSystem>(true);
                bool Shows(int rank) => particles != null && ((Color32)particles.main.startColor.color).Equals(RareLootBeam.ColorFor(rank));
                if (!Shows(11)) throw new InvalidOperationException("The corpse beam did not adopt the rarest drop's gold.");
                loot.ActualDrops.RemoveAt(1);
                loot.ActualDropsQual.RemoveAt(1);
                yield return new WaitForSecondsRealtime(.35f);
                if (!Shows(10)) throw new InvalidOperationException("The beam did not change color after the rarest drop was removed.");
                loot.ActualDrops.Clear();
                loot.ActualDropsQual.Clear();
                yield return new WaitForSecondsRealtime(.35f);
                if (beam != null) throw new InvalidOperationException("The corpse beam persisted after the last gear drop was removed.");
                log("PASS A native corpse beam showed boss gold, switched to field white, and vanished once the last item was taken.");
            }
            finally
            {
                loot.ActualDrops = drops;
                loot.ActualDropsQual = qualities;
            }
        }

        private static void CaptureChestViews(Vector3 position, Character caster, string file)
        {
            for (int angle = 45; angle < 360; angle += 90)
                CaptureChestView(position, caster, file + "-" + angle, angle);
        }

        private static void CaptureChestView(Vector3 position, Character caster, string file, int angle)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("A rendered ErenTest client is required for the chest screenshots.");
            var source = Camera.main ?? Camera.allCameras
                .Where(candidate => !candidate.orthographic && candidate.targetTexture == null)
                .OrderByDescending(candidate => candidate.cullingMask == -1)
                .ThenBy(candidate => (candidate.transform.position - caster.transform.position).sqrMagnitude)
                .FirstOrDefault();
            var root = new GameObject("Clearance screenshot camera");
            var camera = root.AddComponent<Camera>();
            if (source != null) camera.CopyFrom(source);
            camera.enabled = false;
            Vector3 direction = Vector3.ProjectOnPlane(caster.transform.position - position, Vector3.up).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.back;
            direction = Quaternion.Euler(0, angle, 0) * direction;
            var target = position + Vector3.up * .6f;
            camera.transform.position = target + direction * 2.7f + Vector3.up * 1.8f;
            camera.transform.LookAt(target);
            camera.fieldOfView = 42f;
            camera.nearClipPlane = .08f;
            var surface = new RenderTexture(960, 600, 24);
            var pixels = new Texture2D(960, 600, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = surface;
                camera.Render();
                RenderTexture.active = surface;
                pixels.ReadPixels(new Rect(0, 0, 960, 600), 0, 0);
                pixels.Apply(false);
                string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, file + ".png");
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                surface.Release();
                UnityEngine.Object.Destroy(surface);
                UnityEngine.Object.Destroy(pixels);
                UnityEngine.Object.Destroy(root);
            }
        }
    }
}
#endif
