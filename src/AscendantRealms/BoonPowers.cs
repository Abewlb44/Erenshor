using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // What the boss boons reach into: hits, wards, keystones, and each class's own resources.
    internal sealed partial class FusionGameplay
    {
        internal static bool BoonPeriodic => active != null && (active.periodicHitDepth > 0 || active.periodicKeystoneHit);

        internal static void BoonHit(Character foe, int amount, GameData.DamageType type, string name)
        {
            var me = GameData.PlayerStats?.Myself;
            if (active == null || me == null || !me.Alive) return;
            // A share of damage that armor and resistances have already lowered: they do not lower it twice.
            // Nor do they roll again for the chance that an enemy of a Heroic zone shrugs a hit off.
            var evasion = Evasion;
            int chance = evasion == null ? 0 : (int)evasion.GetValue(null);
            if (chance != 0) evasion.SetValue(null, 0);
            BossBoons.Exact = true;
            try { active.Hit(me, foe, amount, canOpen: true, type: type, spellName: name, periodic: true, masteryScaled: false, pierceArmor: true, requireLineOfSight: false); }
            finally
            {
                BossBoons.Exact = false;
                if (chance != 0) evasion.SetValue(null, chance);
            }
        }
        private static FieldInfo evasionField;
        private static bool evasionSought;
        private static FieldInfo Evasion
        {
            get
            {
                if (evasionSought) return evasionField;
                evasionSought = true;
                var chance = AccessTools.Field(AccessTools.TypeByName("ErenshorDifficultyMod.MainPlugin"), "ActiveZoneEvasionPenalty");
                return evasionField = chance != null && chance.IsStatic && chance.FieldType == typeof(int) ? chance : null;
            }
        }

        // Adds to the ward there is, up to a cap.
        internal static void BoonWard(int amount, int most, string name)
        {
            var me = GameData.PlayerStats?.Myself;
            if (active == null || me == null) return;
            int now = active.barriers.TryGetValue(me, out var ward) && ward.Expires > Time.time ? ward.Amount : 0;
            if (now < most) active.Ward(me, Math.Min(most, now + amount), 15f, scaleBuff: false, spellName: name);
        }

        // Keystones this character has learned that strike an enemy, so that a boon can use them again.
        internal static List<(string Key, string Name)> BoonKeystones()
        {
            var found = new List<(string, string)>();
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || player == null) return found;
            if (IsReaver(player))
            {
                foreach (ReaverArt art in Enum.GetValues(typeof(ReaverArt)))
                    if (ReaverArts[(int)art].Range >= 0f && ReaverArts[(int)art].Role != ReaverRole.Warden && game.OwnReaverArt(art)) found.Add((ReaverMasteryKey(art), ReaverArtName(art)));
            }
            else if (IsPaladin(player))
            {
                foreach (PaladinArt art in PaladinAvailableArts)
                    if (!OrbOnCast(art) && art != PaladinArt.MarchOfTheResolute && game.OwnPaladinArt(art)) found.Add((PaladinKey(art), PaladinArtName(art)));
            }
            else if (WorldrootGameplay.IsDruid(player))
                for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++)
                    for (int node = 18; node <= 19; node++)
                        if (!IsRebirthRescue(branch, node) && RequiresEnemy(EndStars[branch, node - 18]) && game.OwnAbility(branch, node)) found.Add((AbilityKey(branch, node), GrandAtlas.Name(branch, node)));
            return found;
        }

        private static bool BoonAbility(string key, out int branch, out int node)
        {
            branch = node = 0;
            var parts = key.Split('_');
            return parts.Length == 3 && parts[0] == "ability" && int.TryParse(parts[1], out branch) && int.TryParse(parts[2], out node);
        }

        // Once more, for nothing, on whatever is targeted now. Its recharge stays as it was.
        internal static int BoonRepeats;
        internal static void BoonRepeat(string key)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || player?.Myself == null || !player.Myself.Alive || GameData.Zoning) return;
            var choice = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            float shared = game.nextAbility;
            bool timed = game.abilityCooldown.TryGetValue(key, out float ready);
            var status = game.Status;
            try
            {
                if (TryReaverMasteryKey(key, out var reaver))
                {
                    var info = ReaverArts[(int)reaver];
                    if (info.Range > 0f && (!CanOpenAgainst(choice, player.Myself) || !Near(player.Myself, choice, info.Range + 3f) || !Visible(choice))) return;
                    game.ReleaseReaverArt(player, reaver, info.Range > 0f ? choice : null);
                    BoonRepeats++;
                }
                else if (DecodePaladin(key, "paladin_", out var paladin))
                {
                    if (!game.PaladinTarget(player, paladin, choice, out var target)) return;
                    game.ReleasePaladinArt(player, target, paladin, game.PaladinRank(paladin), 0);
                    BoonRepeats++;
                }
                else if (BoonAbility(key, out int branch, out int node) && game.TryGetKeystoneTargets(player, branch, node, choice, out var hostile, out var ally, out var pet))
                {
                    game.ReleaseKeystone(player, branch, node, game.AbilityRank(branch, node), 0, hostile, ally, pet);
                    BoonRepeats++;
                }
            }
            finally
            {
                game.nextAbility = shared;
                if (timed) game.abilityCooldown[key] = ready;
                game.Status = status;
            }
        }

        // Seconds this keystone has still to recharge.
        internal static float BoonRecharge(string key)
        {
            if (active == null || key == null) return 0f;
            float ready = TryReaverMasteryKey(key, out var art) ? active.reaverCooldowns[(int)art] : active.abilityCooldown.TryGetValue(key, out float until) ? until : 0f;
            return Mathf.Max(0f, ready - Time.time);
        }

        internal static void BoonShift(string key, float seconds)
        {
            float left = BoonRecharge(key);
            if (left <= 0f || seconds == 0f) return;
            float ready = Time.time + Mathf.Max(0f, left + seconds);
            if (TryReaverMasteryKey(key, out var art)) active.reaverCooldowns[(int)art] = ready; else active.abilityCooldown[key] = ready;
        }

        internal static void BoonShiftAll(float seconds, string except = null) { foreach (string key in BoonRecharging()) if (key != except) BoonShift(key, seconds); }
        // Rebirth's rescue is no keystone to use at will.
        private static string[] BoonRecharging() => active == null ? Array.Empty<string>() : ReaverActive ? Enumerable.Range(0, ReaverArts.Length).Select(i => ReaverMasteryKey((ReaverArt)i)).ToArray()
            : active.abilityCooldown.Keys.Where(key => key != RebirthRescueKey).ToArray();
        // Seconds that all other keystones have still to recharge, together.
        internal static float BoonWaiting(string except) => BoonRecharging().Where(key => key != except).Sum(BoonRecharge);

        internal static void BoonRallyPets(float heal, float seconds)
        {
            var me = GameData.PlayerStats?.Myself;
            if (me == null) return;
            foreach (var pet in ActiveCompanions(me).Where(pet => pet != null && pet.Alive && pet.MyStats != null).ToArray())
            {
                pet.MyStats.CurrentHP = Math.Min(pet.MyStats.CurrentMaxHP, pet.MyStats.CurrentHP + Mathf.RoundToInt(pet.MyStats.CurrentMaxHP * heal));
                petFrenzy[pet] = Time.time + seconds;
                KeystoneVisuals.Ring(pet.transform.position + Vector3.up * .8f, 1.2f, KeystoneVisuals.ColorFor("Hunt"));
            }
        }

        internal static int BoonSouls
        {
            get => active != null && ReaverActive ? active.reaverSouls : 0;
            set { if (active != null && ReaverActive && value > active.reaverSouls) active.GainSouls(value - active.reaverSouls); }
        }
        internal static void BoonSpendSouls(int most) => active?.SpendSouls(most);
        internal static int BoonCorruption(Character foe) => active?.CorruptionOn(foe) ?? 0;
        internal static void BoonCorrupt(Character foe, int stacks) => active?.Corrupt(foe, stacks);
        internal static int BoonSunder(Character foe) => active?.SunderStacks(foe) ?? 0;

        internal static void BoonOrbs(int sun, int moon, bool any = false)
        {
            var me = GameData.PlayerStats?.Myself;
            if (active == null || me == null) return;
            if (any) { active.GainConviction(me, GameData.InCombat, CelestialMark.None, sun + moon); return; }
            active.GainConviction(me, GameData.InCombat, SunAspect, sun);
            active.GainConviction(me, GameData.InCombat, MoonAspect, moon);
        }
    }
}
