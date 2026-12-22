using ReaverArt = AscendantRealms.FusionGameplay.ReaverArt;

namespace AscendantRealms
{
    // One look per Reaver art, assembled from vanilla parts: a body animation, a wind-up on the Reaver, a weapon trail
    // or a thrown missile, a circle on the ground, the impact layers and two vanilla sounds (wind-up and impact).
    // Each is chosen for what the spell is called and does, and no two arts share the same impact sound.
    internal static partial class KeystoneVisuals
    {
        internal enum ReaverShapeKind { None, Lance, Chain, Maw }

        internal sealed class ReaverLook
        {
            internal ReaverShapeKind Shape; // a drawn form: the lance, the torment chain or the demon maw
            internal string Anim;          // animator trigger; "Cast" casts with the hands
            internal string Echo;          // a second swing a moment later (twin and echo strikes)
            internal string WindUp;        // effect on the Reaver while it winds up
            internal string Trail;         // weapon trail in front of the Reaver
            internal string Missile;       // thrown at the target
            internal string Drain;         // pulled from the target back into the Reaver
            internal string Ground;        // circle under the target, or under the Reaver for self and area arts
            internal string Aura;          // stays on the Reaver (wards and windows)
            internal string[] Impact = new string[0];
            internal string ChargeSound;   // vanilla spell whose wind-up sound plays
            internal string ImpactSound;   // vanilla spell whose impact sound plays
            internal float GroundScale = 1f, TintAmount = .55f;
        }

