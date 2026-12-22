using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Pet gear: every dungeon boss has one Packmaster piece per Heroic Tier. It strengthens the wearer's pets instead of the
    // wearer: pet damage, one other pet stat and one pet proc. The slot, stat and proc change with the boss, dungeon and
    // tier, so a whole outfit can be collected, and wearing 3, 6 or 9 pieces adds a set bonus. Pet stats can also appear,
    // smaller, among the affixes of any tiered piece.
    internal static partial class DungeonLoot
    {
        // Append only: saved item IDs and affix mixes use these positions.
        internal enum PetStat { Health, Haste, Critical, CriticalDamage, Leech }
        internal enum PetProc { SavageBite, Frenzy, PackHowl, RakingClaws, Ironhide }

        internal const int PetEntry = 320;
        internal const float PetDropChance = .12f, PetOwnerDropChance = .25f;
        private const int PetStatCount = 5, PetProcCount = 5;

        internal const int SavageBitePercent = 100, FrenzyHaste = 30, HowlPercent = 4, RakingClawsPercent = 60, IronhideReflect = 50, IronhideWard = 8;
        internal const float FrenzySeconds = 6f, PetProcCooldown = 1.5f;

        // Seventeen kinds, a prime, so stepping through them reaches every slot.
        private static readonly int[] PetBases =
            { 5, 6, 12, 7, 13, 19, 1, 8, 14, 20, 9, 15, 4, 10, ShieldBase, 11, 2 };

        internal static bool IsPetGear(int entry) => entry >= PetEntry && entry < PetEntry + PetStatCount * PetProcCount;
        internal static PetStat PetStatOf(int entry) => (PetStat)((entry - PetEntry) / PetProcCount);
        internal static PetProc PetProcOf(int entry) => (PetProc)((entry - PetEntry) % PetProcCount);

        private static int PetEntryOf(DungeonTable table, int family, int tier)
        {
            int dungeon = Array.IndexOf(Tables, table);
            return PetEntry + (dungeon + family + tier) % PetStatCount * PetProcCount + (dungeon + family * 2 + tier * 3) % PetProcCount;
        }

        private static int PetGearBase(DungeonTable table, int family, int tier) =>
            PetBases[(Array.IndexOf(Tables, table) * 7 + family * 3 + tier * 5) % PetBases.Length];

        internal static int PetDamageAmount(int tier) => Mathf.RoundToInt(3f + 1.2f * tier);
        internal static int PetProcAmount(int tier) => Mathf.RoundToInt(3f + .4f * tier);

        internal static int PetStatAmount(PetStat stat, int tier, float share = 1f) => Math.Max(1, Mathf.RoundToInt(share * (stat switch
        {
            PetStat.Health => 4f + 2f * tier,
            PetStat.Haste => 2f + .6f * tier,
            PetStat.Critical => 2f + .5f * tier,
            PetStat.CriticalDamage => 5f + 1.5f * tier,
            _ => 1f + .3f * tier
        })));

        internal static string PetStatText(PetStat stat, int amount) => stat switch
        {
            PetStat.Health => $"+{amount}% pet health",
            PetStat.Haste => $"+{amount}% pet attack and cast speed",
            PetStat.Critical => $"+{amount}% pet critical chance",
            PetStat.CriticalDamage => $"+{amount}% pet critical damage",
            _ => $"pets heal for {amount}% of the damage they deal"
        };

        private static string PetProcName(PetProc proc) => proc switch
        {
            PetProc.SavageBite => "Savage Bite",
            PetProc.Frenzy => "Frenzy",
            PetProc.PackHowl => "Pack Howl",
            PetProc.RakingClaws => "Raking Claws",
            _ => "Ironhide"
        };

        private static string PetProcText(PetProc proc, int chance) => $"{PetProcName(proc)} · {chance}% chance when your pet " + proc switch
        {
            PetProc.SavageBite => $"hits to bite again for {SavageBitePercent}% of the hit",
            PetProc.Frenzy => $"hits to attack and cast {FrenzyHaste}% faster for {FrenzySeconds:0}s",
            PetProc.PackHowl => $"hits to heal you and your pets for {HowlPercent}% of max health",
            PetProc.RakingClaws => $"hits to strike up to 2 other nearby enemies for {RakingClawsPercent}% of the hit",
            _ => $"is hit to reflect {IronhideReflect}% of the damage and ward the pet for {IronhideWard}% of its max health"
        };

        private static void ApplyPetGear(Item item, DungeonTable table, int family, int tier, int entry, int gear, Item template)
        {
            var stat = PetStatOf(entry);
            var proc = PetProcOf(entry);
            item.ItemName = $"{table.Tiers[tier - 1]} {table.Families[family].Title} {GearName(table, gear, template)} of {PetProcName(proc)}";
            item.name = item.ItemName;
            item.RareItem = true;
            // Any class can hold a pet through fusion or a charm; weapons keep the classes of their type.
            if (!IsAttackWeapon(gear) && templates.TryGetValue("Vithean Sea Salt Ring", out Item everyone))
                item.Classes = everyone.Classes.ToList();
            item.Lore += $"\nPackmaster · +{PetDamageAmount(tier)}% pet damage · {PetStatText(stat, PetStatAmount(stat, tier))}"
                + $"\n{PetProcText(proc, PetProcAmount(tier))}"
                + "\nPackmaster set · 3 pieces: +10% pet damage and health · 6: +25%, and +10% pet speed · 9: +45%, and +20% pet speed";
        }

        // The pet piece this boss kill drops, if any: more often for players who have a pet out.
        private static Item RollPetGear(DungeonTable table, int family, int tier, Stats player)
        {
            bool owner = FusionGameplay.ActiveCompanion(player?.Myself) != null;
            return UnityEngine.Random.value < (owner ? PetOwnerDropChance : PetDropChance)
                ? Drop(table, family, tier, PetEntryOf(table, family, tier)) : null;
        }

        internal static Item PetPiece(string scene, int bossNumber, int tier)
        {
            var table = Array.Find(Tables, candidate => candidate.Scene == scene);
            if (table == null || tier < 1 || tier > table.Tiers.Length) return null;
            var bosses = Enumerable.Range(0, table.Families.Length).Where(family => table.Families[family].Boss).ToArray();
            return Drop(table, bosses[bossNumber % bosses.Length], tier, PetEntryOf(table, bosses[bossNumber % bosses.Length], tier));
        }

        // What equipped gear gives the player's pets, refreshed with the affixes.
        private static readonly int[] PetStatTotals = new int[PetStatCount];
        private static readonly int[] PetProcTotals = new int[PetProcCount];
        internal static int PetPieces { get; private set; }

        private static void ClearPetTotals()
        {
            Array.Clear(PetStatTotals, 0, PetStatCount);
            Array.Clear(PetProcTotals, 0, PetProcCount);
            PetPieces = 0;
        }

        private static void AddPetPiece(int tier, int entry)
        {
            PetPieces++;
            AffixAtlasTotals[(int)AtlasStat.CompanionDamage] += PetDamageAmount(tier);
            PetStatTotals[(int)PetStatOf(entry)] += PetStatAmount(PetStatOf(entry), tier);
            PetProcTotals[(int)PetProcOf(entry)] += PetProcAmount(tier);
        }

        private static void AddPetSetBonus()
        {
            int power = PetPieces >= 9 ? 45 : PetPieces >= 6 ? 25 : PetPieces >= 3 ? 10 : 0;
            AffixAtlasTotals[(int)AtlasStat.CompanionDamage] += power;
            PetStatTotals[(int)PetStat.Health] += power;
            PetStatTotals[(int)PetStat.Haste] += PetPieces >= 9 ? 20 : PetPieces >= 6 ? 10 : 0;
        }

        internal static float PetBonus(PetStat stat)
        {
            RefreshAffixes();
            float total = PetStatTotals[(int)stat];
            return stat switch
            {
                PetStat.Haste => AtlasPassives.Taper(total, 50f, 30f),
                PetStat.Critical => AtlasPassives.Taper(total, 40f, 20f),
                PetStat.Leech => AtlasPassives.Taper(total, 12f, 8f),
                _ => total
            };
        }

        internal static float PetProcChance(PetProc proc)
        {
            RefreshAffixes();
            return AtlasPassives.Taper(PetProcTotals[(int)proc], 20f, 15f);
        }
    }

    internal sealed partial class FusionGameplay
    {
        private struct PetHit { internal bool Active, Uncapped, Critical; internal int Health; }

        private static bool petGearHit;
        private static int petGearHealth;
        private static readonly Dictionary<Character, float> petFrenzy = new Dictionary<Character, float>();
        private static readonly Dictionary<(Character Pet, DungeonLoot.PetProc Proc), float> petProcReady =
            new Dictionary<(Character, DungeonLoot.PetProc), float>();
        // Test hooks.
        internal static readonly int[] PetProcCounts = new int[5];
        internal static readonly Dictionary<string, int> PetStrikeDamage = new Dictionary<string, int>();
        internal static int PetCriticals;
        internal static float PetProcCooldownNow = DungeonLoot.PetProcCooldown;

        internal static void InstallPetGear(Harmony harmony)
        {
            foreach (string method in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), method),
                    prefix: new HarmonyMethod(typeof(PetGearHooks), nameof(PetGearHooks.BeforePetGearHit)) { priority = Priority.Low },
                    postfix: new HarmonyMethod(typeof(PetGearHooks), nameof(PetGearHooks.AfterPetGearHit)));
        }

        private static bool OwnPet(Character pet)
        {
            var player = GameData.PlayerStats;
            return pet != null && player != null && pet.Master == player.Myself && CurrentCompanion(pet, player.Myself);
        }

        // Extra attack and cast speed percent for one of the player's pets.
        internal static float PetGearHaste(Character pet)
        {
            if (!OwnPet(pet)) return 0f;
            return DungeonLoot.PetBonus(DungeonLoot.PetStat.Haste)
                + (petFrenzy.TryGetValue(pet, out float until) && until > Time.time ? DungeonLoot.FrenzyHaste : 0f);
        }

        // A class of its own: Harmony keeps one __state per class and method, and FusionGameplay's hooks on these methods already
        // use theirs for a health value.
        private static class PetGearHooks
        {
            internal static void BeforePetGearHit(Character __instance, ref int __0, Character __3, out PetHit __state)
            {
                __state = default;
                if (__0 <= 0 || __3 == null || __instance == null || __instance.MyStats == null) return;
                var owner = GameData.PlayerStats?.Myself;
                bool attacking = OwnPet(__3) && !Friendly(__instance, owner);
                if (!attacking && !(OwnPet(__instance) && !Friendly(__3, owner))) return;
                __state.Active = true;
                __state.Health = __instance.MyStats.CurrentHP;
                if (!attacking || petGearHit) return;
                float critical = DungeonLoot.PetBonus(DungeonLoot.PetStat.Critical);
                if (critical > 0f && UnityEngine.Random.value * 100f < critical)
                {
                    __0 = Mathf.RoundToInt(__0 * (1.5f + DungeonLoot.PetBonus(DungeonLoot.PetStat.CriticalDamage) / 100f));
                    __state.Critical = true;
                    PetCriticals++;
                }
                // The game limits a pet's hit to 15 per level, which would swallow a pet build's damage.
                if (DungeonLoot.PetPieces > 0 && __3.MyNPC != null && !NoDamageCap(__3.MyNPC))
                    __state.Uncapped = NoDamageCap(__3.MyNPC) = true;
            }

            internal static void AfterPetGearHit(Character __instance, Character __3, PetHit __state)
            {
                if (__state.Uncapped && __3 != null && __3.MyNPC != null) NoDamageCap(__3.MyNPC) = false;
                var game = active;
                var player = GameData.PlayerStats;
                if (!__state.Active || petGearHit || game == null || game.periodicHitDepth > 0 || game.periodicKeystoneHit || player == null) return;
                int dealt = __state.Health - Math.Max(0, __instance.MyStats.CurrentHP);
                if (dealt <= 0) return;
                if (OwnPet(__3)) game.PetGearStruck(player, __3, __instance, dealt, __state.Critical);
                else if (__instance.Alive) game.PetGearWasHit(player, __instance, __3, dealt);
            }
        }

        private static bool RollPetProc(Character pet, DungeonLoot.PetProc proc)
        {
            float chance = DungeonLoot.PetProcChance(proc);
            if (chance <= 0f || petProcReady.TryGetValue((pet, proc), out float ready) && ready > Time.time
                || UnityEngine.Random.value * 100f >= chance) return false;
            petProcReady[(pet, proc)] = Time.time + PetProcCooldownNow;
            PetProcCounts[(int)proc]++;
            return true;
        }

        private void PetGearStruck(Stats player, Character pet, Character enemy, int dealt, bool critical)
        {
            if (critical) ReportSpellResult(pet.MyStats.MyName, $"lands a critical hit for {dealt}.", "yellow", damage: true);
            float leech = DungeonLoot.PetBonus(DungeonLoot.PetStat.Leech);
            if (leech > 0f && pet.MyStats.CurrentHP < pet.MyStats.CurrentMaxHP)
                pet.MyStats.CurrentHP = Math.Min(pet.MyStats.CurrentMaxHP, pet.MyStats.CurrentHP + Mathf.Max(1, Mathf.RoundToInt(dealt * leech / 100f)));
            if (RollPetProc(pet, DungeonLoot.PetProc.SavageBite))
                PetGearStrike(player, pet, enemy, Pct(dealt, DungeonLoot.SavageBitePercent), "Savage Bite");
            if (RollPetProc(pet, DungeonLoot.PetProc.RakingClaws))
            {
                var others = EnemiesNear(player.Myself, enemy.transform.position, 6f)
                    .Where(other => other != enemy && Engaged(other, player.Myself)).Take(2).ToArray();
                foreach (var other in others)
                    PetGearStrike(player, pet, other, Pct(dealt, DungeonLoot.RakingClawsPercent), "Raking Claws");
            }
            if (RollPetProc(pet, DungeonLoot.PetProc.Frenzy))
            {
                petFrenzy[pet] = Time.time + DungeonLoot.FrenzySeconds;
                ReportSpellResult("Frenzy", $"speeds up {pet.MyStats.MyName} by {DungeonLoot.FrenzyHaste}% for {DungeonLoot.FrenzySeconds:0}s.");
                KeystoneVisuals.Ring(pet.transform.position, .9f, new Color(.95f, .35f, .2f));
            }
            if (RollPetProc(pet, DungeonLoot.PetProc.PackHowl))
                foreach (var ally in new[] { player.Myself }.Concat(ActiveCompanions(player.Myself)).ToArray())
                {
                    int before = ally.MyStats.CurrentHP;
                    ally.MyStats.CurrentHP = Math.Max(before, Math.Min(ally.MyStats.CurrentMaxHP, before + Pct(ally.MyStats.CurrentMaxHP, DungeonLoot.HowlPercent)));
                    if (ally.MyStats.CurrentHP == before) continue;
                    ReportSpellResult("Pack Howl", $"heals {ally.MyStats.MyName} for {ally.MyStats.CurrentHP - before} HP.");
                    KeystoneVisuals.RecipientBloom(ally.transform);
                }
        }

        private void PetGearWasHit(Stats player, Character pet, Character enemy, int taken)
        {
            if (!RollPetProc(pet, DungeonLoot.PetProc.Ironhide)) return;
            PetGearStrike(player, pet, enemy, Pct(taken, DungeonLoot.IronhideReflect), "Ironhide");
            Ward(pet, Pct(pet.MyStats.CurrentMaxHP, DungeonLoot.IronhideWard), 6f, scaleBuff: false, spellName: "Ironhide");
        }

        // The strike lands a moment later, outside the hit that caused it, and cannot trigger pet gear again.
        private void PetGearStrike(Stats player, Character pet, Character enemy, int damage, string name) =>
            Schedule(player, .15f, () =>
            {
                if (!OwnPet(pet) || enemy == null || !enemy.Alive) return;
                petGearHit = true;
                bool capped = pet.MyNPC != null && !NoDamageCap(pet.MyNPC);
                if (capped) NoDamageCap(pet.MyNPC) = true;
                try
                {
                    KeystoneParticles.Emit(enemy.transform.position, AtlasNodeArt.Tint(9), KeystoneParticles.Motion.Dust, 16, 1.1f, .5f);
                    int dealt = Hit(pet, enemy, damage, spellName: name, masteryScaled: false);
                    PetStrikeDamage.TryGetValue(name, out int total);
                    PetStrikeDamage[name] = total + dealt;
                }
                finally
                {
                    petGearHit = false;
                    if (capped && pet != null && pet.MyNPC != null) NoDamageCap(pet.MyNPC) = false;
                }
            });

        // Equipping or removing pet health recalculates pets that are already out. A pet at full health stays full.
        private static void UpdatePetGear(Stats player)
        {
            int health = Mathf.RoundToInt(DungeonLoot.PetBonus(DungeonLoot.PetStat.Health));
            if (health == petGearHealth) return;
            petGearHealth = health;
            foreach (var pet in ActiveCompanions(player.Myself).ToArray())
            {
                bool full = pet.MyStats.CurrentHP >= pet.MyStats.CurrentMaxHP;
                pet.MyStats.CalcStats();
                if (full || pet.MyStats.CurrentHP > pet.MyStats.CurrentMaxHP) pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP;
            }
            foreach (var gone in petFrenzy.Keys.Where(pet => pet == null).ToArray()) petFrenzy.Remove(gone);
            foreach (var gone in petProcReady.Keys.Where(key => key.Pet == null).ToArray()) petProcReady.Remove(gone);
        }
    }
}
