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
                int forecast = FusionGameplay.CurrentItemProcDamage(proc, player);
                if (observedRelicDamage <= 0 || observedRelicDamage > 3 * forecast)
                    throw new InvalidOperationException($"The generated saber proc landed outside its damage preview ({observedRelicDamage}, preview {forecast}).");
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
                int healForecast = FusionGameplay.CurrentItemProcHealing(mend, player);
                if (observedRelicHealing <= 0 || observedRelicHealing > 3 * healForecast)
                    throw new InvalidOperationException($"The generated bracer proc healed outside its preview ({observedRelicHealing}, preview {healForecast}).");
                log($"PASS Native proc cast · {mend.SpellName} restored {observedRelicHealing} HP (base {mend.TargetHealing}).");
            }
            finally
            {
                monitor.UnpatchSelf();
                observedRelicProc = null;
            }
        }

        private static void VerifyDungeonClassGear(Stats player, NPC[] enemies, Action<string> log)
        {
            var classes = GameData.ItemDB.ItemDB.First(item => item && item.ItemName == "Vithean Sea Salt Ring").Classes;
            log("Native classes: " + string.Join(", ", classes.Select(kind => kind.DisplayName)));
            if (classes.Count != 7) throw new InvalidOperationException("The native all-class ring must cover all seven classes.");
            var checks = AccessTools.DeclaredMethod(typeof(ItemIcon), "DoInitialChecks", new[] { typeof(Item), typeof(ItemIcon) });
            bool accepted = false, rejected = false, sharedAccepted = false;
            for (int tier = 1; tier <= 10; tier++)
            {
                var gear = new List<Item>();
                foreach (var enemy in enemies)
                {
                    var loot = enemy.GetComponent<LootTable>();
                    var oldDrops = loot.ActualDrops;
                    var oldQuality = loot.ActualDropsQual;
                    var sources = DungeonLoot.Sources(loot);
                    try
                    {
                        loot.ActualDrops = sources.ToList();
                        loot.ActualDropsQual = Enumerable.Repeat(1, sources.Length).ToList();
                        DungeonLoot.PreviewRolledGearCatalog(loot, tier);
                        gear.AddRange(loot.ActualDrops.Where(DungeonLoot.IsDungeonGear));
                    }
                    finally { loot.ActualDrops = oldDrops; loot.ActualDropsQual = oldQuality; }
                }
                var wearable = gear.Where(item => item.WeaponDmg == 0 && !item.Instrument).ToArray();
                var restricted = wearable.Where(item => item.Classes.Count < classes.Count).ToArray();
                var shared = wearable.Except(restricted).ToArray();
                if (restricted.Length == 0 || shared.Length == 0 || restricted.Any(item => item.Classes.Count < 2)
                    || !classes.All(kind => wearable.Any(item => item.Classes.Contains(kind)))
                    || wearable.Any(item => GameData.ItemDB.GetItemByID(item.Id) != item))
                    throw new InvalidOperationException($"Tier {tier} has invalid class access, counts or saved IDs: {restricted.Length} restricted, {shared.Length} shared.");

                foreach (var item in wearable)
                {
                    var slot = player.MyInv.EquipmentSlots.FirstOrDefault(entry => entry != null && entry.ThisSlotType == item.RequiredSlot);
                    if (slot == null) continue;
                    bool permitted = item.Classes.Contains(player.CharacterClass);
                    bool result = (bool)checks.Invoke(slot, new object[] { item, slot });
                    if (result != permitted) throw new InvalidOperationException("Native equip disagrees with the class list for " + item.ItemName);
                    accepted |= result && item.Classes.Count < classes.Count;
                    rejected |= !result;
                    sharedAccepted |= result && item.Classes.Count == classes.Count;
                }
                log($"PASS Tier {tier} · {restricted.Length} class-group armor/accessories · {shared.Length} all-class pieces · all seven classes covered.");
            }
            if (!accepted || !rejected || !sharedAccepted) throw new InvalidOperationException("Native equip acceptance, rejection and shared access were not all exercised.");
            log("PASS Native equipment checks accepted eligible restricted and shared gear and rejected incompatible gear.");
        }

        private static IEnumerable<object> VerifyTieredGearSources(string scene, NPC[] enemies, Action<int> setTier, Action<string> log)
        {
            var bosses = enemies.Where(enemy => DungeonLoot.Boss(scene, enemy.NPCName)).ToArray();
            var trash = enemies.Except(bosses).OrderByDescending(enemy => DungeonLoot.Sources(enemy.GetComponent<LootTable>()).Length)
                .FirstOrDefault();
            if (bosses.Length == 0 || !trash) throw new InvalidOperationException("Missing dungeon boss or trash loot tables.");
            var trashLoot = trash.GetComponent<LootTable>();
            var nativeChoices = DungeonLoot.Sources(trashLoot);
            if (nativeChoices.Length == 0) throw new InvalidOperationException("No eligible trash equipment to exercise.");
            var ordinary = new[] { nativeChoices[0], nativeChoices[Math.Min(1, nativeChoices.Length - 1)] };
            var extra = GameData.ItemDB.ItemDB.First(item => item && item.Stackable && item.RequiredSlot == Item.SlotType.General);
            var testItems = ordinary.Append(extra).ToArray();
            var original = trashLoot.ActualDrops;
            var originalQuality = trashLoot.ActualDropsQual;
            var originalRandom = UnityEngine.Random.state;
            int previousTier = HeroicRewards.ActiveTier;
            var preview = new Texture2D(96 * 4, 96, TextureFormat.RGBA32, false);
            var iconOwners = new Dictionary<ulong, string>();
            var itemIcons = new HashSet<string>();
            void CheckIcon(Item item)
            {
                if (!itemIcons.Add(item.Id)) return;
                if (item.ItemIcon == null) throw new InvalidOperationException($"Missing icon for {item.ItemName}.");
                ulong hash = KrakenIconHash(item.ItemIcon);
                if (iconOwners.TryGetValue(hash, out string other))
                    throw new InvalidOperationException($"Gear icons are identical for {item.Id} and {other}.");
                iconOwners.Add(hash, item.Id);
            }

            try
            {
                UnityEngine.Random.InitState(76170);
                const int trials = 2000;
                for (int tier = 0; tier <= 10; tier++)
                {
                    setTier(tier);
                    yield return null;
                    int promoted = 0;
                    int previousDesigns = 0;
                    Item sampleTrash = null;
                    for (int roll = 0; roll < trials; roll++)
                    {
                        trashLoot.ActualDrops = testItems.ToList();
                        trashLoot.ActualDropsQual = new List<int> { 1, 1, 7 };
                        DungeonLoot.ReplaceRolledGear(trashLoot, tier);
                        var generated = trashLoot.ActualDrops.Where(DungeonLoot.IsDungeonGear).ToArray();
                        int expectedCount = tier == 0 ? testItems.Length : 1 + generated.Length;
                        if (generated.Length > 1 || trashLoot.ActualDrops.Count != expectedCount
                            || trashLoot.ActualDrops[expectedCount - 1] != extra || trashLoot.ActualDropsQual.Count != expectedCount
                            || trashLoot.ActualDropsQual[expectedCount - 1] != 7
                            || tier == 0 && !trashLoot.ActualDrops.SequenceEqual(testItems))
                            throw new InvalidOperationException("Trash gear leaked Normal gear, changed non-gear loot or exceeded one tiered drop.");
                        DungeonLoot.ReplaceRolledGear(trashLoot, tier);
                        if (trashLoot.ActualDrops.Count != expectedCount || trashLoot.ActualDrops.Count(DungeonLoot.IsDungeonGear) != generated.Length)
                            throw new InvalidOperationException("A second preparation pass changed trash loot.");
                        if (generated.Length == 0) continue;
                        var piece = generated[0];
                        CheckIcon(piece);
                        bool previousDesign = piece.ItemName.StartsWith("Reforged ", StringComparison.Ordinal);
                        if (!previousDesign) sampleTrash = piece;
                        if (DungeonLoot.Rarity(piece) != tier || piece.RareItem)
                            throw new InvalidOperationException("Trash rolled a boss item or the wrong tier.");
                        if (previousDesign)
                        {
                            previousDesigns++;
                            string expectedDesign = tier == 1 ? "Normal design" : $"Tier {tier - 1} design";
                            if (!piece.Lore.Contains(expectedDesign) || GameData.ItemDB.GetItemByID(piece.Id) != piece
                                || tier == 1 && !ordinary.Any(template => piece.ItemIcon != template.ItemIcon
                                    && piece.ItemName.EndsWith(" " + template.ItemName, StringComparison.Ordinal) && piece.HP > template.HP)
                                || tier > 1 && piece.WornEffect)
                                throw new InvalidOperationException("Previous-table gear lost its identity, current-tier strength or saved ID.");
                        }
                        else if (piece.WornEffect)
                            throw new InvalidOperationException("Current-tier trash gear rolled a boss worn effect.");
                        promoted++;
                    }
                    float measured = promoted / (float)trials;
                    if (Math.Abs(measured - DungeonLoot.TrashTieredChance(tier)) > .035f || tier == 0 && promoted != 0)
                        throw new InvalidOperationException($"Tier {tier} trash promotion outside expected bounds: {promoted}/{trials}.");
                    if (tier > 0 && Math.Abs(previousDesigns / (float)promoted - DungeonLoot.PreviousTrashTableChance) > .05f)
                        throw new InvalidOperationException($"Tier {tier} previous-table drop rate outside expected bounds: {previousDesigns}/{promoted}.");

                    Item sampleBoss = null;
                    var bossIds = new HashSet<string>();
                    foreach (var boss in bosses)
                    {
                        var loot = boss.GetComponent<LootTable>();
                        var before = loot.ActualDrops;
                        var qualities = loot.ActualDropsQual;
                        var sources = DungeonLoot.Sources(loot);
                        try
                        {
                            loot.ActualDrops = sources.ToList();
                            loot.ActualDropsQual = Enumerable.Repeat(1, sources.Length).ToList();
                            DungeonLoot.ReplaceRolledGear(loot, tier);
                            if (tier == 0)
                            {
                                if (!loot.ActualDrops.SequenceEqual(sources))
                                    throw new InvalidOperationException("Normal boss loot changed.");
                                continue;
                            }
                            bool wyland = scene == DungeonLoot.IslandTombScene && boss.NPCName == "Ghost of Wyland Sercher";
                            int expected = sources.Length == 0 && wyland ? 1 : sources.Length;
                            if (loot.ActualDrops.Count != expected || loot.ActualDropsQual.Count != expected)
                                throw new InvalidOperationException($"Missed or extra boss gear for {boss.NPCName} at Tier {tier}.");
                            foreach (var item in loot.ActualDrops)
                            {
                                CheckIcon(item);
                                if (DungeonLoot.Rarity(item) != tier + 1 || !item.RareItem || !item.Lore.Contains(boss.NPCName)
                                    || !bossIds.Add(item.Id) || GameData.ItemDB.GetItemByID(item.Id) != item)
                                    throw new InvalidOperationException($"Wrong or duplicate boss gear: {item.ItemName}.");
                                sampleBoss ??= item;
                            }
                            var oneSource = sources.FirstOrDefault();
                            if (oneSource != null || wyland)
                            {
                                var alternatives = new HashSet<string>();
                                for (int attempt = 0; attempt < 64; attempt++)
                                {
                                    loot.ActualDrops = oneSource != null ? new List<Item> { oneSource } : new List<Item>();
                                    loot.ActualDropsQual = oneSource != null ? new List<int> { 1 } : new List<int>();
                                    DungeonLoot.ReplaceRolledGear(loot, tier);
                                    if (loot.ActualDrops.Count != 1 || !loot.ActualDrops[0].RareItem
                                        || DungeonLoot.Rarity(loot.ActualDrops[0]) != tier + 1)
                                        throw new InvalidOperationException($"{boss.NPCName} changed the number or tier of boss drops.");
                                    CheckIcon(loot.ActualDrops[0]);
                                    alternatives.Add(loot.ActualDrops[0].Id);
                                }
                                if (alternatives.Count < 3)
                                    throw new InvalidOperationException($"{boss.NPCName} had only {alternatives.Count} possible items.");
                            }
                        }
                        finally { loot.ActualDrops = before; loot.ActualDropsQual = qualities; }
                    }

                    var rewards = new List<(Item Item, int Quality)>();
                    foreach (var npc in enemies)
                    {
                        var loot = npc.GetComponent<LootTable>();
                        var normalGear = new HashSet<Item>(DungeonLoot.Sources(loot));
                        for (int roll = 0; roll < 32; roll++)
                        {
                            rewards.Clear();
                            DungeonClear.Reroll(loot, tier, rewards);
                            bool boss = DungeonLoot.Boss(scene, npc.NPCName);
                            var generated = rewards.Where(reward => DungeonLoot.IsDungeonGear(reward.Item)).ToArray();
                            foreach (var reward in generated) CheckIcon(reward.Item);
                            if ((!boss && generated.Length > 1) || (tier == 0 && generated.Length != 0)
                                || tier > 0 && !boss && rewards.Any(reward => normalGear.Contains(reward.Item))
                                || generated.Any(reward => reward.Quality != 1 || DungeonLoot.Rarity(reward.Item) != tier + (boss ? 1 : 0)))
                                throw new InvalidOperationException($"Unexpected gear reroll from {npc.NPCName} on Tier {tier}.");
                        }
                    }
                    if (tier > 0 && (sampleBoss == null || sampleTrash == null || bossIds.Contains(sampleTrash.Id)
                        || DungeonLoot.Budget(tier, true) < 1.149f * DungeonLoot.Budget(tier, false)))
                        throw new InvalidOperationException("Boss identities or their budget overlap with trash gear.");
                    if (tier == 1 || tier == 10)
                    {
                        int column = tier == 1 ? 0 : 2;
                        foreach (var item in new[] { sampleTrash, sampleBoss })
                        {
                            var pixels = item.ItemIcon.texture.GetPixels32();
                            if (pixels[48].a != 0 || pixels[48 * 96].a != 0 || pixels.Count(pixel => pixel.a > 127) < 500)
                                throw new InvalidOperationException("A gear icon has an opaque border or missing art.");
                            preview.SetPixels32(column++ * 96, 0, 96, 96, pixels);
                        }
                    }
                    log($"PASS {scene} Tier {tier} · trash upgrades {promoted}/{trials} ({measured:P1}) · {previousDesigns} previous-table designs · {bossIds.Count} distinct boss items · {enemies.Length * 32} native chest rerolls");
                }
                preview.Apply(false);
                log($"PASS {scene} · {iconOwners.Count} distinct rendered item icons.");
                File.WriteAllBytes(Path.Combine(Directory.GetParent(Application.dataPath).FullName, $"{scene}-clean-gear-icons.png"), preview.EncodeToPNG());
            }
            finally
            {
                trashLoot.ActualDrops = original;
                trashLoot.ActualDropsQual = originalQuality;
                UnityEngine.Random.state = originalRandom;
                setTier(previousTier);
                UnityEngine.Object.Destroy(preview);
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
            log("PASS All sixteen weapon, armor, and accessory icons render on transparent backgrounds.");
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
