using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private enum CompanionStyle { None, Alpha, Bond, Avatar, Sovereign }

        private static readonly AccessTools.FieldRef<NPC, bool> HasBow = AccessTools.FieldRefAccess<NPC, bool>("MHBow");
        private static readonly AccessTools.FieldRef<NPC, bool> NoDamageCap = AccessTools.FieldRefAccess<NPC, bool>("NoDmgCap");

        private const float BondDuration = 10f;
        private const float BondRecoveryDuration = 8f;
        private const float BondRegenDuration = 10f;
        private const int BondTicks = 4;
        private const float AlphaDuration = 8f;
        private const float FlankDuration = 4f;
        private const float CompanionRange = 18f;
        private const float PounceRange = 10f;
        private const int SoloWard = 3;

        private (Character Pet, int Extension) packBond;
        private (Character Pet, int Rank, float End, int HealthCarry) bondRecovery;
        private (Character Pet, bool Caster, int Rank, float End) alphaStrike;
        private (Character Pet, int Damage, int PairWindow, Character Target, bool OwnerFirst, float MarkEnd, int Rank) primalAvatar;

        private static CompanionStyle KeystoneCompanionStyle(int branch, int node)
        {
            if (branch == 2) return node == 18 ? CompanionStyle.Alpha : CompanionStyle.Bond;
            if (branch == 9) return node == 18 ? CompanionStyle.Avatar : CompanionStyle.Sovereign;
            return CompanionStyle.None;
        }

        private static int AlphaExtraStrikes(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : 1;
        private static int AlphaDamageBonus(int rank) => 12 + rank;
        private static int AlphaSpeed(int rank) => 5 + rank;
        private static float AlphaInterval(int rank) => .42f / (1f + AlphaSpeed(rank) / 100f);
        private static int BondHealing(int rank) => 4 + (18 * rank + 5) / 10;
        private static int BondRegen(int rank) => rank < 3 ? 0 : 10 + (rank - 3) * 2;
        private static int BondPower(int rank) => rank >= 8 ? 18 : rank >= 4 ? 16 : 14;
        private static int BondExtension(int rank) => rank >= 8 ? 3 : rank >= 5 ? 2 : 0;
        private static int AvatarPower(int rank) => rank >= 8 ? 115 : rank >= 4 ? 109 : 103;
        private static int AvatarWindow(int rank) => rank >= 8 ? 11 : 9;
        private static int AvatarPairWindow(int rank) => rank >= 8 ? 5 : 4;
        private static int FlankPower(int rank) => rank >= 8 ? 68 : rank >= 4 ? 61 : 55;
        private static int FlankWard(int rank) => rank >= 8 ? 7 : rank >= 4 ? 6 : 5;
        private static int SoloPower(int rank) => rank >= 8 ? 48 : 40;

        private static string DescribeCompanion(CompanionStyle style, int damage, int rank)
        {
            switch (style)
            {
                case CompanionStyle.Alpha:
                    return $"Command your companion to strike for 110% of its attack, then follow with {AlphaExtraStrikes(rank)} more strikes at 65% of the opening strike's base damage. Each strike gets an equal share of Alpha Strike’s flat mastery damage before the {KeystoneDamageScale(2, 18):0.##} damage multiplier. Melee and bow companions deal physical damage. Caster companions use their attack spell's element. Can open combat. For {AlphaDuration:0}s, the companion gains +{AlphaDamageBonus(rank)}% damage and +{AlphaSpeed(rank)}% speed for its attack type.";
                case CompanionStyle.Bond:
                    string ward = $"Shield your companion for {StrengthenBuff(BondPower(rank))}% of its maximum health for {ExtendBuff(BondDuration):0.#}s. Restore {BondHealing(rank)}% of its maximum health over 8s in four ticks.";
                    int regen = StrengthenBuff(BondRegen(rank));
                    if (regen > 0) ward += $" Increase the companion's health and mana regeneration by {regen}% each for {ExtendBuff(BondRegenDuration):0.#}s. Restore at least 1 extra mana per regeneration tick if it has room.";
                    int bonus = BondExtension(rank);
                    return bonus <= 0 ? ward : ward + $" The first direct heal you land that restores its health extends the remaining shield by {bonus}s without refilling it.";
                case CompanionStyle.Avatar:
                    return $"For {AvatarWindow(rank)}s, your first qualifying direct hit or a direct hit from your companion marks a surviving enemy within {PounceRange:0}m of the companion. If the other attacker hits that same enemy within {AvatarPairWindow(rank)}s and before this effect ends, your companion pounces once for {Pct(damage, AvatarPower(rank))} physical damage before companion bonuses. Activated companion commands and damage over time leave the mark available.";
                default:
                    return $"With you and your companion engaged on different enemies, order one {Pct(damage, FlankPower(rank))}-damage physical strike on the companion's enemy. The ally attacked by that enemy gains a {FlankWard(rank)}% maximum health shield for {FlankDuration:0}s. Without a valid flank, strike the selected enemy for {Pct(damage, SoloPower(rank))} physical damage and shield your companion for {SoloWard}% maximum health. Companion bonuses apply to both strikes.";
            }
        }

        private static string CompanionHeadline(CompanionStyle style, Func<int, int> hit, int rank)
        {
            switch (style)
            {
                case CompanionStyle.Alpha: return $"1 strike + {AlphaExtraStrikes(rank)} bonus · +{AlphaDamageBonus(rank)}% companion damage";
                case CompanionStyle.Bond: return $"{BondHealing(rank)}% companion heal over 8s · {BondPower(rank)}% overshield";
                case CompanionStyle.Avatar: return $"{hit(AvatarPower(rank))} physical damage · paired-hit pounce";
                default: return $"{hit(FlankPower(rank))} flank damage · {hit(SoloPower(rank))} without a flank";
            }
        }

        private static bool CurrentCompanion(Character pet, Character caster) => caster != null && caster.Alive
            && pet != null && pet.Alive && pet.MyStats != null && pet.Master == caster
            && (pet == ActiveCompanion(caster) || pet == active?.ActiveBonusSummon(caster));

        private static bool CompanionReach(Character pet, Character target, float range) =>
            pet != null && !pet.MyStats.Stunned && !pet.MyStats.Feared && target != null && !target.Invulnerable
            && target.Alive && target.MyStats != null && target.MyStats.CurrentHP > 0
            && Near(pet, target, range) && Visible(target) && ClearJump(pet, target);

        private static bool TryFlank(Character caster, Character pet, Character primary, out Character enemy, out Character guarded)
        {
            enemy = pet.MyNPC?.CurrentAggroTarget;
            guarded = enemy != null && enemy.MyNPC != null ? enemy.MyNPC.CurrentAggroTarget : null;
            return enemy != primary && Engaged(enemy, caster) && Friendly(guarded, caster)
                && Near(caster, enemy, CompanionRange) && CompanionReach(pet, enemy, PounceRange);
        }

        private string CheckCompanionCast(CompanionStyle style, Character caster, Character pet, Character hostile, int rank)
        {
            if (!CurrentCompanion(pet, caster) || pet.MyNPC == null || !Near(caster, pet, CompanionRange))
                return "This ability needs your living companion nearby.";
            if (style == CompanionStyle.Alpha && !CompanionReach(pet, hostile, AlphaAttackRange(pet)))
                return "Select an enemy your companion can reach.";
            if (style == CompanionStyle.Sovereign && (!Engaged(hostile, caster)
                || !TryFlank(caster, pet, hostile, out _, out _) && !CompanionReach(pet, hostile, PounceRange)))
                return "Select an engaged enemy your companion can reach or flank.";
            return null;
        }

        private void ReleaseCompanion(Stats player, CompanionStyle style, Character pet, Character hostile, int rank, int damage)
        {
            var caster = player.Myself;
            switch (style)
            {
                case CompanionStyle.Alpha:
                    StartAlphaStrike(player, pet, hostile, rank);
                    break;
                case CompanionStyle.Bond:
                    StartPackBond(player, pet, rank);
                    break;
                case CompanionStyle.Avatar:
                    if (primalAvatar.Pet != null) boons.Remove((primalAvatar.Pet, Boon.Primal));
                    primalAvatar = (pet, Pct(damage, AvatarPower(rank)), AvatarPairWindow(rank), null, false, 0f, rank);
                    Grant(pet, Boon.Primal, AvatarWindow(rank));
                    KeystoneParticles.Emit(pet.transform.position, AtlasNodeArt.Tint(9),
                        KeystoneParticles.Motion.Leaves, 24, 1.4f, 1.1f, pet.transform);
                    break;
                default:
                    if (TryFlank(caster, pet, hostile, out var enemy, out var guarded))
                    {
                        Ward(guarded, Pct(guarded.MyStats.CurrentMaxHP, FlankWard(rank)), FlankDuration);
                        CompanionStrike(player, pet, enemy, Pct(damage, FlankPower(rank)), "Pack Sovereign");
                    }
                    else
                    {
                        Ward(pet, Pct(pet.MyStats.CurrentMaxHP, SoloWard), FlankDuration);
                        CompanionStrike(player, pet, hostile, Pct(damage, SoloPower(rank)), "Pack Sovereign");
                    }
                    break;
            }
        }

        private (bool Caster, Spell Spell) CompanionAttackProfile(Character pet)
        {
            if (pet == null || pet.MyNPC == null) return default;
            if (GroveState(pet) is GroveSummon summon) return (!summon.Guardian, null);
            if (HasBow(pet.MyNPC)) return default;
            var attack = pet.MyNPC.MyAttackSpells?.Where(spell => spell != null && !spell.WornEffect && spell.TargetDamage > 0)
                .OrderByDescending(spell => spell.TargetDamage).FirstOrDefault();
            return (attack != null, attack);
        }

        private float AlphaAttackRange(Character pet)
        {
            var profile = CompanionAttackProfile(pet);
            if (profile.Caster) return Mathf.Clamp(profile.Spell?.SpellRange ?? 16f, 5f, 18f);
            return HasBow(pet.MyNPC) ? 14f : 4.5f;
        }

        private (int Opening, int FollowUp) AlphaStrikeDamage(Stats player, Character pet, int rank, (bool Caster, Spell Spell) profile)
        {
            var grove = GroveState(pet);
            int attack = profile.Caster ? profile.Spell?.TargetDamage ?? grove?.Damage ?? 0
                : grove?.Guardian == true ? SentinelMeleeDamage(grove.Rank) : pet.MyNPC.BaseAtkDmg;
            string summon = CompanionMasteryKey(pet);
            int currentAttack = ScaleOwnedCompanionHit(Math.Max(1, attack), MasteryPower(summon),
                periodic: false, CompanionOffense(player, pet) + AlphaDamageBonus(rank), player);
            float commandMastery = MasteryBonus(MasteryPower(AbilityKey(2, 18)), healing: false, periodic: false)
                / KeystoneDirectMasteryParts(2, 18, rank);
            if (grove != null) currentAttack = Mathf.RoundToInt(currentAttack * SummonKeystoneDamageMultiplier(grove.Guardian));
            int opening = Pct(currentAttack, 110);
            float scale = KeystoneDamageScale(2, 18);
            int damage = Mathf.RoundToInt((opening + commandMastery) * scale);
            int followUp = Mathf.RoundToInt((Pct(opening, 65) + commandMastery) * scale);
            return (damage, followUp);
        }

        private static GameData.DamageType AlphaAttackElement((bool Caster, Spell Spell) profile) =>
            profile.Caster ? profile.Spell?.MyDamageType ?? GameData.DamageType.Elemental : GameData.DamageType.Physical;

        private void StartAlphaStrike(Stats player, Character pet, Character target, int rank)
        {
            var owner = player.Myself;
            var profile = CompanionAttackProfile(pet);
            float end = Time.time + AlphaDuration;
            alphaStrike = (pet, profile.Caster, rank, end);
            float range = AlphaAttackRange(pet);
            var strike = AlphaStrikeDamage(player, pet, rank, profile);
            var element = AlphaAttackElement(profile);
            void Strike(bool first)
            {
                if (alphaStrike.End != end || !CurrentCompanion(pet, owner) || !Near(owner, pet, CompanionRange)
                    || !CompanionReach(pet, target, range)) return;
                var tint = AtlasNodeArt.Tint(2);
                bool bow = HasBow(pet.MyNPC);
                pet.GetMyAnim()?.SetTrigger(profile.Caster ? "CastAtk" : bow ? "FireBow" : "MeleeSwing");
                if (profile.Caster || bow) KeystoneVisuals.Bolt(Elevated(pet), Elevated(target), tint, .09f);
                KeystoneParticles.Emit(target.transform.position, tint, KeystoneParticles.Motion.Dust, 10, .7f, .4f);
                PlayKeystoneAccent(profile.Caster ? Technique.Spear : Technique.Pounce, target.transform.position, gain: first ? .8f : .45f);
                int dealt = Hit(pet, target, first ? strike.Opening : strike.FollowUp, canOpen: true, type: element,
                    spellName: first ? "Alpha Strike" : "Alpha Strike follow-up", masteryScaled: false);
                if (dealt > 0) AddMasteryExperience(owner, AbilityKey(2, 18));
            }

            Strike(true);
            for (int i = 1; i <= AlphaExtraStrikes(rank); i++)
                Schedule(player, i * AlphaInterval(rank), () => Strike(false));
        }

        private bool HasAlpha(Character pet) => pet == alphaStrike.Pet && alphaStrike.End > Time.time
            && CurrentCompanion(pet, GameData.PlayerStats?.Myself);

        private int AlphaDamageFor(Character pet, bool physical) =>
            HasAlpha(pet) && alphaStrike.Caster == !physical ? AlphaDamageBonus(alphaStrike.Rank) : 0;

        // Alpha Strike and the speed from worn pet gear share one attack and cast delay.
        private float AlphaDelay(Character pet, bool caster) =>
            1f / (1f + ((HasAlpha(pet) && alphaStrike.Caster == caster ? AlphaSpeed(alphaStrike.Rank) : 0f) + PetGearHaste(pet)) / 100f);

        internal static float AlphaCompanionCastTime(float time, Stats caster) =>
            time * (active?.AlphaDelay(caster?.Myself, caster: true) ?? 1f);

        private void StartPackBond(Stats player, Character pet, int rank)
        {
            var caster = player.Myself;
            if (Ward(pet, Pct(pet.MyStats.CurrentMaxHP, BondPower(rank)), BondDuration))
                packBond = (pet, BondExtension(rank));
            float end = Time.time + (BondRegen(rank) > 0 ? ExtendBuff(BondRegenDuration) : BondRecoveryDuration);
            bondRecovery = (pet, rank, end, 0);
            int total = Pct(pet.MyStats.CurrentMaxHP, BondHealing(rank));
            for (int tick = 1; tick <= BondTicks; tick++)
            {
                int heal = total * tick / BondTicks - total * (tick - 1) / BondTicks;
                Schedule(player, tick * 2f, () =>
                {
                    if (bondRecovery.End == end && CurrentCompanion(pet, caster) && Heal(pet, heal, periodic: true))
                        KeystoneVisuals.RecipientBloom(pet.transform);
                });
            }
        }

        private void InstallCompanionRecoveryHooks()
        {
            var normalReset = new[] { typeof(bool), typeof(float) };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetMHAtkDelay", normalReset),
                postfix: PatchMethod(nameof(AlphaMainHandDelay)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "ResetOHAtkDelay", normalReset),
                postfix: PatchMethod(nameof(AlphaOffHandDelay)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPC), "DoAttackSpell", Type.EmptyTypes),
                prefix: PatchMethod(nameof(BeforeCompanionCast)), postfix: PatchMethod(nameof(AfterCompanionCast)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "RegenEffects", new[] { typeof(float) }),
                prefix: PatchMethod(nameof(BeforeCompanionRegen)), postfix: PatchMethod(nameof(AfterCompanionRegen)));
        }

        private static void AlphaMainHandDelay(Stats __instance, ref float ___ActualMHAtkDelay) =>
            ___ActualMHAtkDelay *= active?.AlphaDelay(__instance.Myself, caster: false) ?? 1f;

        private static void AlphaOffHandDelay(Stats __instance, ref float ___ActualOHAtkDelay) =>
            ___ActualOHAtkDelay *= active?.AlphaDelay(__instance.Myself, caster: false) ?? 1f;

        private static void BeforeCompanionCast(float ___atkSpellDelay, out float __state) => __state = ___atkSpellDelay;

        private static void AfterCompanionCast(Character ___Myself, float __state, ref float ___atkSpellDelay)
        {
            if (___atkSpellDelay > __state)
                ___atkSpellDelay *= active?.AlphaDelay(___Myself, caster: true) ?? 1f;
        }

        private static void BeforeCompanionRegen(Stats __instance, out (int Health, int Mana, int Percent) __state)
        {
            var game = active;
            var bond = game?.bondRecovery ?? default;
            int percent = bond.Pet == __instance.Myself && bond.End > Time.time
                && CurrentCompanion(bond.Pet, GameData.PlayerStats?.Myself) ? StrengthenBuff(BondRegen(bond.Rank)) : 0;
            __state = (__instance.CurrentHP, __instance.CurrentMana, percent);
        }

        private static void AfterCompanionRegen(Stats __instance, (int Health, int Mana, int Percent) __state)
        {
            var game = active;
            if (game == null || __state.Percent <= 0) return;
            int health = __instance.CurrentHP - __state.Health;
            int mana = __instance.CurrentMana - __state.Mana;
            if (health > 0) __instance.CurrentHP = Math.Min(__instance.CurrentMaxHP,
                __instance.CurrentHP + RecoveryBonus(health, __state.Percent, ref game.bondRecovery.HealthCarry));
            if (__instance.CurrentMana < __instance.GetCurrentMaxMana())
            {
                int extraMana = Math.Max(1, mana * __state.Percent / 100);
                RestoreMana(__instance, extraMana, "Pack Bond");
            }
        }

        private static int RecoveryBonus(int recovered, int percent, ref int carry)
        {
            int scaled = recovered * percent + carry;
            carry = scaled % 100;
            return scaled / 100;
        }

        private int CompanionStrike(Stats player, Character pet, Character target, int damage, string name)
        {
            var origin = Elevated(pet);
            var impact = Elevated(target);
            var tint = AtlasNodeArt.Tint(9);
            KeystoneVisuals.Bolt(origin, impact, tint, .08f);
            KeystoneParticles.Emit(target.transform.position, tint, KeystoneParticles.Motion.Dust, 24, 1.35f, .65f);
            pet.GetMyAnim()?.SetTrigger("CastAtk");
            PlayKeystoneAccent(Technique.Pounce, target.transform.position);
            var npc = pet.MyNPC;
            bool previousCapSetting = NoDamageCap(npc);
            // Companion keystone strikes use physical mitigation and their own scaling.
            NoDamageCap(npc) = true;
            try { return Hit(pet, target, damage, spellName: name, companionBonus: CompanionOffense(player, pet)); }
            finally { NoDamageCap(npc) = previousCapSetting; }
        }

        private void ObservePrimalHit(Stats player, Character attacker, Character target)
        {
            var cue = primalAvatar;
            var caster = player.Myself;
            if (cue.Pet == null || !HasBoon(cue.Pet, Boon.Primal) || !CurrentCompanion(cue.Pet, caster)
                || (attacker != caster && attacker != cue.Pet) || !Near(caster, cue.Pet, CompanionRange)
                || !Engaged(target, caster) || !CompanionReach(cue.Pet, target, PounceRange)) return;

            bool ownerHit = attacker == caster;
            if (cue.Target == null || !cue.Target.Alive || cue.MarkEnd <= Time.time)
            {
                primalAvatar.Target = target;
                primalAvatar.OwnerFirst = ownerHit;
                primalAvatar.MarkEnd = Time.time + cue.PairWindow;
                KeystoneVisuals.Ring(target.transform.position, 1.05f, AtlasNodeArt.Tint(9));
                return;
            }
            if (cue.Target != target || cue.OwnerFirst == ownerHit) return;

            primalAvatar = default;
            boons.Remove((cue.Pet, Boon.Primal));
            Schedule(player, .18f, () =>
            {
                if (CurrentCompanion(cue.Pet, caster) && Near(caster, cue.Pet, CompanionRange)
                    && Engaged(target, caster) && CompanionReach(cue.Pet, target, PounceRange))
                    CompanionStrike(player, cue.Pet, target, cue.Damage, "Primal Avatar pounce");
            }, origin: (9, 18, cue.Rank));
        }

        private string PrimalAvatarHint()
        {
            var cue = primalAvatar;
            if (cue.Target == null || !cue.Target.Alive || cue.MarkEnd <= Time.time)
                return "Primal Avatar · Land a direct hit with both you and your companion on one enemy.";
            return cue.OwnerFirst
                ? $"Primal Avatar · Your companion must hit {cue.Target.MyStats.MyName} next."
                : $"Primal Avatar · Land a direct spell or weapon hit on {cue.Target.MyStats.MyName}.";
        }

        private void ExtendPackBond(Character pet, Character owner)
        {
            if (pet != packBond.Pet || packBond.Extension <= 0 || !CurrentCompanion(pet, owner)
                || !barriers.TryGetValue(pet, out var ward) || ward.Expires <= Time.time) return;
            ward.Expires += packBond.Extension;
            ward.Duration += packBond.Extension;
            barriers[pet] = ward;
            packBond.Extension = 0;
            KeystoneVisuals.RecipientBloom(pet.transform);
        }
    }
}
