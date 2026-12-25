using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    // Every dungeon dresses its gear as one matching set, built from vanilla parts and one limited palette. The set starts
    // plain and grows heavier, spikier and brighter with the tier, and takes the form of whoever wears it: plate, leather or robes.
    internal static partial class DungeonLoot
    {
        internal enum Garb { Plate, Leather, Robe }

        internal static Garb GarbOf(string className) => className switch
        {
            "Windblade" or "Stormcaller" or "Bard" => Garb.Leather,
            "Arcanist" or "Druid" => Garb.Robe,
            _ => Garb.Plate
        };

        // One look per step: Tiers 1-2, 3-4, 5-6, 7-8 and 9-10. "-" is nothing there.
        private const int LookSteps = 5;
        private static string[] Steps(string names)
        {
            var steps = names.Split(new[] { ' ' }).Select(name => name == "-" ? "" : name).ToArray();
            return steps.Length == LookSteps ? steps : throw new ArgumentException("five steps needed: " + names);
        }

        // The body of a set. Heads, shoulders and capes come from the dungeon, so two dungeons with the same body still look apart.
        private sealed class Cut
        {
            internal readonly Dictionary<int, string[]> Models;
            internal readonly string[] Elbows, Knees;
            internal Cut(string chest, string arms, string bracers, string gloves, string legs, string boots, string elbows, string knees)
            {
                Models = new Dictionary<int, string[]>
                {
                    [7] = Steps(chest), [9] = Steps(arms), [11] = Steps(bracers), [GlovesBase] = Steps(gloves), [10] = Steps(legs), [8] = Steps(boots)
                };
                Elbows = Steps(elbows); Knees = Steps(knees);
            }
        }

        private static readonly Cut[][] Cuts =
        {
            new[] // plate
            {
                new Cut("LeatherShirt4 LightPlate PolishedPlate HeavyPlate4 HeavyPlate", "LeatherSleeve StrappedSleeve PlateSleeve PlateSleeve2 PlateSleeve4",
                    "SmallBracer StrappedBracer MetalBracer PlateBracer ThickPlate", "LeatherHalfGlove StripedGlove FullGlove ArmoredGlove ArmoredGlove",
                    "LeatherPants ChainLegs LightPlateLegs LightPlatedLegs FancyMail", "LeatherBoots StrappedBoot HeavyBoot HeavyBoot FlameBoots", "- - 1 2 3", "- 4 3 5 6"),
                new Cut("LeatherShirt2 PaddedPlate HeavyPlate2 HeavyPlate5 OrnatePlate", "FlatSleeve Armguard PlateSleeve3 PlateSleeve PlateSleeve2",
                    "Wrap2 SmallBracer HeavyBracer ThickPlate BulkyBracer", "LeatherHalfGlove FullGlove ArmoredGlove ArmoredGlove ArmoredGlove",
                    "ReinforcedLeatherPants ChainLegs Legplates LightPlatedLegs LightPlatedLegs", "LeatherBoots LeatherBoots StrappedBoot HeavyBoot HeavyBoot", "- 1 2 4 5", "- 1 5 7 8"),
                new Cut("LeatherTunic Platemail Platemail3 OrnatePlate HeavyPlate4", "LeatherSleeve BandedSleeves PlateSleeve4 PlateSleeve3 PlateSleeve",
                    "Wrap StrappedBracer PlateBracer BulkyBracer ThickPlate", "StripedGlove LeatherHalfGlove FullGlove ArmoredGlove ArmoredGlove",
                    "LeatherPants SimpleLegs RipperLegs Legplates LightPlateLegs", "LeatherBoots LeatherBoots HeavyBoot FlameBoots FlameBoots", "- - 3 1 2", "- 2 4 6 5")
            },
            new[] // leather
            {
                new Cut("LeatherTunic LeatherShirt3 LeatherShirt4 Platemail2 Platemail3", "LeatherSleeve WovenSleeve BandedSleeves StrappedSleeve Armguard",
                    "Wrap Wrap2 StrappedBracer SmallBracer StackedBrace", "LeatherHalfGlove Palmwraps StripedGlove FullGlove FullGlove",
                    "LeatherPants BaggyPants ReinforcedLeatherPants SimpleLegs RipperLegs", "LeatherFootwrap LeatherBoots LeatherBoots StrappedBoot FlameBoots", "- - - 1 3", "- - 4 4 3"),
                new Cut("LeatherShirt2 LeatherShirt5 OpenShirt LeatherShirt3 Platemail", "FlatSleeve LeatherSleeve WovenSleeve2 BandedSleeves StrappedSleeve",
                    "ClothBracer Wrap SmallBracer StackedBrace StrappedBracer", "Palmwraps LeatherHalfGlove PlainGlove StripedGlove FullGlove",
                    "Pants1 LeatherPants SimpleLegs ReinforcedLeatherPants Halfwrap", "LeatherFootwrap LeatherFootwrap StrappedBoot LeatherBoots FlameBoots", "- - 1 1 2", "- - 4 3 4")
            },
            new[] // robes
            {
                new Cut("ClothShirt LeatherDoublet LeatherShirt6 CrossShirt LeatherShirt6", "ClothSleeves WovenSleeve BaggySleeve BaggySleeve BaggySleeve",
                    "ClothBracer ClothBracer Wrap2 SmallBracer SmallBracer", "ClothGloves ClothGloves WorkGlove PlainGlove PlainGlove",
                    "ClothPants TailedLegs ClothPants TailedLegs ClothPants3", "ClothShoes ClothWrap ClothWrap2 ClothWrap2 ClothWrap2", "- - - - -", "- - - - -"),
                new Cut("ClothShirt OpenShirt CrossShirt StripedPlate OpenShirt", "ClothSleeves BaggySleeve WovenSleeve2 BaggySleeve BaggySleeve",
                    "ClothBracer Wrap ClothBracer SmallBracer StackedBrace", "ClothGloves WorkGlove ClothGloves PlainGlove PlainGlove",
                    "ClothPants TailedLegs Tripants ClothPants3 TailedLegs", "ClothShoes ClothShoes ClothWrap ClothWrap2 ClothWrap2", "- - - - -", "- - - - -")
            }
        };

        internal sealed class Theme
        {
            internal int[] Cut;                 // which body, by garb
            internal string[][] Heads, Shoulders, Capes; // by garb
            internal Dictionary<int, string[]> Weapons;
            // Colours at Tiers 1, 5 and 10; the tiers between are blended.
            internal Color[] Cloth, Trim, Metal, MetalTrim, MetalDark, Leather, Strap;
            internal Color Energy;
        }

        private static Color Shade(int hex) => new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f);

        // Colours are given at Tiers 5 and 10. Tier 1 is the same set gone dull: worn, dusty, not yet itself.
        private static Theme Dress(int energy, (int Five, int Ten) cloth, (int Five, int Ten) trim, (int Five, int Ten) metal, (int Five, int Ten) leather,
            (int Cut, string Heads, string Shoulders, string Capes) plate, (int Cut, string Heads, string Shoulders, string Capes) hide, (int Cut, string Heads, string Shoulders, string Capes) robe,
            string swords, string greatblades, string shields, string daggers)
        {
            Color[] Worn((int Five, int Ten) pair, int dull, float share) => new[] { Color.Lerp(Shade(pair.Five), Shade(dull), share), Shade(pair.Five), Shade(pair.Ten) };
            Color[] Mix(Color[] one, Color[] other, params float[] share) => one.Select((color, index) => Color.Lerp(color, other[index], share[index % share.Length])).ToArray();
            var fabric = Worn(cloth, 0x5C5850, .55f); var edge = Worn(trim, 0x625A4C, .7f); var plates = Worn(metal, 0x66645F, .7f); var hides = Worn(leather, 0x57432F, .6f);
            return new Theme
            {
                Energy = Shade(energy), Cloth = fabric, Trim = edge, Metal = plates, Leather = hides,
                // Large plates carry this one, so it stays between the metal and the bright edge.
                MetalTrim = Mix(edge, plates, .45f, .3f, .65f), MetalDark = Mix(plates, Enumerable.Repeat(Color.black, 3).ToArray(), .62f), Strap = Mix(hides, fabric, .4f),
                Cut = new[] { plate.Cut, hide.Cut, robe.Cut },
                Heads = new[] { Steps(plate.Heads), Steps(hide.Heads), Steps(robe.Heads) },
                Shoulders = new[] { Steps(plate.Shoulders), Steps(hide.Shoulders), Steps(robe.Shoulders) },
                Capes = new[] { Steps(plate.Capes), Steps(hide.Capes), Steps(robe.Capes) },
                Weapons = new Dictionary<int, string[]> { [0] = Steps(swords), [TwoHandedBase] = Steps(greatblades), [ShieldBase] = Steps(shields), [DaggerBase] = Steps(daggers) }
            };
        }

        // Made on first use: blending the colours needs the running game, and the tables are also read without it.
        private static Dictionary<string, Theme> themes;
        private static Dictionary<string, Theme> Themes => themes ??= new Dictionary<string, Theme>
        {
            // A drowned fortress: navy and brass, then black plate lit by the deep.
            ["Krakengard"] = Dress(0x3FF0DA, (0x1F4468, 0x0C1A2B), (0x8A6A34, 0x2FD6C4), (0x6A7885, 0x222D39), (0x46342A, 0x1A1E26),
                (0, "LeatherHelm MetalHelm SquareHelm MetalMask3 WingedHelm", "14 20 4 19 7", "ClothCloak NarrowCape Cape2 AngledCape Tricape"),
                (0, "LeatherHelm RoundHood BanditMask SmallTricornerFeather SkysearedHood", "- 15 14 20 7", "ClothCloak NarrowCape PointedCape Cape2 Tricape"),
                (0, "Headwrap RoundHood LeatherHelm RoundHood Crown", "- - 13 12 6", "ClothCloak ClothCloak FullCape Cape2 Tricape"),
                "WornLongsword Longsword2 AnointedSword SeaBlade RipperSword1", "Greatsword GiantCutlass BraxBlade GiantCutlass Parallax", "Buckler KiteShield KiteShield2 CarapaceShield DuskenShield", "Dagger SmallKnife MithrilShort BigDagger SpectralDagger"),
            // Candlelit crypt keepers: ash grey and old silver, then black silk edged in candle gold.
            [IslandTombScene] = Dress(0xFFD98A, (0x4B4A52, 0x1B1A21), (0x8C8470, 0xE6BE6A), (0x7C7D80, 0x3A3A42), (0x3E3833, 0x201D1E),
                (2, "LeatherHelm SquareHelm BeakedMask MetalMask EventideHelm", "14 1 0 11 6", "ClothCloak TornCape NarrowCape FullCape FullCape"),
                (1, "Headwrap RoundHood BanditMask PlagueMask PlagueMask", "- 15 13 13 10", "ClothCloak TornCape TornCape PointedCape Tricape"),
                (1, "Headwrap RoundHood RoundHood LeatherHelm RoundHood", "- - - 13 10", "ClothCloak TornCape FullCape FullCape Tricape"),
                "Shortsword WornLongsword Longsword2 StoneLongsword RipperSword2", "Greatsword Greatsword BraxBlade ReaverSword BraxBlade2", "Buckler Griefwarden Runeshield KiteShield2 Hopewarden", "Dagger SmallKnife Fang ObsidianEdge Coup"),
            // Diggers in old bone: ivory over dried blood, horned and raw.
            [BonepitsScene] = Dress(0xFF3B3B, (0x5A2E28, 0x3A0F12), (0x9C8A66, 0xC22A2A), (0xB3A587, 0xD2C5A2), (0x553A28, 0x2C1A15),
                (1, "LeatherHelm BeakedMask SquareHelm StripedMask AzynthianMask", "15 2 5 2 5", "ClothCloak TornCape LayerCape TornCape Ribs"),
                (0, "LeatherHelm BanditMask WolfHood BearHood AzynthianMask", "- 14 14 5 5", "ClothCloak TornCape LayerCape TornCape Ribs"),
                (1, "Headwrap RoundHood WolfHood RoundHood AzynthianMask", "- - 14 9 5", "ClothCloak TornCape TornCape LayerCape TornCape"),
                "Shortsword Hook JaggedCurve Traitor AzynthiSword", "Greatsword GiantCutlass ReaverSword TarnishedHalberd ReaverSword", "Buckler HideShield BraxShield KiteShield3 EntShield", "Fang SmallKnife Fang BigDagger AzynthianDagger"),
            // The brood under the spine: chitin green over burrow violet, dripping venom.
            ["Underspine"] = Dress(0x8CFF3E, (0x3D3350, 0x1E1730), (0x6F7F3A, 0x8FE03A), (0x5E6B4C, 0x2C3B26), (0x3C3340, 0x1D1A26),
                (2, "LeatherHelm MetalHelm MetalMask2 OrnateMask BeakedMask", "14 3 7 9 7", "ClothCloak NarrowCape LayerCape AngledCape Shell"),
                (1, "RoundHood BanditMask BanditMask PlagueMask PlagueMask", "- 15 9 7 7", "ClothCloak LayerCape LayerCape AngledCape Shell"),
                (1, "Headwrap RoundHood SwampHat RoundHood AzynthianMask", "- - 13 9 9", "ClothCloak ClothCloak LayerCape PointedCape Tricape"),
                "Shortsword Hook JaggedCurve FungalLong FungalLong", "Greatsword GiantCutlass BraxBlade FungalGreat FungalGreat", "Buckler BarkShield HideShield TwilightShield EntShield", "Dagger Fang ThornedBranch ObsidianEdge Messenger"),
            // Forgotten vintners: wine red and tarnished copper in the dark.
            ["Undercity"] = Dress(0xFF5C8A, (0x5B2338, 0x2E0F20), (0x8C5F3C, 0xD9835A), (0x7A6256, 0x4A2F2E), (0x4A3226, 0x2A1A18),
                (1, "LeatherHelm SquareHelm MetalMask MetalMask2 MetalMask", "15 14 0 13 12", "ClothCloak TornCape NarrowCape Cape2 FullCape"),
                (1, "SwampHat SwampHat SmallTricornerFeather TricornerFeather TricornerFeather", "- - 15 13 20", "ClothCloak TornCape NarrowCape PointedCape Cape2"),
                (0, "Headwrap SwampHat RoundHood SwampHat Crown", "- - - 13 12", "ClothCloak TornCape ClothCloak Cape2 Tricape"),
                "Shortsword WornLongsword Hook Advisor SivakayanSword", "Greatsword TarnishedHalberd GiantCutlass ReaverSword DiamondClaymore", "Buckler BarkShield BraxShield KiteShield3 KiteShield3", "SmallKnife Dagger Hanger BigDagger Hanger"),
            // Deep miners: raw stone and soot, with molten ore showing through.
            ["Elderstone"] = Dress(0xFF8A2A, (0x4A4038, 0x2A2320), (0x9A6A32, 0xF08A2C), (0x77726A, 0x45403C), (0x553C26, 0x33241A),
                (1, "LeatherHelm BeakedMask SquareHelm BeakedMask SquareHelm", "14 0 11 19 18", "Pack2 ClothCloak NarrowCape ClothCloak Cape2"),
                (0, "LeatherHelm LeatherHelm SwampHat BanditMask BearHood", "- 14 15 2 0", "Pack2 Pack2 ClothCloak LayerCape Cape2"),
                (0, "Headwrap LeatherHelm RoundHood LeatherHelm Crown", "- - 15 0 11", "Pack2 ClothCloak ClothCloak Cape2 Tricape"),
                "Hatchet Shortsword StoneLongsword StoneLongsword SivakayanSword", "Greatsword BigHammer BraxBlade LargeMace BraxBlade2", "Buckler Mudshield Runeshield BraxShield SivakayanShield", "Dagger SmallKnife Dagger OrnateDagger OrnateDagger"),
            // Rift walkers: torn black over void violet.
            ["RipperPortal"] = Dress(0xB05CFF, (0x35245A, 0x140C26), (0x6A5A8C, 0xA050F0), (0x57556A, 0x1F1C2C), (0x322A40, 0x15121E),
                (0, "LeatherHelm MetalHelm OrnateMask MetalMask2 EventideHelm", "15 16 4 9 9", "ClothCloak TornCape AngledCape TornCape TornCape"),
                (0, "RoundHood BanditMask BanditMask SkysearedHood SkysearedHood", "- 15 16 9 7", "ClothCloak TornCape AngledCape AngledCape AngledCape"),
                (0, "Headwrap RoundHood RoundHood SkysearedHood SkysearedHood", "- - 13 10 9", "ClothCloak TornCape FullCape AngledCape Tricape"),
                "WornLongsword Hook JaggedCurve Graceblade KilkaySword", "Greatsword Halberd BraxBlade FateSword Moonmaker", "Buckler Griefwarden PurpleKite MagusShield Provoker", "Dagger SmallKnife ObsidianEdge Derision Derision"),
            // The unbroken hold: slate steel under a burgundy banner.
            ["Rockshade"] = Dress(0xA9C4FF, (0x5E2430, 0x3E1020), (0x8E98A6, 0xC3D0E2), (0x6B7480, 0x4B5666), (0x3F362F, 0x24232A),
                (0, "LeatherHelm MetalHelm MetalMask3 OrnateMask MetalMask3", "14 20 19 18 6", "ClothCloak NarrowCape Cape2 WideCape Tricape"),
                (0, "LeatherHelm RoundHood BanditMask RoundHood MetalHelm", "- 15 20 13 1", "ClothCloak NarrowCape PointedCape Cape2 Cape2"),
                (1, "Headwrap LeatherHelm RoundHood RoundHood Crown", "- - 13 20 6", "ClothCloak NarrowCape FullCape Cape2 Tricape"),
                "WornLongsword Longsword2 WornLongsword RipperSword2 Frostmaker", "Greatsword Greatsword Halberd2 Greatsword ReaverSword", "Buckler KiteShield KiteShield2 KiteShield3 KiteShield3", "Dagger Dagger SmallKnife MithrilShort Coup"),
            // A garden over graves: deep moss with blossom pink.
            ["BloomingSepulcher"] = Dress(0xFF8FD0, (0x35523A, 0x173322), (0xA4688A, 0xFF86C4), (0x77856F, 0x3E5442), (0x4B3B2C, 0x2A241E),
                (2, "LeatherHelm MetalHelm MetalMask MetalMask3 OrnateMask", "15 0 12 10 6", "ClothCloak NarrowCape LayerCape Cape2 Tricape"),
                (1, "RoundHood RoundHood SmallTricornerFeather WolfHood TricornerFeather", "- 15 13 12 10", "ClothCloak LayerCape LayerCape PointedCape Cape2"),
                (0, "Headwrap RoundHood SwampHat RoundHood Crown", "- - 13 12 10", "ClothCloak LayerCape FullCape Cape2 Tricape"),
                "Shortsword WornLongsword Bramble ReaperRegrowth ReaperRegrowth", "Greatsword GiantCutlass Willow FungalGreat DiamondClaymore", "Buckler BarkShield NaturesWill NaturesWill InfinityShard", "Dagger ThornedBranch ThornedBranch Messenger Corruptor"),
            // Pilgrims made saints: white and gold, winged.
            ["VitheosEnd"] = Dress(0xFFE27A, (0x8A8470, 0xD8D2C0), (0xB08A3C, 0xF2C24A), (0xA3A4A0, 0xDAD9D2), (0x6A5238, 0x7A5A34),
                (0, "LeatherHelm MetalHelm OrnateMask OrnateMask RadiantHelm", "14 20 0 18 6", "ClothCloak NarrowCape Cape2 PointedCape AssassinsBane"),
                (0, "Headwrap RoundHood LeatherHelm MetalHelm WingedHelm", "- 15 20 0 1", "ClothCloak ClothCloak Cape2 PointedCape Tricape"),
                (0, "Headwrap RoundHood LeatherHelm RoundHood Crown", "- - 13 12 6", "ClothCloak ClothCloak FullCape Cape2 Tricape"),
                "WornLongsword Longsword2 AnointedSword AnointedSword DecidingBlade", "Greatsword Greatsword Halberd2 Greatsword BraxBlade2", "Buckler KiteShield KiteShield2 Hopewarden Hopewarden", "Dagger MithrilShort OrnateDagger Ovation Coup"),
            // Under the tomb the ice is black: midnight steel, blue at the heart.
            ["ShiveringTomb2"] = Dress(0x5FB8FF, (0x26365A, 0x0D1530), (0x6E8FB0, 0x5CB4FF), (0x59687E, 0x1C2740), (0x2F3440, 0x141822),
                (2, "LeatherHelm MetalHelm MetalMask2 EventideHelm EventideHelm", "15 4 7 9 6", "ClothCloak TornCape AngledCape TornCape Tricape"),
                (0, "RoundHood BanditMask WolfHood SkysearedHood SkysearedHood", "- 15 16 9 7", "ClothCloak LayerCape LayerCape AngledCape AngledCape"),
                (1, "Headwrap RoundHood RoundHood SkysearedHood Crown", "- - 13 9 9", "ClothCloak TornCape FullCape AngledCape Tricape"),
                "WornLongsword Frostmaker SeaBlade SpectralSword RipperSword1", "Greatsword Halberd GiantCutlass BraxBlade Parallax", "Buckler Griefwarden MeteorSlab GlassShield DiamondShield", "Dagger MithrilShort OrnateDagger2 SpectralDagger PlanarSpear"),
            // The frozen crown: hoarfrost white over pale blue.
            ["ShiveringTomb"] = Dress(0xCFF6FF, (0x7F9DB0, 0xB4D2E0), (0x9FB6C2, 0xE8FBFF), (0xA6B4BD, 0xD6E6EE), (0x5D6A74, 0x6E8796),
                (0, "LeatherHelm MetalHelm MetalMask MetalMask2 WingedHelm", "14 20 4 7 6", "ClothCloak NarrowCape LayerCape AngledCape FullCape"),
                (1, "RoundHood WolfHood WolfHood BanditMask WingedHelm", "- 15 14 4 7", "ClothCloak LayerCape LayerCape LayerCape Cape2"),
                (1, "Headwrap RoundHood RoundHood LeatherHelm Crown", "- - 13 13 9", "ClothCloak LayerCape FullCape FullCape Tricape"),
                "WornLongsword Longsword2 Frostmaker RipperSword2 DecidingBlade", "Greatsword Greatsword Halberd2 GiantCutlass Parallax", "Buckler Griefwarden Griefwarden DiamondShield DiamondShield", "Dagger MithrilShort MithrilShort Coup PlanarSpear"),
            // The grotto that glows: indigo caps, spore green light.
            ["Glowmere"] = Dress(0x7CFFB0, (0x3A3A72, 0x1E1C48), (0x4E9A82, 0x6CF5A8), (0x5B6E80, 0x2F4258), (0x3E3A4C, 0x221F36),
                (1, "LeatherHelm MetalHelm OrnateMask MetalMask MetalMask2", "15 14 0 12 18", "ClothCloak ClothCloak Cape2 FullCape Tricape"),
                (1, "SwampHat SwampHat RoundHood SwampHat SwampHat", "- - 13 12 10", "ClothCloak LayerCape NarrowCape Cape2 Cape2"),
                (1, "SwampHat SwampHat RoundHood SwampHat Crown", "- - 13 13 12", "ClothCloak LayerCape Cape2 Cape2 Tricape"),
                "Shortsword WornLongsword FungalLong SeaBlade FungalLong", "Greatsword GiantCutlass FungalGreat FungalGreat FungalGreat", "Buckler BarkShield MagusShield CarapaceShield CarapaceShield", "Dagger ThornedBranch OrnateDagger2 Messenger SpectralDagger"),
            // Fernalla's wild hunt: bark, leaf and antler gold.
            ["FernallaPortal"] = Dress(0x9CFF5A, (0x3F6A34, 0x1F4A26), (0x9A7F3A, 0xD8C04A), (0x7D7456, 0x5A5A38), (0x5A3E24, 0x3A2816),
                (2, "LeatherHelm MetalHelm OrnateMask MetalHelm RadiantHelm", "15 14 8 17 8", "ClothCloak LayerCape LayerCape Cape2 LayerCape"),
                (0, "RoundHood WolfHood WolfHood BearHood BearHood", "- 15 8 8 8", "ClothCloak LayerCape LayerCape LayerCape LayerCape"),
                (1, "Headwrap RoundHood WolfHood BearHood BearHood", "- - 15 8 8", "ClothCloak LayerCape LayerCape LayerCape Tricape"),
                "Shortsword Bramble Bramble ReaperRegrowth FungalLong", "Greatsword GiantCutlass Willow Willow FungalGreat", "Buckler BarkShield BarkShield NaturesWill NaturesWill", "Dagger ThornedBranch ThornedBranch Fang Messenger"),
            // Lake bottom: black water and living coral.
            ["Abyssal"] = Dress(0xFF7F5C, (0x243848, 0x0E1820), (0x9A5A48, 0xFF7A58), (0x5A6A6C, 0x24343A), (0x3A332E, 0x1A1B1E),
                (2, "LeatherHelm MetalHelm BeakedMask MetalMask2 StripedMask", "15 3 7 5 7", "ClothCloak TornCape LayerCape TornCape Shell"),
                (0, "SwampHat RoundHood BanditMask BanditMask AzynthianMask", "- 15 9 7 5", "ClothCloak TornCape LayerCape Shell Shell"),
                (0, "Headwrap SwampHat RoundHood RoundHood AzynthianMask", "- - 13 9 9", "ClothCloak TornCape LayerCape TornCape Tricape"),
                "Shortsword Hook Waveblade AstralCurvesword SivakayanSword", "Greatsword GiantCutlass GiantCutlass BraxBlade Parallax", "Buckler CarapaceShield CarapaceShield GlassShield InfinityShard", "Dagger Fang Hanger BigDagger AzynthianDagger"),
            // Wardens of the falls: sky blue, white water, bright silver.
            ["PrielPlateau"] = Dress(0x7FD8FF, (0x3E7FA8, 0x2B6FB0), (0xB8C8D2, 0xF2FAFF), (0x98A8B4, 0xB4CCDC), (0x5A5048, 0x4A5260),
                (0, "LeatherHelm MetalHelm MetalHelm OrnateMask WingedHelm", "14 20 1 19 18", "ClothCloak NarrowCape Cape2 WideCape Tricape"),
                (1, "Headwrap RoundHood SmallTricornerFeather TricornerFeather WingedHelm", "- 15 20 1 16", "ClothCloak NarrowCape PointedCape Cape2 Cape2"),
                (0, "Headwrap RoundHood LeatherHelm RoundHood Crown", "- - 13 13 10", "ClothCloak ClothCloak FullCape Cape2 Tricape"),
                "WornLongsword Longsword2 SeaBlade AstralCurvesword RipperSword1", "Greatsword Halberd Greatsword GiantCutlass Parallax", "Buckler Griefwarden Griefwarden DiamondShield DuskenShield", "Dagger MithrilShort OrnateDagger2 Muse Muse"),
            // The empire that would not die: black iron, ember crimson, burnished gold.
            ["Braxonia"] = Dress(0xFF5E1F, (0x7A2A1E, 0x4A0E10), (0xA9813A, 0xE8A236), (0x6E6560, 0x2E2A2C), (0x4A3022, 0x241817),
                (0, "LeatherHelm MetalHelm MetalHelm StripedMask RadiantHelm", "14 20 11 17 18", "ClothCloak NarrowCape Cape2 WideCape CallToArms"),
                (0, "LeatherHelm BanditMask MetalHelm RoundHood MetalHelm", "- 14 20 2 4", "ClothCloak TornCape PointedCape Cape2 Cape2"),
                (0, "Headwrap RoundHood LeatherHelm ThaumicHood Crown", "- - 13 12 6", "ClothCloak TornCape FullCape Cape2 Tricape"),
                "Shortsword WornLongsword SivakayanSword Advisor AzynthiSword", "Greatsword Halberd2 BraxBlade BraxBlade BraxBlade2", "Buckler BraxShield BraxShield KiteShield3 SivakayanShield", "Dagger SmallKnife BigDagger OrnateDagger AzynthianDagger"),
            // Inside the maw: raw hide and teeth, wet with acid.
            ["Jaws"] = Dress(0xD2FF3A, (0x6A3440, 0x451726), (0x8E8A48, 0xC4EC3C), (0xA09478, 0x7A6A5C), (0x5E3430, 0x34191C),
                (2, "LeatherHelm BeakedMask MetalMask2 AzynthianMask AzynthianMask", "15 5 5 17 17", "ClothCloak TornCape TornCape Ribs TornCape"),
                (1, "RoundHood WolfHood WolfHood BearHood AzynthianMask", "- 14 5 8 17", "ClothCloak TornCape LayerCape Ribs TornCape"),
                (1, "Headwrap RoundHood BanditMask AzynthianMask AzynthianMask", "- - 9 5 17", "ClothCloak TornCape TornCape LayerCape Tricape"),
                "Hook JaggedCurve JaggedCurve AzynthiSword FungalLong", "GiantCutlass Halberd ReaverSword ReaverSword FungalGreat", "Buckler HideShield KiteShield3 EntShield EntShield", "Fang Fang Fang BigDagger Messenger"),
            // A quiet refuge: cream, jade and soft gold.
            ["StowawayPortal"] = Dress(0xB8FFC8, (0x5E8C78, 0x2F7A64), (0xB49C62, 0xE6D28C), (0xA5A698, 0xCFCDB8), (0x6B5740, 0x5E4C38),
                (1, "LeatherHelm MetalHelm OrnateMask MetalMask WingedHelm", "14 20 1 20 11", "ClothCloak ClothCloak Cape2 FullCape BackPlate"),
                (1, "Headwrap RoundHood RoundHood BanditMask TricornerFeather", "- - 13 20 20", "ClothCloak ClothCloak PointedCape FullCape Cape2"),
                (0, "Headwrap Headwrap RoundHood RoundHood Crown", "- - - 13 13", "ClothCloak ClothCloak FullCape FullCape Tricape"),
                "WornLongsword Longsword2 AnointedSword RipperSword2 DecidingBlade", "Greatsword Greatsword Halberd2 Greatsword FungalGreat", "Buckler KiteShield Griefwarden KiteShield2 Hopewarden", "Dagger MithrilShort OrnateDagger Gambit Gambit"),
            // The last light: dusk indigo with a sunset edge.
            ["DuskenPortal"] = Dress(0xFF9A5A, (0x46366E, 0x241A4C), (0xB8745A, 0xFF9450), (0x6E6480, 0x3A3156), (0x40303A, 0x241A2C),
                (0, "LeatherHelm MetalHelm MetalMask3 OrnateMask RadiantHelm", "14 16 12 10 6", "ClothCloak NarrowCape Cape2 PointedCape Tricape"),
                (0, "RoundHood BanditMask SmallTricornerFeather BanditMask TricornerFeather", "- 15 13 16 7", "ClothCloak NarrowCape PointedCape AngledCape Cape2"),
                (1, "Headwrap RoundHood RoundHood SwampHat Crown", "- - 13 12 10", "ClothCloak ClothCloak FullCape Cape2 Tricape"),
                "WornLongsword Longsword2 Graceblade KilkaySword AzynthiSword", "Greatsword Halberd FateSword FateSword Moonmaker", "Buckler Griefwarden PurpleKite TwilightShield Provoker", "Dagger SmallKnife Derision OrnateDagger Derision"),
            // Raid: the goddess of the willow. Living emerald and pale gold, blossoming.
            ["PlaneOfFernalla"] = Dress(0x5CFFA0, (0x1F6A4A, 0x0C4A34), (0xC8B25A, 0xFFE58A), (0x6E8A6A, 0x3C6E58), (0x5C4428, 0x3A2A18),
                (2, "MetalHelm OrnateMask MetalHelm RadiantHelm WingedHelm", "14 8 12 17 8", "NarrowCape LayerCape Cape2 FullCape Tricape"),
                (1, "RoundHood WolfHood TricornerFeather BearHood WingedHelm", "15 13 8 12 8", "NarrowCape LayerCape PointedCape LayerCape Tricape"),
                (0, "RoundHood LeatherHelm RoundHood Crown RadiantHelm", "- 13 12 8 8", "LayerCape FullCape LayerCape FullCape Tricape"),
                "WornLongsword Bramble FungalLong ReaperRegrowth ReaperRegrowth", "GiantCutlass Willow FungalGreat DiamondClaymore DiamondClaymore", "BarkShield NaturesWill NaturesWill InfinityShard InfinityShard", "ThornedBranch ThornedBranch Messenger Corruptor Corruptor"),
            // Raid: the moon herself. Midnight silk, silver plate and starlight.
            ["PlaneOfSoluna"] = Dress(0xBFD4FF, (0x2A3270, 0x10143E), (0xB8C4E6, 0xF0F6FF), (0x8E9AC0, 0xC6D2F0), (0x3A3A58, 0x20203A),
                (1, "MetalHelm MetalMask OrnateMask EventideHelm WingedHelm", "20 10 1 16 18", "NarrowCape AngledCape Cape2 FullCape Tricape"),
                (1, "RoundHood SkysearedHood BanditMask SkysearedHood WingedHelm", "15 20 16 10 18", "NarrowCape AngledCape PointedCape AngledCape Tricape"),
                (1, "RoundHood RoundHood SkysearedHood Crown Crown", "- 13 10 16 18", "ClothCloak FullCape AngledCape FullCape Tricape"),
                "Longsword2 AstralCurvesword SpectralSword Graceblade KilkaySword", "Halberd FateSword Moonmaker FateSword Moonmaker", "Griefwarden MagusShield GlassShield DiamondShield DiamondShield", "MithrilShort OrnateDagger2 SpectralDagger Muse SpectralDagger"),
            // Raid: the lord of elements. Obsidian split by fire, frost at the edge.
            ["PlaneOfBrax"] = Dress(0xFF4A1A, (0x5A1E3A, 0x2A0A24), (0x4AA8D8, 0x58E0FF), (0x54454C, 0x1E181E), (0x40282A, 0x1C1014),
                (2, "MetalHelm StripedMask OrnateMask MetalMask2 RadiantHelm", "4 11 17 9 19", "TornCape AngledCape Cape2 CallToArms CallToArms"),
                (0, "BanditMask MetalHelm SkysearedHood AzynthianMask SkysearedHood", "15 4 17 9 19", "TornCape AngledCape AngledCape Cape2 Tricape"),
                (1, "RoundHood ThaumicHood SkysearedHood ThaumicHood Crown", "- 13 9 17 19", "TornCape FullCape AngledCape FullCape Tricape"),
                "Shortsword SivakayanSword Frostmaker RipperSword1 AzynthiSword", "Halberd2 BraxBlade ReaverSword BraxBlade2 BraxBlade2", "BraxShield KiteShield3 MeteorSlab SivakayanShield MeteorSlab", "SmallKnife BigDagger OrnateDagger PlanarSpear PlanarSpear"),
            // Raid: the endless legion. Parade crimson, polished steel and victor's gold.
            ["PlaneOfVitheo"] = Dress(0xFFD24A, (0xA02A2A, 0x7E1218), (0xD8A83C, 0xFFD45A), (0xB0B4BC, 0xE4E6EA), (0x6A3A24, 0x4A2418),
                (0, "MetalHelm MetalHelm RadiantHelm WingedHelm WingedHelm", "20 19 18 1 6", "NarrowCape Cape2 WideCape CallToArms AssassinsBane"),
                (0, "MetalHelm RoundHood WingedHelm TricornerFeather RadiantHelm", "20 15 1 19 6", "NarrowCape PointedCape Cape2 PointedCape AssassinsBane"),
                (0, "LeatherHelm RoundHood Crown RadiantHelm Crown", "- 20 13 18 6", "NarrowCape FullCape Cape2 FullCape AssassinsBane"),
                "Longsword2 AnointedSword RipperSword2 AnointedSword DecidingBlade", "Greatsword Halberd2 Parallax Halberd2 Parallax", "KiteShield KiteShield2 Hopewarden KiteShield2 Hopewarden", "MithrilShort OrnateDagger Ovation Coup Ovation")
        };

        private static Theme ThemeOf(DungeonTable table) => Themes.TryGetValue(table.Scene, out var theme) ? theme : null;

        private static Color ByTier(Color[] shades, int tier) => tier <= 5 ? Color.Lerp(shades[0], shades[1], (tier - 1) / 4f) : Color.Lerp(shades[1], shades[2], (tier - 5) / 5f);

        private static readonly Dictionary<string, Item> ModelOwners = new Dictionary<string, Item>();
        private static readonly Dictionary<string, (DungeonTable Table, int Tier, int Gear)> Themed = new Dictionary<string, (DungeonTable, int, int)>();
        private static readonly Dictionary<(string, Garb), Item> GarbCopies = new Dictionary<(string, Garb), Item>();

        // A vanilla item that wears this model: proof that the game has it for both body types.
        private static Item ModelOwner(string model)
        {
            if (ModelOwners.TryGetValue(model, out var owner)) return owner;
            return ModelOwners[model] = currentDatabase.ItemDB.FirstOrDefault(item => item != null && !string.IsNullOrEmpty(item.Id) && !GeneratedId(item.Id)
                && item.EquipmentToActivate == model);
        }

        private static readonly string[] Chainblades = Steps("Hook JaggedCurve Waveblade Whipsword Whipsword");

        // Vanilla has only two true staves, so the grander ones borrow a pole that suits the light of the set.
        private static string StaffOf(Color energy, int step) => step switch
        {
            0 => "Staff",
            1 => "Pathfinder's Staff",
            2 => "Stirrer",
            3 => Warm(energy) ? "LampStaff" : "Stirrer",
            _ => Warm(energy) ? "FlamingStaff" : "GhostStaff"
        };
        private static bool Warm(Color energy) => energy.r >= energy.g && energy.r > energy.b;

        private static bool ApplyTheme(Item item, DungeonTable table, int visualTier, int gear, Item template, int entry)
        {
            var theme = ThemeOf(table);
            if (theme == null) return false;
            Themed[item.Id] = (table, visualTier, gear);
            if (theme.Weapons.TryGetValue(gear, out var weapons) && ModelOwner(weapons[(visualTier - 1) / 2]) is Item owner) item.EquipmentToActivate = owner.EquipmentToActivate;
            else if (gear == 3) item.EquipmentToActivate = ModelOwner(Chainblades[(visualTier - 1) / 2])?.EquipmentToActivate ?? item.EquipmentToActivate;
            else if (gear == 5) item.EquipmentToActivate = ModelOwner(StaffOf(theme.Energy, (visualTier - 1) / 2))?.EquipmentToActivate ?? item.EquipmentToActivate;
            else if (Category(gear) == 0)
            {
                // Bows, wands and lutes: plain models at the low tiers, the grandest at the top, and the dungeons spread over them.
                var donors = Donors(gear, template).OrderBy(donor => donor.ItemLevel).ThenBy(donor => donor.Id, StringComparer.Ordinal).ToArray();
                int span = Math.Min(donors.Length, Math.Max(5, donors.Length / 2));
                if (donors.Length > 0) item.EquipmentToActivate = donors[(donors.Length - span) * (visualTier - 1) / 9
                    + (Array.IndexOf(Tables, table) * 3 + visualTier + (IsAttuned(entry) ? 1 + (entry - AttunedEntry) % 16 : 0)) % span].EquipmentToActivate;
            }
            // Attuned pieces keep the set's shape and carry their attunement in the trim.
            var energy = IsAttuned(entry) ? GlowColors[(entry - AttunedEntry) % 16] : theme.Energy;
            Color Tinted(Color[] shades) => IsAttuned(entry) ? Color.Lerp(ByTier(shades, visualTier), energy, .65f) : ByTier(shades, visualTier);
            item.ItemPrimaryColor = ByTier(theme.Cloth, visualTier);
            item.ItemSecondaryColor = Tinted(theme.Trim);
            item.ItemMetalPrimary = ByTier(theme.Metal, visualTier);
            item.ItemMetalSecondary = Tinted(theme.MetalTrim);
            item.ItemMetalDark = ByTier(theme.MetalDark, visualTier);
            item.ItemLeatherPrimary = ByTier(theme.Leather, visualTier);
            // Hoods and hats are coloured as straps by the game: they belong to the cloth.
            item.ItemLeatherSecondary = ByTier(gear == 6 ? theme.Cloth : theme.Strap, visualTier);
            Wear(item, theme, visualTier, gear, Garb.Plate);
            return true;
        }

        private static void Wear(Item item, Theme theme, int visualTier, int gear, Garb garb)
        {
            if (Category(gear) == 0) return;
            int step = (visualTier - 1) / 2, form = (int)garb;
            var cut = Cuts[form][theme.Cut[form]];
            string model = gear == 6 ? theme.Heads[form][step] : gear is 14 or ShoulderBase ? theme.Capes[form][step] : cut.Models.TryGetValue(gear, out var models) ? models[step] : null;
            if (!string.IsNullOrEmpty(model) && ModelOwner(model) is Item owner)
            {
                item.EquipmentToActivate = owner.EquipmentToActivate;
                item.HideHairWhenEquipped = owner.HideHairWhenEquipped;
                item.HideHeadWhenEquipped = owner.HideHeadWhenEquipped;
            }
            item.ShoulderTrimL = item.ShoulderTrimR = gear == 7 ? theme.Shoulders[form][step] : "";
            item.ElbowTrimL = item.ElbowTrimR = gear == 11 ? cut.Elbows[step] : "";
            item.KneeTrimL = item.KneeTrimR = gear == 10 ? cut.Knees[step] : "";
        }

        private static bool InTheme(Item item, out (DungeonTable Table, int Tier, int Gear) found)
        {
            found = default;
            return item?.Id != null && Themed.Count > 0 && Themed.TryGetValue(EquipmentEnchantments.OriginalId(item), out found) && Category(found.Gear) != 0;
        }

        // Turns a themed piece into the form this wearer gets. The game reads some of the look straight off the item...
        private static void DressFor(Item item, Garb garb)
        {
            if (InTheme(item, out var found)) Wear(item, ThemeOf(found.Table), found.Tier, found.Gear, garb);
        }

        // ...and the rest a few frames later, so that part gets a copy no other wearer can change meanwhile.
        private static Item CopyFor(Item item, Garb garb)
        {
            if (!InTheme(item, out var found)) return item;
            if (GarbCopies.TryGetValue((item.Id, garb), out var copy) && copy != null) return copy;
            copy = UnityEngine.Object.Instantiate(item);
            copy.hideFlags = HideFlags.HideAndDontSave;
            Wear(copy, ThemeOf(found.Table), found.Tier, found.Gear, garb);
            return GarbCopies[(item.Id, garb)] = copy;
        }

        private static Garb GarbOf(ModularParts body)
        {
            // Not body.isSimPlayer: a co-op player who has just appeared is only marked as someone else a moment later.
            var stats = body.GetComponentInParent<Stats>(true);
            if (stats == null) stats = GameData.PlayerStats;
            return GarbOf(stats?.CharacterClass?.DisplayName);
        }

        internal static void PatchLooks(Harmony harmony)
        {
            HarmonyMethod Of(string name) => new HarmonyMethod(typeof(DungeonLoot), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ModularParts), nameof(ModularParts.UpdatePlayerVisuals)), prefix: Of(nameof(DressPlayer)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ModularParts), nameof(ModularParts.UpdateSimPlayerVisuals)), prefix: Of(nameof(DressSim)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ModularParts), "UpdateSlot"), prefix: Of(nameof(DressSlot)));
        }

        private static void DressPlayer(ModularParts __instance, List<ItemIcon> __0)
        {
            if (Themed.Count == 0) return;
            var garb = GarbOf(__instance);
            if (__0 != null) foreach (var slot in __0) if (slot != null) DressFor(slot.MyItem, garb);
            var cosmetics = GameData.PlayerInv?.CosmeticSlots;
            if (cosmetics != null) foreach (var slot in cosmetics) if (slot != null) DressFor(slot.MyItem, garb);
        }

        private static void DressSim(ModularParts __instance, List<SimInvSlot> __0)
        {
            if (Themed.Count == 0 || __0 == null) return;
            var garb = GarbOf(__instance);
            foreach (var slot in __0) if (slot != null) DressFor(slot.MyItem, garb);
        }

        private static void DressSlot(ModularParts __instance, ref Item __1)
        {
            if (Themed.Count > 0 && __1 != null) __1 = CopyFor(__1, GarbOf(__instance));
        }

        // How a worn piece of a themed dungeon shows off: larger with its tier, and lit from Tier 5 or +5 up. Null for everything else.
        internal static (float Size, float Power, Color Energy)? SpectacleOf(Item item, int quality)
        {
            if (item?.Id == null || !Decode(EquipmentEnchantments.OriginalId(item), out var table, out _, out int tier, out int entry, out int gear)) return null;
            var theme = ThemeOf(table);
            if (theme == null || tier < 1) return null;
            int rank = quality <= 1 ? 0 : EquipmentFusion.RankOf(quality);
            float size = 1f + (gear == TwoHandedBase ? .018f : .015f) * (tier - 1);
            float power = (tier >= 9 ? .7f : tier >= 7 ? .5f : tier >= 5 ? .3f : 0f) + (rank >= 5 ? .03f * rank : 0f);
            return (size, power, IsAttuned(entry) ? GlowColors[(entry - AttunedEntry) % 16] : theme.Energy);
        }
    }
}
