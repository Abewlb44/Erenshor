using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static partial class DungeonLoot
    {
        // For the live test: how many pieces share an affix mix with another piece of their dungeon tier.
        internal static (int Pieces, int Clashes, int Promoted, int PromotedClashes, int LargestPool) CountSharedMixes()
        {
            int pieces = 0, clashes = 0, promoted = 0, promotedClashes = 0;
            var gear = GameData.ItemDB.ItemDB.Where(item => item != null && Gear(item)).Select(item => item.Id).Distinct().ToArray();
            foreach (var table in Tables)
                for (int tier = 1; tier <= table.Tiers.Length; tier++)
                {
                    var seen = new HashSet<string>();
                    string Mix(int family, int entry, string variant) => string.Join(",", AffixIndices(table, tier, family, entry, variant));
                    for (int family = 0; family < table.Families.Length; family++)
                    {
                        if (table.Families[family].Boss)
                        {
                            for (int entry = 0; entry < SignatureMoreEntry + (SignatureKinds - 1) * SignatureClasses.Length; entry++)
                                { pieces++; if (!seen.Add(Mix(family, entry, ""))) clashes++; }
                            continue;
                        }
                        for (int entry = 0; entry < TrashEntries; entry++)
                        {
                            pieces++;
                            if (!seen.Add(Mix(family, entry, ""))) clashes++;
                            if (tier == 1) continue;
                            pieces++;
                            if (!seen.Add(Mix(family, entry, "p"))) clashes++;
                        }
                    }
                    if (tier > 1) continue;
                    int trash = Array.FindIndex(table.Families, family => !family.Boss);
                    foreach (string id in gear)
                    {
                        promoted++;
                        string code = "n" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(id));
                        if (!seen.Add(Mix(trash, 0, code))) promotedClashes++;
                    }
                }
            int largest = Resources.FindObjectsOfTypeAll<LootTable>().Select(loot => { try { return Sources(loot).Length; } catch (Exception) { return 0; } })
                .DefaultIfEmpty(0).Max();
            return (pieces, clashes, promoted, promotedClashes, largest);
        }

        internal static IEnumerable<Item> AllPetPieces(int tier)
        {
            foreach (var table in Tables)
                for (int family = 0; family < table.Families.Length; family++)
                    if (table.Families[family].Boss) yield return Drop(table, family, tier, PetEntryOf(table, family, tier));
        }

        internal static (int Pets, int Signatures) RollBossExtras(string scene, int tier, int kills)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            int pets = 0, signatures = 0;
            for (int i = 0; i < kills; i++)
            {
                if (RollPetGear(table, SignatureFamily(table), tier, GameData.PlayerStats) != null) pets++;
                if (RollSignature(table, tier, GameData.PlayerStats) != null) signatures++;
            }
            return (pets, signatures);
        }
    }

    // pets=1 in the live test: every pet piece builds, the mixes are unique, and a real summoned pet gains health, damage,
    // speed, critical hits, leech and all five procs from worn pet gear, and loses them when it comes off.
    internal static class PetGearTest
    {
        // What the pet lost and to whom, should it die in the middle of the test.
        private static Character watched;
        private static readonly List<string> Lost = new List<string>();
        private static void BeforeLoss(Character __instance, out int __state) => __state = __instance != null && __instance == watched ? __instance.MyStats.CurrentHP : int.MinValue;
        private static void AfterLoss(Character __instance, int __state, Character __3, System.Reflection.MethodBase __originalMethod)
        {
            if (__state == int.MinValue || __instance.MyStats.CurrentHP >= __state) return;
            if (Lost.Count > 7) Lost.RemoveAt(0);
            Lost.Add($"{Time.time:0.00} {__originalMethod.Name} by {__3?.MyStats?.MyName} [{EnemyCurses.On(__3)}] {__state} -> {__instance.MyStats.CurrentHP}");
        }
        // Real enemies stand around the test pet, and hits far above its health are part of the test: it gets up instead of dying.
        private static bool OnDeath(Character __instance)
        {
            if (watched == null || __instance != watched) return true;
            Lost.Add($"{Time.time:0.00} would have died at {__instance.MyStats.CurrentHP} of {__instance.MyStats.CurrentMaxHP}");
            __instance.MyStats.CurrentHP = __instance.MyStats.CurrentMaxHP;
            return false;
        }

        internal static IEnumerable<object> Steps(Stats player, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = true;
            // Another level than the character's own, for this run only.
            int ownLevel = player.Level;
            if (int.TryParse(Environment.GetEnvironmentVariable("ASCENDANT_REALMS_TEST_LEVEL"), out int wantedLevel) && wantedLevel > 0) { player.Level = wantedLevel; player.CalcStats(); log($"  played at level {wantedLevel}"); }
            var mixes = DungeonLoot.CountSharedMixes();
            log($"Mixes: {mixes.Pieces} pieces, {mixes.Clashes} shared; promoted vanilla {mixes.Promoted}, {mixes.PromotedClashes} shared; largest enemy gear pool {mixes.LargestPool}");
            Check(mixes.Clashes == 0, $"no two generated pieces of a dungeon tier share a mix ({mixes.Clashes} of {mixes.Pieces})");
            Check(mixes.LargestPool <= DungeonLoot.TrashEntries, $"enemy gear pools fit the numbering ({mixes.LargestPool})");
            yield return null;

            Item.SlotType SlotOf(ItemIcon icon) => AccessTools.FieldRefAccess<ItemIcon, Item.SlotType>("ThisSlotType")(icon);
            var byTier = Enumerable.Range(1, 10).ToDictionary(tier => tier, tier => DungeonLoot.AllPetPieces(tier).ToArray());
            Check(byTier.Values.All(list => list.All(piece => piece != null && piece.Lore.Contains("Packmaster ·") && piece.Lore.Contains("Affixes ·"))),
                $"every boss has a pet piece at every tier ({byTier.Values.Sum(list => list.Length)})");
            foreach (var piece in byTier[8].Take(5)) log("  " + piece.ItemName + " | " + string.Join(" | ", piece.Lore.Split('\n').Skip(1)));
            foreach (int tier in new[] { 1, 5, 10 })
                log($"  Tier {tier} pet slots: " + string.Join(", ", byTier[tier].GroupBy(piece => piece.RequiredSlot).Select(group => $"{group.Key} {group.Count()}")));
            var rolls = DungeonLoot.RollBossExtras("Krakengard", 5, 2000);
            log($"  2000 boss kills without a pet: {rolls.Pets} pet pieces, {rolls.Signatures} signatures");

            var game = AccessTools.Field(typeof(FusionGameplay), "active").GetValue(null);
            var caster = player.Myself;
            AccessTools.Method(typeof(FusionGameplay), "CallGroveSummon").Invoke(game, new object[] { player, true, 0 });
            float until = Time.time + 3f;
            while (Time.time < until) yield return null;
            var pet = FusionGameplay.ActiveCompanion(caster);
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Select(npc => npc.GetComponent<Character>())
                .Where(c => c != null && c.Alive && c.MyNPC != null && !c.MyNPC.SimPlayer && !c.MyNPC.NeverAggro && !c.MyNPC.MiningNode
                    && !c.MyNPC.TreasureChest && c.Master == null && c.MyFaction != Character.Faction.Player)
                .OrderBy(c => Vector3.Distance(c.transform.position, caster.transform.position)).Take(2).ToArray();
            Check(pet != null && foes.Length == 2, $"a summoned pet and two enemies (pet {pet != null}, enemies {foes.Length})");
            if (pet == null || foes.Length < 2) yield break;
            void Bond(string when) => log($"  {when}: pet alive {pet != null && pet.Alive}, health {(pet != null ? pet.MyStats.CurrentHP : 0)}, mastered {pet != null && pet.Master == caster}, "
                + $"current {FusionGameplay.ActiveCompanion(caster) == pet}; enemies " + string.Join(", ", foes.Select(foe => $"{foe.MyStats.MyName} {Champions.TraitsOf(foe)}")));
            Bond("Start");
            var watch = new Harmony("ascendant.test.petwatch");
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                watch.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(PetGearTest), nameof(BeforeLoss)) { priority = Priority.First }, postfix: new HarmonyMethod(typeof(PetGearTest), nameof(AfterLoss)) { priority = Priority.Last });
            watch.Patch(AccessTools.DeclaredMethod(typeof(Character), "DoDeath", Type.EmptyTypes), prefix: new HarmonyMethod(typeof(PetGearTest), nameof(OnDeath)) { priority = Priority.First });
            watched = pet;
            Lost.Clear();

            void Place()
            {
                for (int i = 0; i < 2; i++)
                {
                    var agent = foes[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
                    var at = caster.transform.position + caster.transform.forward * 3f + caster.transform.right * (i * 1.5f);
                    if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else foes[i].transform.position = at;
                    foes[i].MyNPC.CurrentAggroTarget = caster;
                    foes[i].MyStats.CurrentHP = 5000000;
                }
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 2);
                pet.MyStats.CurrentHP = Math.Max(1, pet.MyStats.CurrentMaxHP / 2);
            }
            int Strike(Character from, Character to, int power = 100)
            {
                int before = to.MyStats.CurrentHP;
                // The game refuses hits by the player on a pet, so the enemy's are its own.
                to.DamageMe(power, to != pet, GameData.DamageType.Physical, from, false, false, 0);
                return before - to.MyStats.CurrentHP;
            }
            float Average(int hits)
            {
                long sum = 0; int landed = 0;
                for (int i = 0; i < hits; i++) { Place(); int dealt = Strike(pet, foes[0]); if (dealt > 0) { sum += dealt; landed++; } }
                return landed == 0 ? 0f : sum / (float)landed;
            }
            float Swing()
            {
                AccessTools.Method(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }).Invoke(pet.MyStats, new object[] { false, 1f });
                return (float)AccessTools.Field(typeof(Stats), "ActualMHAtkDelay").GetValue(pet.MyStats);
            }
            bool capped = (bool)AccessTools.Field(typeof(NPC), "NoDmgCap").GetValue(pet.MyNPC);
            int baseHealth = pet.MyStats.CurrentMaxHP;
            float baseHit = Average(150), baseSwing = Swing();

            // One pet piece per slot, at Tier 10, so that all five procs are worn.
            Bond("Before the gear");
            var inv = GameData.PlayerInv;
            var worn = new List<(ItemIcon Slot, Item Was)>();
            var need = new HashSet<string> { "Savage Bite", "Frenzy", "Pack Howl", "Raking Claws", "Ironhide" };
            foreach (var slot in inv.EquipmentSlots.Where(icon => icon != null && SlotOf(icon) != Item.SlotType.Primary && SlotOf(icon) != Item.SlotType.Secondary))
            {
                var fits = byTier[10].Where(piece => piece.RequiredSlot == SlotOf(slot)).ToArray();
                var pick = fits.FirstOrDefault(piece => need.Any(name => piece.ItemName.EndsWith(name))) ?? fits.FirstOrDefault();
                if (pick == null) continue;
                need.RemoveWhere(name => pick.ItemName.EndsWith(name));
                worn.Add((slot, slot.MyItem));
                slot.MyItem = pick;
                if (worn.Count == 11) break;
            }
            inv.UpdatePlayerInventory();
            EquipmentEnchantments.Invalidate();
            // The enemies beside the pet are real: keep it standing while the test waits.
            for (int i = 0; i < 5; i++) { pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP; yield return null; }
            log($"Worn: {DungeonLoot.PetPieces} pet pieces, missing procs: {string.Join(", ", need)}");
            Check(DungeonLoot.PetPieces >= 9, $"nine or more pet pieces can be worn at once ({DungeonLoot.PetPieces})");
            float health = DungeonLoot.PetBonus(DungeonLoot.PetStat.Health), haste = DungeonLoot.PetBonus(DungeonLoot.PetStat.Haste);
            log($"Bonuses: damage +{DungeonLoot.AttunedBonus(AtlasStat.CompanionDamage)}%, health +{health}%, speed +{haste:0.#}%, crit {DungeonLoot.PetBonus(DungeonLoot.PetStat.Critical):0.#}%, crit damage +{DungeonLoot.PetBonus(DungeonLoot.PetStat.CriticalDamage)}%, leech {DungeonLoot.PetBonus(DungeonLoot.PetStat.Leech):0.#}%");
            log("Proc chances: " + string.Join(", ", Enum.GetValues(typeof(DungeonLoot.PetProc)).Cast<DungeonLoot.PetProc>().Select(proc => $"{proc} {DungeonLoot.PetProcChance(proc):0.#}%")));
            Bond("In the gear");
            int gearHealth = pet.MyStats.CurrentMaxHP;
            float gearSwing = Swing();
            Check(gearHealth > baseHealth, $"pet health rises ({baseHealth} -> {gearHealth})");
            Check(baseSwing > 0f && gearSwing < baseSwing, $"the pet swings faster ({baseSwing:0.###} -> {gearSwing:0.###})");

            FusionGameplay.PetProcCooldownNow = 0f;
            Array.Clear(FusionGameplay.PetProcCounts, 0, 5);
            FusionGameplay.PetCriticals = 0;
            float gearHit = Average(400);
            Check(gearHit > baseHit * 1.3f, $"pet hits rise ({baseHit:0} -> {gearHit:0})");
            Check(DungeonLoot.PetBonus(DungeonLoot.PetStat.Critical) <= 0f || FusionGameplay.PetCriticals > 0, $"pets land critical hits ({FusionGameplay.PetCriticals}/400)");
            Bond("After its hits");
            Place();
            int petBefore = pet.MyStats.CurrentHP; bool leeched = false;
            for (int i = 0; i < 20 && !leeched; i++) { Strike(pet, foes[0]); leeched = pet.MyStats.CurrentHP > petBefore; }
            Check(DungeonLoot.PetBonus(DungeonLoot.PetStat.Leech) <= 0f || leeched, "pets heal from their damage");
            // Enemy hits on the pet, for Ironhide.
            // Its own ward soaks up hits for six seconds, and a soaked hit cannot trigger it, so keep hitting past that.
            until = Time.time + 15f;
            int struck = 0, felt = 0, hardest = 0;
            string died = "";
            float started = Time.time;
            while (Time.time < until && FusionGameplay.PetProcCounts[(int)DungeonLoot.PetProc.Ironhide] == 0)
            {
                for (int i = 0; i < 20; i++) { pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP; struck++; int took = Strike(foes[0], pet, 3000); if (took > 0) felt++; hardest = Math.Max(hardest, took); if (!pet.Alive && died == "") died = $"; it died to hit {struck}, which took {took}"; }
                // The hits far exceed its health, and the game would see it dead in the next frame.
                pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP;
                yield return null;
            }
            log($"  Enemy hits on the pet: {felt} of {struck} felt in {Time.time - started:0.0} s, the hardest took {hardest} of {pet.MyStats.CurrentMaxHP}{died}; ward {pet.MyStats.SpellShield}, invulnerable {pet.Invulnerable}, enemy alive {foes[0] != null && foes[0].Alive}, chance {DungeonLoot.PetProcChance(DungeonLoot.PetProc.Ironhide)}, cooldown {FusionGameplay.PetProcCooldownNow}");
            // Frenzy may have run out meanwhile.
            for (int i = 0; i < 100; i++) { Place(); Strike(pet, foes[0]); }
            log("Procs: " + string.Join(", ", Enum.GetValues(typeof(DungeonLoot.PetProc)).Cast<DungeonLoot.PetProc>().Select(proc => $"{proc} {FusionGameplay.PetProcCounts[(int)proc]}")));
            foreach (DungeonLoot.PetProc proc in Enum.GetValues(typeof(DungeonLoot.PetProc)))
                Check(DungeonLoot.PetProcChance(proc) > 0f && FusionGameplay.PetProcCounts[(int)proc] > 0, $"{proc} triggers ({FusionGameplay.PetProcCounts[(int)proc]} times)");
            Check(FusionGameplay.PetGearHaste(pet) >= haste + DungeonLoot.FrenzyHaste - .1f, $"Frenzy adds speed ({FusionGameplay.PetGearHaste(pet):0.#}%)");

            Bond("Before the extra strikes");
            if (!pet.Alive) foreach (string line in Lost) log("    " + line);
            // The extra strikes land a moment later, as damage of their own.
            FusionGameplay.PetStrikeDamage.Clear();
            for (int round = 0; round < 6; round++)
            {
                Place();
                for (int i = 0; i < 30; i++) Strike(pet, foes[0]);
                pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP;
                for (int i = 0; i < 100; i++) { pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP; Strike(foes[0], pet, 3000); }
                pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP;
                Place();
                until = Time.time + .4f;
                while (Time.time < until) { pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP; yield return null; }
            }
            log("Extra strikes: " + string.Join(", ", FusionGameplay.PetStrikeDamage.Select(pair => $"{pair.Key} {pair.Value}")));
            foreach (string name in new[] { "Savage Bite", "Raking Claws", "Ironhide" })
                Check(FusionGameplay.PetStrikeDamage.TryGetValue(name, out int extra) && extra > 0, $"{name} deals damage ({(FusionGameplay.PetStrikeDamage.TryGetValue(name, out int shown) ? shown : 0)})");
            FusionGameplay.PetProcCooldownNow = DungeonLoot.PetProcCooldown;
            Check((bool)AccessTools.Field(typeof(NPC), "NoDmgCap").GetValue(pet.MyNPC) == capped, "the pet's own damage limit setting is put back");

            // The hits above also trained the pet, so compare with the gear off, on and off again without a hit between.
            var outfit = worn.Select(entry => (entry.Slot, On: entry.Slot.MyItem, Off: entry.Was)).ToArray();
            var readings = new List<int>();
            foreach (bool on in new[] { false, true, false })
            {
                foreach (var (slot, dressed, bare) in outfit) slot.MyItem = on ? dressed : bare;
                inv.UpdatePlayerInventory();
                EquipmentEnchantments.Invalidate();
                for (int i = 0; i < 5; i++) yield return null;
                readings.Add(pet.MyStats.CurrentMaxHP);
            }
            watched = null;
            watch.UnpatchSelf();
            player.Level = ownLevel;
            player.CalcStats();
            Check(readings[1] > readings[0] && readings[2] == readings[0] && DungeonLoot.PetPieces == 0,
                $"pet health follows the gear off, on and off ({string.Join(" -> ", readings)}; {baseHealth} before training)");
        }
    }
}