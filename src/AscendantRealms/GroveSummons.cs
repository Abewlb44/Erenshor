using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class GroveSummon
        {
            internal bool Guardian, NeedsStats = true;
            internal int Rank, Damage, Casts, SpawnFrame;
            internal float NextSpell;
        }

        private readonly Dictionary<Character, GroveSummon> groveSummons = new Dictionary<Character, GroveSummon>();
        private const int GroveBaseLevel = 10;
        private const int GroveMaxLevel = 35;

        private static bool IsSummon(Technique technique) =>
            technique == Technique.Guardian || technique == Technique.SpiritMage;

        private static GameObject SummonPrefab(bool guardian) => GameData.SpellDatabase?
            .GetSpellByID(guardian ? "33087304" : "12752526")?.PetToSummon;

        private static int GroveSummonLevel(int rank) => GroveBaseLevel
            + (GroveMaxLevel - GroveBaseLevel) * Mathf.Clamp(rank, 0, FusionLedger.MaxRank) / FusionLedger.MaxRank;

        private static int SummonBaseline(int atMaxLevel, int level) =>
            Mathf.Max(1, Mathf.RoundToInt(atMaxLevel * (level / (float)GroveMaxLevel)));

        private static int GroveSummonStat(int atBase, int atMaxRank, int rank)
        {
            float progress = Mathf.Clamp01(rank / (float)FusionLedger.MaxRank);
            return Mathf.RoundToInt(Mathf.Lerp(atBase, atMaxRank, progress * progress));
        }

        private static int SummonSpellDamage(bool guardian, int rank) =>
            guardian ? GroveSummonStat(100, 620, rank) : GroveSummonStat(106, 3000, rank);

        private static float SummonKeystoneDamageMultiplier(bool guardian) => KeystoneDamageScale(18, guardian ? 18 : 19);

        private static int PreviewSummonSpellDamage(bool guardian, int rank) =>
            Mathf.RoundToInt(SummonSpellDamage(guardian, rank) * SummonKeystoneDamageMultiplier(guardian));

        private static int SentinelMeleeDamage(int rank) => GroveSummonStat(65, 490, rank);
        private static int SpriteMeleeDamage(int rank) => GroveSummonStat(3, 8, rank);
        private static int GroveSummonHealth(bool guardian, int rank) =>
            guardian ? GroveSummonStat(3200, 28500, rank) : GroveSummonStat(1650, 14500, rank);
        private static int GroveSummonArmor(bool guardian, int rank) =>
            guardian ? GroveSummonStat(170, 495, rank) : GroveSummonStat(90, 260, rank);

        private static float SummonSpellInterval(bool guardian) => guardian ? 10f : 3f;

        private GroveSummon GroveState(Character pet) =>
            pet != null && groveSummons.TryGetValue(pet, out var state) ? state : null;

        private static string DescribeSummon(bool guardian, int hit, int rank)
        {
            int level = GroveSummonLevel(rank);
            string stats = $"Level {level}, {GroveSummonHealth(guardian, rank):N0} base HP and {GroveSummonArmor(guardian, rank)} base AC.";
            float interval = SummonSpellInterval(guardian);
            return guardian
                ? $"Summon a Briarward Sentinel. {stats} Every {interval:0}s, Briar Challenge deals {hit} physical damage before mitigation, contests threat and wards the sentinel for {SentinelWardPercent}% max health for {SentinelWardDuration:0}s."
                    + $" While the sentinel is within {SentinelCoverRange:0}m of you, it can spend up to half its remaining ward to absorb one direct hit from that enemy that would cost at least {SentinelCoverThreshold}% of your max health. This can prevent up to {SentinelCoverCap(rank)}% of your max health once per challenge."
                : $"Summon a Stormbloom Sprite. {stats} Every {interval:0}s, Stormseed Bolt deals {hit} elemental damage at range before mitigation."
                    + $" Every third bolt can redirect {SpriteRedirect}% of that bolt’s damage to one nearby engaged enemy, favoring slowed or stunned enemies and enemies casting more slowly.";
        }

        private int CurrentSummonCastDamage(int branch, int node, int rank, Stats player)
        {
            bool guardian = node == 18;
            Character pet = ActiveCompanion(player.Myself);
            if (GroveState(pet)?.Guardian != guardian) pet = ActiveBonusSummon(player.Myself);
            var summon = GroveState(pet);
            bool activeSummon = summon != null && summon.Guardian == guardian && summon.Rank == rank && CurrentCompanion(pet, player.Myself);
            float offense = WorldrootGameplay.CombinedBonus(player, AtlasStat.CompanionDamage, EquipmentEnchantments.Kind.Beastmaster);
            if (activeSummon) offense += AlphaDamageFor(pet, physical: guardian);
            string key = AbilityKey(branch, node);
            int baseHit = activeSummon ? summon.Damage : SummonSpellDamage(guardian, rank);
            return Mathf.RoundToInt(ScaleOwnedCompanionHit(Scale(baseHit, offense), MasteryPower(key),
                false, offense, player) * SummonKeystoneDamageMultiplier(guardian));
        }

        private static int ScaleOwnedCompanionHit(int baseHit, float masteryPower,
            bool periodic, float offense, Stats player)
        {
            float flat = MasteryBonus(masteryPower, healing: false, periodic: periodic, summon: true);
            return Scale(baseHit + ScaleCombined(flat, offense), RebirthBonuses.DamagePercent(player));
        }

        private string CheckSummon(Stats player, Technique technique)
        {
            var owner = player.Myself;
            bool guardian = technique == Technique.Guardian;
            if (GroveState(ActiveCompanion(owner))?.Guardian == guardian || GroveState(ActiveBonusSummon(owner))?.Guardian == guardian)
                return "You already have this companion.";
            if (ActiveCompanion(owner) != null && !CanAddBonusSummon(owner))
                return "No summon slot is available.";
            var prefab = SummonPrefab(technique == Technique.Guardian);
            if (prefab == null || prefab.GetComponent<NPC>() == null || prefab.GetComponent<Character>() == null
                || prefab.GetComponent<Stats>() == null) return "The companion's form could not be found.";
            return NavMesh.SamplePosition(player.transform.position + player.transform.forward * 1.8f,
                out _, 3f, NavMesh.AllAreas) ? null : "Move to open ground to summon a companion.";
        }

        private void CallGroveSummon(Stats player, bool guardian, int rank)
        {
            var caster = player.Myself;
            if (!NavMesh.SamplePosition(caster.transform.position + caster.transform.forward * 1.8f,
                out var ground, 3f, NavMesh.AllAreas)) return;
            var spawn = UnityEngine.Object.Instantiate(SummonPrefab(guardian), ground.position, caster.transform.rotation);
            var npc = spawn.GetComponent<NPC>();
            var pet = spawn.GetComponent<Character>();
            var stats = spawn.GetComponent<Stats>();
            string name = guardian ? "Briarward Sentinel" : "Stormbloom Sprite";
            if (ActiveCompanion(caster) == null) caster.MyCharmedNPC = npc;
            else SetBonusSummon(caster, pet);
            pet.Master = caster;
            npc.SummonedByPlayer = true;
            npc.NPCName = name;
            spawn.name = name;
            stats.MyName = name;
            int level = GroveSummonLevel(rank);
            stats.Level = level;
            ReportSpellResult(name, $"joins {player.MyName} as a level {stats.Level} companion.");
            npc.MyAttackSpells = new List<Spell>();
            npc.PowerAttackFreq = 0f;
            npc.BaseAtkDmg = guardian ? SummonBaseline(28, level) : SpriteMeleeDamage(rank);
            npc.ArmorPenMult = guardian ? .32f : .22f;
            groveSummons.Add(pet, new GroveSummon
            {
                Guardian = guardian, Rank = rank, Damage = SummonSpellDamage(guardian, rank),
                SpawnFrame = Time.frameCount, NextSpell = Time.time + 1.25f
            });
            var tint = KeystoneVisuals.ColorFor(guardian ? "Bark" : "Cloud");
            KeystoneVisuals.GroundPulse(ground.position, tint, 2.4f,
                guardian ? KeystoneParticles.Motion.Leaves : KeystoneParticles.Motion.Stars);
            if (guardian) KeystoneVisuals.SeedSprout(ground.position, tint, .9f);
            else KeystoneVisuals.StarImpact(ground.position, tint, 1.6f);
        }

        private void UpdateGroveSummons(Stats owner)
        {
            if (groveSummons.Count == 0) return;
            var primary = ActiveCompanion(owner.Myself);
            var bonus = ActiveBonusSummon(owner.Myself);
            if (groveSummons.Count > (GroveState(primary) != null ? 1 : 0) + (GroveState(bonus) != null ? 1 : 0))
            {
                var expired = new List<Character>();
                foreach (var pet in groveSummons.Keys)
                    if (pet == null || pet != primary && pet != bonus) expired.Add(pet);
                foreach (var pet in expired) groveSummons.Remove(pet);
            }
            if (GroveState(primary) is GroveSummon first) UpdateGroveSummon(owner, primary, first);
            if (GroveState(bonus) is GroveSummon second) UpdateGroveSummon(owner, bonus, second);
        }

        private void UpdateGroveSummon(Stats owner, Character pet, GroveSummon summon)
        {
            if (summon.NeedsStats)
            {
                if (Time.frameCount <= summon.SpawnFrame + 1) return;
                summon.NeedsStats = false;
                pet.MyStats.Level = GroveSummonLevel(summon.Rank);
                pet.MyStats.CalcStats();
                pet.MyStats.CurrentHP = pet.MyStats.CurrentMaxHP;
            }
            if (Time.time < summon.NextSpell || pet.MyStats.Stunned || !Near(pet, owner.Myself, 20f)) return;
            var enemy = pet.MyNPC.CurrentAggroTarget;
            if (!Engaged(enemy, owner.Myself)) enemy = GameData.PlayerControl?.CurrentTarget;
            if (!Engaged(enemy, owner.Myself) || !Visible(enemy)
                || !Near(pet, enemy, summon.Guardian ? 5f : 16f)) return;
            summon.NextSpell = Time.time + SummonSpellInterval(summon.Guardian) * AlphaDelay(pet, caster: !summon.Guardian);
            pet.GetMyAnim()?.SetTrigger("CastAtk");
            int hit = Scale(summon.Damage, CompanionOffense(owner, pet) + AlphaDamageFor(pet, physical: summon.Guardian));
            if (summon.Guardian)
            {
                KeystoneVisuals.GroundPulse(pet.transform.position, KeystoneVisuals.ColorFor("Bark"), 3f, KeystoneParticles.Motion.Leaves);
                PlayKeystoneAccent(Technique.Quake, pet.transform.position, gain: .65f);
                int dealt = Hit(pet, enemy, hit, spellName: "Briar Challenge");
                if (dealt > 0)
                {
                    ObservePrimalHit(owner, pet, enemy);
                    ObserveSummonRankSkill(owner, pet, enemy, dealt);
                }
                var threat = enemy.MyNPC.GetAggroSlot(pet);
                if (threat != null && enemy.Alive)
                    threat.Hate += Math.Min(hit * 2, 200);
                if (Ward(pet, Pct(pet.MyStats.CurrentMaxHP, SentinelWardPercent), SentinelWardDuration, spellName: "Briar Challenge") && enemy.Alive)
                    sentinelCover = (pet, enemy, Time.time + SentinelWardDuration);
                return;
            }
            var storm = KeystoneVisuals.ColorFor("Cloud");
            KeystoneVisuals.Bolt(Elevated(pet), Elevated(enemy), storm, .12f);
            PlayKeystoneAccent(Technique.Spear, enemy.transform.position, gain: .60f);
            var other = ++summon.Casts % 3 == 0 ? SpriteRedirectTarget(owner.Myself, pet, enemy) : null;
            int redirected = other == null ? 0 : Pct(hit, SpriteRedirect);
            int boltDamage = Hit(pet, enemy, hit - redirected, type: GameData.DamageType.Elemental, spellName: "Stormseed Bolt");
            if (boltDamage > 0)
            {
                ObservePrimalHit(owner, pet, enemy);
                ObserveSummonRankSkill(owner, pet, enemy, boltDamage);
            }
            if (other == null || redirected <= 0) return;
            KeystoneVisuals.Bolt(Elevated(enemy), Elevated(other), storm, .07f);
            Hit(pet, other, redirected, type: GameData.DamageType.Elemental, spellName: "Stormseed Chain");
        }

        private float CompanionOffense(Stats owner, Character pet) =>
            WorldrootGameplay.CombinedBonus(owner, AtlasStat.CompanionDamage, EquipmentEnchantments.Kind.Beastmaster)
            + (GroveState(pet) != null ? 0 : NativeSummonAttack(pet.MyStats)) + PetLevelDamage(owner);
    }
}
