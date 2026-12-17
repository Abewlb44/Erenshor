using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static string PaladinStarKey(PaladinArt art) => "paladin_star_" + (int)art;

        internal static string PaladinStarName(PaladinArt art) => art switch
        {
            PaladinArt.Rampart => "Bash and Brace",
            PaladinArt.Verdict => "Consecrated Edge",
            PaladinArt.Syzygy => "Lingering Moonlight",
            _ => "Sheltering Grace"
        };

        internal static string PaladinStarDescription(PaladinArt art) => art switch
        {
            PaladinArt.Rampart => "A landed Shield Bash wards you for half its damage, up to 3% of your maximum HP, for 5s. Once every 12s.",
            PaladinArt.Verdict => "With a two-handed melee weapon, Celestial Smite follows a landed strike with bonus Magic damage equal to 8% of its hit, up to 4 per character level. Once every 8s.",
            PaladinArt.Syzygy => "Moon Bolt and Moon Bolt II restore 4% of the HP they remove as mana, up to 1% of your maximum mana. Once every 8s. Their Syzygy marks also last 3s longer.",
            _ => "When Minor Healing restores HP, its recipient gains +4 Magic, Elemental, and Poison resistance for 6s. A recipient can gain this protection once every 8s."
        };

        internal bool OwnPaladinStar(PaladinArt art) => PaladinPrototypeActive
            && worldroot.CurrentAtlas.Owned[PaladinConstellations.ArtBranch(art), PaladinConstellations.StarterNode];

        internal int PaladinArtPointsRequired(PaladinArt art) =>
            worldroot.CurrentAtlas.PurchasePath(PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)).Length;

        internal bool UnlockPaladinStar(PaladinArt art) =>
            ChangePaladinAtlas(atlas => atlas.BuyPath(PaladinConstellations.ArtBranch(art), PaladinConstellations.StarterNode));

        private readonly Dictionary<Character, float> paladinGraceReady = new Dictionary<Character, float>();

        private bool PaladinStarReady(PaladinArt art) => OwnPaladinStar(art)
            && (!abilityCooldown.TryGetValue(PaladinStarKey(art), out float ready) || ready <= Time.time);

        private static bool IsCelestialSmite(Skill skill) => skill?.SkillName == "Celestial Smite"
            || skill?.SkillName == "Celestial Smite I" || skill?.SkillName == "Celestial Smite II" || skill?.SkillName == "Celestial Smite III";

        private void ObservePaladinStarterSkill(Skill skill, Character target, int damage)
        {
            var player = GameData.PlayerStats;
            var caster = player.Myself;
            bool celestialSmite = IsCelestialSmite(skill);
            if (damage > 0 && IsCombatNpc(target))
            {
                if (celestialSmite || skill.SkillName is "Shield Bash" or "Stunning Strike")
                    GainConviction(caster, inCombat: true);
                if (celestialSmite && PaladinTargetSurvives(target) && CanApplyNativePaladinMark())
                    ApplyPaladinMark(target, lunar: false, 8f, skill.SkillName);
            }
            if (skill.SkillName == "Shield Bash" && HasPaladinShield && PaladinStarReady(PaladinArt.Rampart)
                && Ward(caster, Math.Min(Pct(player.CurrentMaxHP, 3), damage / 2), 5f, spellName: PaladinStarName(PaladinArt.Rampart)))
                abilityCooldown[PaladinStarKey(PaladinArt.Rampart)] = Time.time + 12f;
            if (IsCelestialSmite(skill) && target.Alive && HasPaladinTwoHander && PaladinStarReady(PaladinArt.Verdict)
                && Hit(caster, target, Math.Min(Pct(damage + (skill.DmgType == GameData.DamageType.Physical
                    ? Mathf.RoundToInt(PaladinIntelligenceDamage(player, GameData.DamageType.Magic)) : 0), 8), 4 * player.Level), type: GameData.DamageType.Magic,
                    spellName: PaladinStarName(PaladinArt.Verdict), masteryScaled: false) > 0)
                abilityCooldown[PaladinStarKey(PaladinArt.Verdict)] = Time.time + 8f;
        }

        private void ObservePaladinStarterHeal(ResolveFrame frame, Character recipient, int restored)
        {
            if (restored > 0 && frame.IsPlayerCast && frame.UsesMana && !frame.Spell.WornEffect
                && Friendly(recipient, frame.Caster)) GainConviction(frame.Caster, GameData.InCombat, CelestialMark.Moon);
            if (restored <= 0 || !frame.IsPlayerCast || !frame.UsesMana || frame.Spell.SpellName != "Minor Healing"
                || recipient == null || !Friendly(recipient, frame.Caster) || !OwnPaladinStar(PaladinArt.Dawnseal)
                || paladinGraceReady.TryGetValue(recipient, out float ready) && ready > Time.time) return;
            paladinGraceReady[recipient] = Time.time + 8f;
            GrantRankResists(recipient, 4, 4, 4, 6f, PaladinStarName(PaladinArt.Dawnseal));
        }
    }
}
