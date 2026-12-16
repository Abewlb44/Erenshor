#if KRAKENGARD_FIXTURE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class KrakengardFixture
    {
        private static Character balanceDruid;
        private static int incomingDepth, incomingDamage, incomingHits, largestHit;

        private static void BeforeGearBalanceHit(Character __instance, out int __state)
        {
            __state = __instance == balanceDruid && incomingDepth++ == 0 ? __instance.MyStats.CurrentHP : -1;
        }

        private static void AfterGearBalanceHit(Character __instance, int __state)
        {
            if (__instance != balanceDruid) return;
            incomingDepth--;
            if (__state < 0) return;
            int hit = __state - Math.Max(0, __instance.MyStats.CurrentHP);
            if (hit <= 0) return;
            incomingDamage += hit;
            incomingHits++;
            largestHit = Math.Max(largestHit, hit);
        }

        private static IEnumerable<object> VerifyGearBalance(Stats player, HeroicProgression heroic, Action<int> setTier, Action<string> log)
        {
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            bool raid = scene == "PlaneOfFernalla";
            string melee = raid ? "Planar Crawler" : "Molorai Militia Warrior";
            const string boss = "Overseer Orlok";
            var caster = player.Myself;
            var inventory = player.MyInv;
            var slotKind = AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType");
            var slots = inventory.EquipmentSlots.Where(slot => slot != null).Select(slot =>
                (Slot: slot, Item: slot.MyItem, Quality: slot.Quantity)).ToArray();
            var progressField = AccessTools.DeclaredField(heroic.Provider, "ArmorSlotProgression");
            var progress = (IDictionary)progressField.GetValue(null);
            var baseline = progress.Cast<DictionaryEntry>().ToArray();
            var create = AccessTools.DeclaredMethod(heroic.Provider, "GetOrCreateArmorSlotProgress");
            var tierField = AccessTools.DeclaredField(create.ReturnType, "HeroicTier");
            var levelField = AccessTools.DeclaredField(create.ReturnType, "Level");
            int priorTier = heroic.Difficulty, priorLevel = player.Level, priorHp = player.CurrentHP, priorMana = player.CurrentMana;
            Vector3 position = caster.transform.position;
            Quaternion rotation = caster.transform.rotation;
            bool originalInvulnerability = caster.Invulnerable;
            float speed = Time.timeScale;
            IDisposable benchmark = null;
            var monitor = new Harmony("atlas.fixture.tier10-gear-combat");
            var mobs = UnityEngine.Object.FindObjectsOfType<NPC>()
                .Where(npc => !npc.SummonedByPlayer && !npc.SimPlayer && npc.gameObject.scene.name == scene
                    && npc.GetComponent<Character>() is Character character && character.Alive)
                .ToArray();
            var paused = mobs.Where(npc => npc.enabled).ToArray();
            var attempted = new HashSet<NPC>();
            var bossSpawn = raid ? null : (SpawnPoint)AccessTools.Field(typeof(NPC), "MySpawnPoint")
                .GetValue(mobs.First(npc => npc.NPCName == boss));
            var spawnNative = AccessTools.Method(typeof(SpawnPoint), "SpawnNPC");
            try
            {
                setTier(10);
                foreach (var npc in paused) npc.enabled = false;
                foreach (var method in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                    monitor.Patch(AccessTools.Method(typeof(Character), method),
                        prefix: new HarmonyMethod(typeof(KrakengardFixture), nameof(BeforeGearBalanceHit)),
                        postfix: new HarmonyMethod(typeof(KrakengardFixture), nameof(AfterGearBalanceHit)));
                balanceDruid = caster;
                player.Level = 35;
                benchmark = FusionGameplay.KrakengardBenchmarkProfile(player, heroic, 10,
                    Path.Combine(Directory.GetParent(Application.dataPath).FullName, "tier10-gear-" + Guid.NewGuid().ToString("N")), log);
                var spellbook = caster.MySpells.KnownSpells;
                var catalog = SpellConstellations.CatalogForClass(player.CharacterClass).ToArray();
                var nuke = spellbook.FirstOrDefault(spell => spell && spell.SpellName == "Theft of Life")
                    ?? catalog.First(spell => spell.SpellName == "Magic Bolt");
                var poison = catalog.FirstOrDefault(spell => spell.SpellName == "Toxicity")
                    ?? catalog.First(spell => spell.SpellName == "Weak Poison");
                var heal = spellbook.FirstOrDefault(spell => spell && spell.SpellName == "Major Healing")
                    ?? catalog.First(spell => spell.SpellName == "Minor Healing");
                foreach (var spell in new[] { nuke, poison, heal })
                    if (!spellbook.Contains(spell)) spellbook.Add(spell);

                var gear = Enumerable.Range(0, 15).SelectMany(family =>
                    Enumerable.Range(0, 5).Select(entry => DungeonLoot.Drop(family, 10, entry)))
                    .Where(item => item && item.Classes.Contains(player.CharacterClass)).ToArray();
                var selected = new Dictionary<ItemIcon, Item>();
                var enchantedSlots = new Dictionary<ItemIcon, Item>();
                var used = new HashSet<Item>();
                foreach (var saved in slots)
                {
                    var slot = slotKind(saved.Slot);
                    if (slot is Item.SlotType.Aura or Item.SlotType.Charm) continue;
                    var item = gear.Where(piece => !used.Contains(piece) && (piece.RequiredSlot == slot
                        || slot == Item.SlotType.Primary && piece.RequiredSlot == Item.SlotType.PrimaryOrSecondary))
                        .OrderByDescending(piece => 4 * piece.WeaponDmg + piece.AC + piece.HP + piece.Mana + 2 * piece.Int)
                        .FirstOrDefault();
                    selected[saved.Slot] = item ?? inventory.Empty;
                    if (item != null) used.Add(item);
                }
                foreach (var choice in new[] {
                    (Type: Item.SlotType.Head, Kind: EquipmentEnchantments.Kind.Arcane),
                    (Type: Item.SlotType.Neck, Kind: EquipmentEnchantments.Kind.Reservoir),
                    (Type: Item.SlotType.Back, Kind: EquipmentEnchantments.Kind.Withering)
                })
                {
                    var slot = slots.FirstOrDefault(entry => slotKind(entry.Slot) == choice.Type).Slot;
                    var native = GameData.ItemDB.ItemDB.Where(piece => piece && piece.RequiredSlot == choice.Type
                        && piece.ItemLevel <= player.Level && piece.Classes.Contains(player.CharacterClass)
                        && EquipmentEnchantments.Eligible(piece) && EquipmentEnchantments.Options(piece).Contains(choice.Kind))
                        .OrderByDescending(piece => piece.HP + piece.Mana + piece.AC + 2 * piece.Int).FirstOrDefault();
                    if (slot == null || native == null) continue;
                    var enchanted = GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(native.Id, choice.Kind, 10,
                        EquipmentEnchantments.Primary.Intelligence, ""));
                    if (enchanted == null) continue;
                    selected[slot] = native;
                    enchantedSlots[slot] = enchanted;
                }
                int tiered = selected.Values.Count(DungeonLoot.IsDungeonGear);
                if (tiered < 7 || enchantedSlots.Count < 2)
                    throw new InvalidOperationException($"Only {tiered} Tier 10 items and {enchantedSlots.Count} legal enchants could be equipped.");
                log($"LOADOUT {tiered} T10 pieces and {enchantedSlots.Count} enchant-capable native pieces · spells {nuke.SpellName}, {poison.SpellName}, {heal.SpellName}.");
                log("GEAR " + string.Join(" | ", selected.Values.Where(item => item != inventory.Empty).Select(item => item.ItemName)));
                log("ENCHANTS " + string.Join(" | ", enchantedSlots.Values.Select(item => item.ItemName)));

                Time.timeScale = 6f;
                foreach (var trial in new[]
                {
                    (Name: "T10 gear only", Tier: 0, Enchants: false),
                    (Name: "T10 gear + enchants", Tier: 0, Enchants: true),
                    (Name: "T10 gear + enchants + T1/L5 slots", Tier: 1, Enchants: true),
                    (Name: "T10 gear + enchants + T10/L5 slots", Tier: 10, Enchants: true)
                }.Where(trial => !raid || trial.Tier == 10))
                {
                    progress.Clear();
                    foreach (var entry in selected)
                    {
                        entry.Key.MyItem = trial.Enchants && enchantedSlots.TryGetValue(entry.Key, out var item) ? item : entry.Value;
                        entry.Key.Quantity = 1;
                    }
                    if (trial.Tier > 0)
                    {
                        foreach (var slot in HeroicSlots.Layout)
                        {
                            var value = create.Invoke(null, new object[] { slot.Type, slot.Secondary });
                            tierField.SetValue(value, trial.Tier);
                            levelField.SetValue(value, 5);
                        }
                    }
                    HeroicSlots.ClearViews();
                    inventory.UpdatePlayerInventory();
                    player.CalcStats();
                    player.CurrentHP = player.CurrentMaxHP;
                    player.CurrentMana = player.GetCurrentMaxMana();
                    log($"SETUP {trial.Name} · HP {player.CurrentMaxHP:N0} · MP {player.GetCurrentMaxMana():N0} · AC {player.GetCurrentAC():N0} · INT {player.GetCurrentInt():N0} · weapon {inventory.MHDmg:N0} · slot {HeroicSlots.Progress(Item.SlotType.Primary, false).Percent:0}%.");

                    foreach (var name in raid ? new[] { melee } : new[] { boss, melee })
                    {
                        if (name == boss && (!bossSpawn.SpawnedNPC || !bossSpawn.SpawnedNPC.GetComponent<Character>().Alive))
                        {
                            spawnNative.Invoke(bossSpawn, new object[] { true });
                            yield return null;
                        }
                        var npc = name == boss ? bossSpawn.SpawnedNPC.GetComponent<NPC>() : mobs.Where(candidate => candidate && candidate.NPCName == name && !attempted.Contains(candidate)
                                && candidate.GetComponent<Character>() is Character target && target.Alive
                                && target.MyStats.CurrentHP == target.MyStats.CurrentMaxHP)
                            .OrderBy(candidate => (candidate.transform.position - caster.transform.position).sqrMagnitude)
                            .FirstOrDefault(candidate => PartyStand(caster, candidate.transform.position, candidate.GetComponent<Character>(), 5f));
                        if (npc == null || !PartyStand(caster, npc.transform.position, npc.GetComponent<Character>(), 5f))
                        {
                            log($"NO APPROACH {name} for {trial.Name}.");
                            continue;
                        }
                        attempted.Add(npc);
                        var foe = npc.GetComponent<Character>();
                        player.CurrentHP = player.CurrentMaxHP;
                        player.CurrentMana = player.GetCurrentMaxMana();
                        caster.Invulnerable = false;
                        GameData.PlayerControl.Sitting = false;
                        player.Stunned = false;
                        npc.enabled = true;
                        npc.ForceAggroOn(caster);
                        npc.CurrentAggroTarget = caster;
                        GameData.PlayerControl.CurrentTarget = foe;
                        int enemyHp = foe.MyStats.CurrentHP, lowHp = player.CurrentHP, lowMana = player.CurrentMana, casts = 0;
                        incomingDepth = incomingDamage = incomingHits = largestHit = 0;
                        if (name == boss)
                        {
                            yield return new WaitForSeconds(8f);
                            log($"DEFENSE {trial.Name} | {incomingHits} hits for {incomingDamage:N0} over 8s | HP {100f * player.CurrentHP / player.CurrentMaxHP:F1}%.");
                            incomingDepth = incomingDamage = incomingHits = largestHit = 0;
                            lowHp = player.CurrentHP;
                        }
                        float start = Time.time, nextPoison = 0;
                        while (foe.Alive && caster.Alive && (Time.time - start) < (raid ? 90f : name == boss ? 120f : 24f)
                            && player.CurrentHP > player.CurrentMaxHP / 8)
                        {
                            GameData.PlayerControl.CurrentTarget = foe;
                            if (Vector3.Distance(caster.transform.position, foe.transform.position) > 12f)
                                PartyStand(caster, foe.transform.position, foe, 4f);
                            GameData.Autoattacking = true;
                            if (player.CurrentHP < player.CurrentMaxHP * .55f && caster.MySpells.StartSpell(heal, player)) casts++;
                            else if (FusionGameplay.KrakengardCast(8, 19) || FusionGameplay.KrakengardCast(8, 18)
                                || FusionGameplay.KrakengardCast(19, 18)) casts++;
                            else if (Time.time >= nextPoison && caster.MySpells.StartSpell(poison, foe.MyStats))
                            {
                                nextPoison = Time.time + 12f;
                                casts++;
                            }
                            else if (caster.MySpells.StartSpell(nuke, foe.MyStats)) casts++;
                            yield return new WaitForSeconds(.35f);
                            lowHp = Math.Min(lowHp, player.CurrentHP);
                            lowMana = Math.Min(lowMana, player.CurrentMana);
                        }
                        GameData.Autoattacking = false;
                        caster.MySpells.InterruptCast();
                        caster.Invulnerable = true;
                        npc.enabled = false;
                        float seconds = Time.time - start;
                        int dealt = enemyHp - Math.Max(0, foe.MyStats.CurrentHP);
                        string result = !foe.Alive ? "killed" : !caster.Alive ? "Druid died"
                            : lowHp <= player.CurrentMaxHP / 8 ? "stopped at low HP" : "timed out";
                        log($"FIGHT {trial.Name} | {name} Lv{foe.MyStats.Level} | {result} in {seconds:F1}s | {dealt:N0}/{enemyHp:N0} enemy HP removed | low HP {100f * lowHp / player.CurrentMaxHP:F1}% | low MP {100f * lowMana / player.GetCurrentMaxMana():F1}% | {incomingHits} incoming hits, {incomingDamage:N0} damage, max {largestHit:N0} | {casts} casts.");
                        if (!caster.Alive) throw new InvalidOperationException("The Druid died before the remaining controlled comparisons.");
                        if (name == melee && !raid) yield return new WaitForSeconds(70f);
                        else yield return new WaitForSeconds(3f);
                    }
                }
            }
            finally
            {
                Time.timeScale = speed;
                monitor.UnpatchSelf();
                balanceDruid = null;
                GameData.PlayerControl.CurrentTarget = null;
                GameData.Autoattacking = false;
                caster.transform.SetPositionAndRotation(position, rotation);
                caster.Invulnerable = originalInvulnerability;
                foreach (var npc in paused) if (npc != null) npc.enabled = true;
                foreach (var entry in slots) { entry.Slot.MyItem = entry.Item; entry.Slot.Quantity = entry.Quality; }
                progress.Clear();
                foreach (var entry in baseline) progress.Add(entry.Key, entry.Value);
                player.Level = priorLevel;
                benchmark?.Dispose();
                HeroicSlots.ClearViews();
                inventory.UpdatePlayerInventory();
                player.CurrentHP = Math.Min(priorHp, player.CurrentMaxHP);
                player.CurrentMana = Math.Min(priorMana, player.GetCurrentMaxMana());
                if (heroic.Difficulty != priorTier) heroic.ChangeTier(player, priorTier);
            }
        }
    }
}
#endif