        internal static ReaverLook LookOf(ReaverArt art) => art switch
        {
            // ----- Void: quick void-edged cuts and rifts -----
            ReaverArt.VoidEdge => new ReaverLook { Anim = "Special1", WindUp = "Spell_PurpleCharge", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Dark" }, ChargeSound = "Void Touch", ImpactSound = "Void Touch" },
            ReaverArt.RiftCleave => new ReaverLook { Anim = "Cleave", WindUp = "Magic circle 2", Trail = "Sever", Ground = "Magic circle 11",
                GroundScale = 1.4f, Impact = new[] { "DeadExplode" }, ChargeSound = "Ethereal Rending", ImpactSound = "Ethereal Rending" },
            ReaverArt.HexingStrike => new ReaverLook { Anim = "StunStrike", WindUp = "FX_Hex Blue", Trail = "FX_SwordSlash_01",
                Impact = new[] { "FX_Hexagon_01", "Hit Magic3" }, ChargeSound = "Death Stare", ImpactSound = "Death Stare" },
            ReaverArt.Unmaking => new ReaverLook { Anim = "RecklessStrike", WindUp = "Fire_Swirls_FX Blue", Trail = "Sever",
                Impact = new[] { "MagicBlast3", "DarkCircleFX" }, ChargeSound = "Annihilate", ImpactSound = "Annihilate" },
            ReaverArt.NullMantle => new ReaverLook { Anim = "SkillBuff", WindUp = "FX_Hex Blue", Aura = "Magic shield Magic",
                Impact = new[] { "FX_Swirl_Fast_01" }, ChargeSound = "Dark Presence", ImpactSound = "Universe's Will" },
            ReaverArt.Backlash => new ReaverLook { Anim = "StanceChange", WindUp = "Spell_BlueCharge", Ground = "Magic circle Dark",
                GroundScale = 1.5f, Impact = new[] { "Hit Sparks" }, ChargeSound = "Voidblast", ImpactSound = "Voidblast" },
            ReaverArt.WeaveOfRuin => new ReaverLook { Anim = "Cast", WindUp = "FX_Swirl_Fast_01", Missile = "FX_Swirl_Fast_01",
                Impact = new[] { "Debuff 2" }, ChargeSound = "Burning Chains", ImpactSound = "Burning Chains" },
            ReaverArt.Collapse => new ReaverLook { Anim = "Cast", WindUp = "Magic circle 11", Ground = "Magic circle Dark3",
                Impact = new[] { "FX_PowerDraw_01", "Hit Dark" }, ChargeSound = "Aetherstorm", ImpactSound = "Morbidity's Grasp" },
            ReaverArt.VoidLance => new ReaverLook { Anim = "Cast", WindUp = "Spell_PurpleCharge", Shape = ReaverShapeKind.Lance,
                Impact = new[] { "Hit Magic2", "Spell_BlueBlast" }, ChargeSound = "Mithril Shards", ImpactSound = "Focus Pain" },
            ReaverArt.EventHorizon => new ReaverLook { Anim = "Cast", WindUp = "Aether", Ground = "Magic circle Dark2", GroundScale = 1.8f,
                Impact = new[] { "Aether" }, ChargeSound = "Aetherstorm", ImpactSound = "Moonburst" },

            // ----- Shadow: stepping through shadow, marks and executions -----
            ReaverArt.Veilstep => new ReaverLook { Anim = "Special1", WindUp = "FX_Obscura", Trail = "FX_SwordSlash_01",
                Impact = new[] { "FX_Obscura", "Hit Lines" }, ChargeSound = "Obscura", ImpactSound = "Call of the Void" },
            ReaverArt.SeveringAmbush => new ReaverLook { Anim = "RecklessStrike", WindUp = "FX_Obscura", Trail = "Sever",
                Impact = new[] { "Sever", "Hit Red Burst" }, ChargeSound = "Sever", ImpactSound = "Sever", TintAmount = .35f },
            ReaverArt.ReapersMark => new ReaverLook { Anim = "Cast", WindUp = "RedOrbit", Missile = "RedOrbit",
                Impact = new[] { "FX_Curse 1" }, ChargeSound = "Grip of Grief", ImpactSound = "Glimpse of Truth", TintAmount = .3f },
            ReaverArt.FinalCut => new ReaverLook { Anim = "RecklessStrike", WindUp = "Spell_RedCharge", Trail = "Sever",
                Impact = new[] { "Hit 18", "Hit Red Burst" }, ChargeSound = "Funeral Pyre", ImpactSound = "Queen's Bite", TintAmount = .3f },
            ReaverArt.TwinFangs => new ReaverLook { Anim = "Special1", Echo = "MeleeSwing", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Red" }, ChargeSound = "Marsh Rot", ImpactSound = "Marsh Rot", TintAmount = .25f },
            ReaverArt.Shroud => new ReaverLook { Anim = "SkillBuff", WindUp = "FX_Obscura", Aura = "Magic shield Dumb",
                Impact = new[] { "FX_Obscura" }, ChargeSound = "Nightstalker's Finesse", ImpactSound = "Nightstalker's Finesse" },
            ReaverArt.ShadowEcho => new ReaverLook { Anim = "Special1", Echo = "Special1", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Magic" }, ChargeSound = "Tenebris", ImpactSound = "Focus" },
            ReaverArt.SoulRend => new ReaverLook { Anim = "RecklessStrike", Trail = "Sever", Drain = "FX_Sparkle_Orbit_01_Blue",
                Impact = new[] { "Hit Pink", "FX_Absorb" }, ChargeSound = "Mutual Ache", ImpactSound = "Ancient Rending" },

            // ----- Venom: wasting poisons -----
            ReaverArt.AtrophyBlade => new ReaverLook { Anim = "Special1", WindUp = "Spell_GreenCharge", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Poison2", "PoisonSmall" }, ChargeSound = "Atrophy", ImpactSound = "Atrophy", TintAmount = .2f },
            ReaverArt.Wither => new ReaverLook { Anim = "Cast", WindUp = "FX_PoisonCast", Missile = "Spell_GreenCharge", Ground = "Magic circle Venom",
                Impact = new[] { "Hit Poison" }, ChargeSound = "Melting Bones", ImpactSound = "Melting Bones", TintAmount = .2f },

            // ----- Blood: feeding, tides of blood and bargains -----
            ReaverArt.Gorge => new ReaverLook { Anim = "RecklessStrike", WindUp = "RedOrbit", Trail = "FX_SwordSlash_01", Drain = "Spell_RedCharge",
                Impact = new[] { "Hit Red", "Hit Red Burst" }, ChargeSound = "Arterial Decay", ImpactSound = "Arterial Decay", TintAmount = .2f },
            ReaverArt.CrimsonTide => new ReaverLook { Anim = "Cleave", WindUp = "Spell_RedCharge", Ground = "Magic circle Blood", GroundScale = 1.6f,
                Impact = new[] { "Hit Red Burst", "FX_Water_Splash_Cast" }, ChargeSound = "Death's Embrace", ImpactSound = "Death's Embrace", TintAmount = .45f },
            ReaverArt.ReapersAscension => new ReaverLook { Anim = "StanceChange", WindUp = "SummonSpell FX", Ground = "Magic circle Electric",
                Aura = "Fire_Swirls_FX Blue", Impact = new[] { "FX_Sparkle_Orbit_01_Big" }, ChargeSound = "Vithean Frenzy",
                ImpactSound = "Summon: Decayed Fawn", TintAmount = .5f },
            ReaverArt.Devour => new ReaverLook { Anim = "Special1", WindUp = "Fire_Swirls_FX Blue", Shape = ReaverShapeKind.Maw, Drain = "FX_Absorb",
                Impact = new[] { "Hit Dark" }, ChargeSound = "Devour", ImpactSound = "Devour" },
            ReaverArt.BloodPact => new ReaverLook { Anim = "SkillBuff", WindUp = "HeartFX", Ground = "Magic circle Blood", Aura = "RedOrbit",
                Impact = new[] { "HeartCast" }, ChargeSound = "Dark Pact", ImpactSound = "Dark Pact", TintAmount = .3f },
            ReaverArt.Undying => new ReaverLook { Anim = "SkillBuff", WindUp = "RedOrbit", Aura = "Magic shield Pink",
                Impact = new[] { "FX_Sparkle_Orbit_01" }, ChargeSound = "Repel Darkness", ImpactSound = "Lava Coat", TintAmount = .5f },
            ReaverArt.MutualTorment => new ReaverLook { Anim = "Cast", WindUp = "HeartFX", Shape = ReaverShapeKind.Chain,
                Impact = new[] { "Hit Pink" }, ChargeSound = "Mutual Ache", ImpactSound = "Mutual Ache", TintAmount = .45f },
            ReaverArt.DarkRitual => new ReaverLook { Anim = "SkillBuff", WindUp = "DarkCircleFX", Ground = "Magic circle 10",
                Impact = new[] { "FX_PowerDraw_01" }, ChargeSound = "Mana Charge", ImpactSound = "Mana Charge" },
            ReaverArt.EmitVitae => new ReaverLook { Anim = "SkillBuff", WindUp = "HeartFX", Ground = "Magic circle Red", GroundScale = 1.6f,
                Impact = new[] { "PlanarHeal", "FX_Healing" }, ChargeSound = "Gift of Vitae", ImpactSound = "Gift of Vitae", TintAmount = .45f },

            // ----- Grave: heavy blows that break bone and ground -----
            ReaverArt.ReavingArc => new ReaverLook { Anim = "Cleave", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Lines" }, ChargeSound = "Concuss", ImpactSound = "Concuss", TintAmount = .4f },
            ReaverArt.GraveQuake => new ReaverLook { Anim = "StunStrike", Ground = "Magic circle Dark", GroundScale = 1.5f,
                Impact = new[] { "FX_ArtilleryStrike_01", "DeadExplode" }, ChargeSound = "Summon Brute", ImpactSound = "Brax's Fury", TintAmount = .4f },
            ReaverArt.SoulBrand => new ReaverLook { Anim = "Bash", WindUp = "FX_Sparkle_Orbit_01_Blue", Trail = "FX_SwordSlash_01",
                Impact = new[] { "Hit Pink", "FX_Sparkles_Small_01" }, ChargeSound = "Vithean Judgement", ImpactSound = "Vithean Judgement" },
            ReaverArt.Gravebreaker => new ReaverLook { Anim = "StunStrike", Trail = "FX_SwordSlash_01",
                Impact = new[] { "FX_ArtilleryStrike_01", "Hit Sparks" }, ChargeSound = "Moon Bolt", ImpactSound = "Diamond Burst", TintAmount = .35f },
            ReaverArt.MarrowCrush => new ReaverLook { Anim = "RecklessStrike", Trail = "Sever",
                Impact = new[] { "DeadExplode", "Hit Red" }, ChargeSound = "Brax's Fury", ImpactSound = "Collision", TintAmount = .3f },

            // ----- Dread: fear, taunts and wards -----
            ReaverArt.CallOfSuffering => new ReaverLook { Anim = "SkillBuff", WindUp = "HeartFX", Ground = "Magic circle Pink", GroundScale = 1.6f,
                Impact = new[] { "HeartCast" }, ChargeSound = "Call of the Void", ImpactSound = "Affinity for Suffering" },
            ReaverArt.SharedDoom => new ReaverLook { Anim = "Cast", WindUp = "Magic circle 10", Missile = "Spell_PurpleCharge",
                Impact = new[] { "FX_Curse" }, ChargeSound = "Crushing Current", ImpactSound = "Crushing Current" },
            ReaverArt.DreadHowl => new ReaverLook { Anim = "StanceChange", WindUp = "Magic circle Fear Cast", Ground = "Magic circle Fear", GroundScale = 1.6f,
                Impact = new[] { "Wind" }, ChargeSound = "Instill Dread", ImpactSound = "Atonia", TintAmount = .45f },
            ReaverArt.InstillTerror => new ReaverLook { Anim = "Cast", WindUp = "Magic circle Fear Cast", Ground = "Magic circle Fear",
                Impact = new[] { "FX_Mez", "Debuff 3" }, ChargeSound = "Instill Dread", ImpactSound = "Instill Dread" },
            ReaverArt.SoulBarrier => new ReaverLook { Anim = "SkillBuff", WindUp = "FX_Sparkle_Orbit_01_Blue", Aura = "MagicShield",
                Impact = new[] { "FX Gold" }, ChargeSound = "Hardened Skin", ImpactSound = "Hardened Skin" },
            ReaverArt.Atonia => new ReaverLook { Anim = "StunStrike", Ground = "Magic circle Pink Magic", GroundScale = 1.5f,
                Impact = new[] { "FX_StarStunned_02", "MagicBlast2" }, ChargeSound = "Coma", ImpactSound = "Coma" },
            _ => new ReaverLook { Anim = "MeleeSwing", Trail = "FX_SwordSlash_01", Impact = new[] { "Hit Dark" },
                ChargeSound = "Void Touch", ImpactSound = "Void Touch" }
        };
    }
}
