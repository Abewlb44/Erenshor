using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // The Reaver's Soul economy, weapon styles and per-spell tier perks.
    //
    // Souls are worth something held and spent: each Soul held adds 2% Reaver damage, and the finishers spend them.
    // Each family has its own job in that economy, so no two spells do the same thing:
    //   Void (Rend)   — turns Corruption into Souls: rifts, spreads and ranged harvest. Best two-handed.
    //   Shadow (Reap) — spends Souls on single targets, from behind and on marks. Best one-handed with a shield or off-hand weapon.
    //   Blood (Feast) — trades health and Souls back and forth, and cleaves. Best with a two-handed weapon.
    //   Dread (Bind)  — turns Souls into wards, taunts and group healing. Any weapon; stronger with a shield.
    // Every spell has five tier perks at fusion ranks +2, +4, +6, +8 and +10, and most of them feed another spell.
    internal sealed partial class FusionGameplay
    {
        internal enum ReaverFamily { Void, Shadow, Blood, Dread }
        internal enum ReaverStyle { OneHanded, DualWield, TwoHanded, Shield }

        private const float HeldSoulBonus = .02f;
        private readonly Dictionary<Character, float> atrophied = new Dictionary<Character, float>();
        private float nullMantleUntil, soulHoldUntil, freeSoulSpendUntil;

        internal static ReaverFamily FamilyOf(ReaverArt art) => FamilyOfBranch(ReaverArts[(int)art].Branch);

        internal static ReaverFamily FamilyOfBranch(int branch) => GrandAtlas.MotherOf(branch) switch
        {
            0 => ReaverFamily.Void,
            1 => ReaverFamily.Shadow,
            7 => ReaverFamily.Blood,
            _ => ReaverFamily.Dread
        };

        internal static ReaverStyle ReaverWeaponStyle()
        {
            var slots = GameData.PlayerInv?.EquipmentSlots;
            if (slots == null) return ReaverStyle.OneHanded;
            var main = HeroicSlots.EffectiveItem(slots.FirstOrDefault(slot => slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary));
            var off = HeroicSlots.EffectiveItem(slots.FirstOrDefault(slot => slot != null && EquipmentSlotType(slot) == Item.SlotType.Secondary));
            if (main != null && main.WeaponDmg > 0 && (main.ThisWeaponType == Item.WeaponType.TwoHandMelee || main.ThisWeaponType == Item.WeaponType.TwoHandStaff))
                return ReaverStyle.TwoHanded;
            if (off != null && off.Shield) return ReaverStyle.Shield;
            if (off != null && off.WeaponDmg > 0) return ReaverStyle.DualWield;
            return ReaverStyle.OneHanded;
        }

        // The family's preferred style; spells work with any weapon, the match just makes them stronger.
        private static bool StyleMatches(ReaverArt art) => StyleFits(FamilyOf(art), ReaverWeaponStyle());

        private static bool StyleFits(ReaverFamily family, ReaverStyle style)
        {
            return family switch
            {
                // Two styles, twenty arts each: two-handed (Void, Blood) hits harder; one-handed with a shield or an
                // off-hand weapon (Shadow, Dread) trades damage for speed and defence. A bare off-hand matches neither.
                ReaverFamily.Void or ReaverFamily.Blood => style == ReaverStyle.TwoHanded,
                _ => style == ReaverStyle.Shield || style == ReaverStyle.DualWield
            };
        }

        internal static string ReaverStyleText(ReaverArt art) => FamilyOf(art) switch
        {
            ReaverFamily.Void => "Two-handed: +20% damage and 20% lower mana cost.",
            ReaverFamily.Shadow => "One-handed with a shield or off-hand weapon: +10% damage and 15% shorter recharge. Dual-wielding: your off-hand follows each strike for 25%.",
            ReaverFamily.Blood => "Two-handed: +20% damage and area strikes hit 2 more enemies.",
            _ => "One-handed with a shield or off-hand weapon: +10% damage; wards and taunts are 25% stronger."
        };

        private bool T(ReaverArt art, int rank) => ReaverRank(art) >= rank;

        // The weapon style a constellation's arts are built for, and whether the equipped weapon matches it.
        internal static string ReaverWeaponFit(int branch)
        {
            var family = FamilyOfBranch(branch);
            string wanted = family switch
            {
                ReaverFamily.Void or ReaverFamily.Blood => "a two-handed weapon",
                _ => "a one-handed weapon and a shield or off-hand weapon"
            };
            bool fits = StyleFits(family, ReaverWeaponStyle());
            return $"{family} arts are strongest with {wanted}. Equipped: {ReaverStyleName()}" + (fits ? " (matches)." : " (does not match).");
        }

        internal static string ReaverStyleName() => ReaverWeaponStyle() switch
        {
            ReaverStyle.TwoHanded => "two-handed",
            ReaverStyle.DualWield => "dual-wielding",
            ReaverStyle.Shield => "one-handed with a shield",
            _ => "one-handed with an empty off-hand"
        };

        private static readonly Color ShadowBlue = new Color(.38f, .55f, 1f);
        private static readonly Color DreadTeal = new Color(.40f, .92f, .80f);

        private static Color FamilyTint(ReaverArt art) => art is ReaverArt.AtrophyBlade or ReaverArt.Wither ? Venom : FamilyOf(art) switch
        {
            ReaverFamily.Void => VoidViolet,
            ReaverFamily.Shadow => ShadowBlue,
            ReaverFamily.Blood => Crimson,
            _ => DreadTeal
        };

        private float ReaverManaScale(ReaverArt art) => FamilyOf(art) == ReaverFamily.Void && StyleMatches(art) ? .8f : 1f;

        internal float ReaverRecharge(ReaverArt art)
        {
            float recharge = ReaverArts[(int)art].Recharge * (FamilyOf(art) == ReaverFamily.Shadow && StyleMatches(art) ? .85f : 1f);
            var player = GameData.PlayerStats;
            return player == null ? recharge : WorldrootGameplay.ApplyTimingCurve(recharge, recharge, AtlasStat.Recovery, player);
        }

        private float StyleDamage(ReaverArt art)
        {
            if (!StyleMatches(art)) return 0f;
            return FamilyOf(art) is ReaverFamily.Void or ReaverFamily.Blood ? .20f : .10f;
        }

        private int BloodReach(ReaverArt art) => FamilyOf(art) == ReaverFamily.Blood && StyleMatches(art) ? 2 : 0;

        // Ward, healing or mana from the keystone's spell mastery: 2 for each level.
        private int ReaverMasteryAmount(ReaverArt art) =>
            Mathf.RoundToInt(MasteryBonus(MasteryPower(ReaverMasteryKey(art)), healing: true, periodic: false));

        // For the keystones whose own effect is a percentage: their levels ward you when you use them.
        private void MasteryWard(ReaverArt art, Character caster, float seconds, string name)
        {
            int amount = ReaverMasteryAmount(art);
            if (amount > 0) Ward(caster, amount, seconds, scaleBuff: false, spellName: name);
        }

        // Wards gain the style bonus and the keystone's spell mastery.
        private int DreadWard(ReaverArt art, int amount)
        {
            amount += ReaverMasteryAmount(art);
            return FamilyOf(art) == ReaverFamily.Dread && StyleMatches(art) ? amount * 5 / 4 : amount;
        }

        private void CutRecharge(ReaverArt art, float seconds) => reaverCooldowns[(int)art] = Math.Max(Time.time, reaverCooldowns[(int)art] - seconds);

        private void ResetRecharge(ReaverArt art) => reaverCooldowns[(int)art] = 0f;

        // Shroud +10 and Veilstep +10 let the next Reaper spend Souls without losing them.
        private int SpendReaperSouls(int most)
        {
            if (freeSoulSpendUntil > Time.time)
            {
                freeSoulSpendUntil = 0f;
                return Math.Min(most, reaverSouls);
            }
            return SpendSouls(most);
        }

        private void Heal(Stats player, int percent) => player.HealMe(Mathf.Max(1, Pct(player.CurrentMaxHP, percent)));

        private void OnReaverKill(Stats player, ReaverArt art, Character foe)
        {
            if (ascensionUntil > Time.time && T(ReaverArt.ReapersAscension, 10)) ascensionUntil += 1f;
            if (bloodPactUntil > Time.time && T(ReaverArt.BloodPact, 10)) Heal(player, 5);
        }

        internal AtlasTextSection ReaverTierSection(ReaverArt art) =>
            KeystoneMilestoneRows(ReaverTierPerks(art), ReaverRank(art), nodeOwned: true);

        internal static string[] ReaverTierPerks(ReaverArt art) => art switch
        {
            // ---------------- Void: Rend ----------------
            ReaverArt.VoidEdge => new[]
            {
                "+10% damage.",
                "Against a target with no Corruption, applies 2.",
                "Against a Marked or Branded target, grants 1 more Soul.",
                "Cuts Rift Cleave's remaining recharge by 2s.",
                "At 5 Corruption, rends 2 stacks for +25% damage each and turns them into Souls."
            },
            ReaverArt.RiftCleave => new[]
            {
                "Radius +1m.",
                "Souls from consumed Corruption are capped at 5 instead of 3.",
                "Enemies it hits without Corruption gain 1, seeding the next rift.",
                "Hits up to 7 enemies.",
                "Each enemy it kills releases 1 Soul."
            },
            ReaverArt.HexingStrike => new[]
            {
                "The hex lasts 10s.",
                "Hex ticks deal +4% per Corruption on the target.",
                "The hex's last tick applies 1 Corruption.",
                "If the hexed target dies, you gain 2 Souls.",
                "Striking a target that already has 3 or more Corruption adds 2."
            },
            ReaverArt.Unmaking => new[]
            {
                "Spends up to 4 Souls.",
                "At 5 Corruption, cracks armor by 20% before it hits.",
                "If it kills, the target's Corruption jumps to the nearest enemy.",
                "+20% per Corruption instead of +15%.",
                "Grants 1 Soul for every 2 Corruption on the target."
            },
            ReaverArt.NullMantle => new[]
            {
                "The ward is 22% of your max health.",
                "While the mantle lasts, your Void Builders grant 1 more Soul.",
                "The ward gains 2% of your max health per Soul you hold.",
                "Lasts 16s.",
                "Resets Backlash's recharge."
            },
            ReaverArt.Backlash => new[]
            {
                "+45% damage while warded instead of +30%.",
                "Heals you for 2% of your max health per enemy hit.",
                "Grants 1 Soul for every 3 Corruption consumed.",
                "Radius +2m.",
                "While warded, survivors gain 1 Corruption."
            },
            ReaverArt.WeaveOfRuin => new[]
            {
                "Ticks deal 15% more.",
                "Applies another Corruption halfway through.",
                "Grants 1 Soul when it ends on a living target.",
                "Lasts 16s.",
                "If the target dies, the weave jumps to the nearest enemy."
            },
            ReaverArt.Collapse => new[]
            {
                "Stacks leap up to 9m.",
                "Each leap carries 2 Corruption.",
                "Grants 1 Soul for every 2 stacks consumed.",
                "+30% damage per stack consumed.",
                "Leaps reach every enemy within 9m."
            },
            ReaverArt.VoidLance => new[]
            {
                "+10% damage.",
                "Pierces to one more enemy near the target for half damage.",
                "Harvests at 4 Corruption instead of 5.",
                "Cuts Event Horizon's remaining recharge by 2s.",
                "Harvesting grants 3 Souls instead of 2."
            },
            ReaverArt.EventHorizon => new[]
            {
                "Pulses 4 times.",
                "The root lasts 4s.",
                "A pulse that hits 3 or more enemies grants 1 Soul.",
                "Radius +2m.",
                "The last pulse consumes Corruption for double the per-stack damage."
            },

            // ---------------- Shadow: Reap ----------------
            ReaverArt.Veilstep => new[]
            {
                "Severing Ambush's window lasts 7s.",
                "Landing makes your next Reaper strike deal 25% more.",
                "If the target dies within the window, Veilstep is ready again.",
                "Applies 2 Corruption.",
                "Your next Reaper spends its Souls without losing them."
            },
            ReaverArt.SeveringAmbush => new[]
            {
                "+60% after Veilstep instead of +40%.",
                "+12% per Corruption instead of +8%.",
                "Striking after Veilstep or Shroud refunds 2 Souls.",
                "Striking after Veilstep stuns for 1.5s.",
                "A kill makes Veilstep ready again."
            },
            ReaverArt.ReapersMark => new[]
            {
                "The mark lasts 18s.",
                "Marked targets take 18% more instead of 12%.",
                "A marked target's death grants 2 Souls.",
                "Applies 3 Corruption.",
                "Final Cut no longer consumes your mark."
            },
            ReaverArt.FinalCut => new[]
            {
                "+10% per Soul instead of +8%.",
                "The execute bonus starts at 50% health instead of 35%.",
                "A kill refunds half the Souls spent.",
                "+50% against a marked target instead of +30%.",
                "A kill makes Reaper's Mark ready and marks the nearest enemy."
            },
            ReaverArt.TwinFangs => new[]
            {
                "+10% damage.",
                "Strikes 3 times.",
                "Against a marked target, grants 1 more Soul.",
                "Each fang cuts Severing Ambush's remaining recharge by 1s.",
                "At 3 or more Corruption, the fangs also bleed the target."
            },
            ReaverArt.Shroud => new[]
            {
                "Your next Reaper strike deals 40% more instead of 25%.",
                "The ward is 20% of your max health.",
                "Grants 2 Souls.",
                "Enemies nearby lose all their hatred.",
                "For 8s Souls don't fade, and your next Reaper spends Souls without losing them."
            },
            ReaverArt.AtrophyBlade => new[]
            {
                "Poison ticks deal 20% more.",
                "Cracks armor by 15%.",
                "Applies another Corruption when the poison ends.",
                "Heals you for 20% of the poison damage.",
                "Atrophied targets take 10% more from your Reaper spells."
            },
            ReaverArt.Wither => new[]
            {
                "Poison per stack deals 30% more.",
                "Grants 1 Soul for every 2 stacks consumed.",
                "Leaves 1 Corruption when the poison ends.",
                "Against an atrophied target, the poison is doubled.",
                "The poison spreads to 2 nearby enemies."
            },
            ReaverArt.ShadowEcho => new[]
            {
                "The echo deals 80% instead of 60%.",
                "The echo applies 1 Corruption.",
                "Against a marked target, the echo grants 1 Soul.",
                "Echoes twice.",
                "The echo also strikes one nearby enemy."
            },
            ReaverArt.SoulRend => new[]
            {
                "Heals 4% of your max health per Soul instead of 3%.",
                "Healing beyond full health becomes a ward.",
                "Spends up to 7 Souls.",
                "Nearby allies are healed for 2% of their max health per Soul.",
                "A kill refunds 3 Souls."
            },

            // ---------------- Blood: Feast ----------------
            ReaverArt.Gorge => new[]
            {
                "Heals for 30% of the damage instead of 20%.",
                "Healing beyond full health becomes 1 Soul.",
                "With a two-handed weapon, +40% damage instead of +25%.",
                "Cleaves one nearby enemy for half damage.",
                "During Blood Pact, heals for 50% of the damage."
            },
            ReaverArt.CrimsonTide => new[]
            {
                "Radius +2m.",
                "Heals 4% of your max health per Soul instead of 3%.",
                "Enemies it hits gain 1 Corruption.",
                "Hits up to 12 enemies.",
                "Hitting 4 or more enemies refunds 2 Souls."
            },
            ReaverArt.ReavingArc => new[]
            {
                "Hits up to 7 enemies.",
                "Radius +1m.",
                "Heals you for 2% of your max health per enemy hit.",
                "With a two-handed weapon, a second arc follows for half damage.",
                "Each enemy it kills grants 1 Soul."
            },
            ReaverArt.GraveQuake => new[]
            {
                "Stuns enemies that lose 2 or more stacks.",
                "Stuns last 3s.",
                "Grants 1 Soul per enemy stunned.",
                "Radius +2m.",
                "Cracks the armor of every enemy hit by 15%."
            },
            ReaverArt.SoulBrand => new[]
            {
                "The brand lasts 15s.",
                "A branded death grants 4 Souls.",
                "A branded death also heals you for 10% of your max health.",
                "Also brands one nearby enemy.",
                "A branded death makes Soul Brand ready again."
            },
            ReaverArt.ReapersAscension => new[]
            {
                "Needs 4 Souls instead of 5.",
                "Lifesteal is 15%.",
                "Lasts 1.2s per Soul instead of 0.8s.",
                "+40% Reaver damage instead of +30%.",
                "Each kill while ascended extends it by 1s."
            },
            ReaverArt.Gravebreaker => new[]
            {
                "Cracks armor by 20%.",
                "With a two-handed weapon, applies 1 more Corruption.",
                "+25% damage against a target whose armor is already cracked.",
                "Stuns for 1s.",
                "The armor crack spreads to enemies within 6m."
            },
            ReaverArt.MarrowCrush => new[]
            {
                "Stuns when spending 2 or more Souls.",
                "The stun lasts 3s.",
                "Cracks armor by 20%.",
                "Spends up to 7 Souls.",
                "A kill refunds the Souls spent."
            },
            ReaverArt.Devour => new[]
            {
                "Heals for 40% of the damage instead of 30%.",
                "Healing beyond full health becomes 1 Soul.",
                "Heals 5% more per Corruption on the target.",
                "The target bleeds for 4 ticks.",
                "Below 30% health, the heal is doubled."
            },
            ReaverArt.BloodPact => new[]
            {
                "Grants 4 Souls.",
                "+25% Reaver damage instead of +20%.",
                "Costs 7% of your current health.",
                "Lasts 14s.",
                "Each kill during the pact heals 5% of your max health."
            },

            // ---------------- Dread: Bind ----------------
            ReaverArt.CallOfSuffering => new[]
            {
                "Radius +2m.",
                "+35% armor instead of +25%.",
                "Grants up to 5 Souls.",
                "Wards you for 3% of your max health per enemy called.",
                "Makes Dread Howl ready again."
            },
            ReaverArt.SharedDoom => new[]
            {
                "The ward is 80% of the damage dealt.",
                "Grants 1 more Soul for every 2 stacks consumed.",
                "The ward lasts 15s.",
                "Heals you for 10% of the damage dealt.",
                "The target turns on you."
            },
            ReaverArt.DreadHowl => new[]
            {
                "The root lasts 4s.",
                "Grants up to 4 Souls.",
                "Wards you for 2% of your max health per enemy hit.",
                "Applies 2 Corruption.",
                "Radius +3m."
            },
            ReaverArt.InstillTerror => new[]
            {
                "Stuns 1s per stack consumed instead of per 2 (up to 4s).",
                "Grants 1 Soul for every 2 stacks consumed.",
                "Enemies near the target are rooted for 2s.",
                "+40% damage per stack consumed.",
                "If the stunned target dies, Instill Terror is ready again."
            },
            ReaverArt.SoulBarrier => new[]
            {
                "The base ward is 14% of your max health.",
                "Each Soul held adds 5% instead of 4%.",
                "Lasts 16s.",
                "Grants 2 Souls.",
                "Nearby allies gain half the ward."
            },
            ReaverArt.Undying => new[]
            {
                "Heals 8% of your max health per Soul instead of 6%.",
                "The rescue restores 35% instead of 25%.",
                "The rescue stays ready for 30s.",
                "The rescue triggers below 30% health.",
                "The rescue grants 3 Souls."
            },
            ReaverArt.MutualTorment => new[]
            {
                "Ticks heal for 30% instead of 20%.",
                "Every other tick applies 1 Corruption.",
                "Grants 1 Soul when it ends.",
                "Lasts 16s.",
                "Each tick also strikes one nearby enemy."
            },
            ReaverArt.Atonia => new[]
            {
                "Cracks armor by 25%.",
                "Radius +2m.",
                "Grants 1 Soul for every 3 Corruption consumed.",
                "The crack lasts 15s.",
                "Heals you for 2% of your max health per enemy hit."
            },
            ReaverArt.DarkRitual => new[]
            {
                "Restores 20% of your max mana.",
                "Costs 6% of your max health.",
                "Grants 3 Souls.",
                "Wards you for the health paid.",
                "Makes Soul Barrier ready again."
            },
            ReaverArt.EmitVitae => new[]
            {
                "Radius +4m.",
                "Mends 3% per Soul instead of 2%.",
                "Keeps 2 of your Souls.",
                "Also wards everyone mended for 3% of their max health.",
                "Mends again for half after 3s."
            },
            _ => new string[0]
        };

        private void ReleaseReaverArt(Stats player, ReaverArt art, Character target)
        {
            var caster = player.Myself;
            var info = ReaverArts[(int)art];
            string name = ReaverArtName(art);
            var self = caster.transform.position;
            float radius = ReaverRadius(art);
            int voidSoul = nullMantleUntil > Time.time && T(ReaverArt.NullMantle, 4) && FamilyOf(art) == ReaverFamily.Void ? 1 : 0;
            switch (art)
            {
                // ================= Void: Rend =================
                case ReaverArt.VoidEdge:
                {
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    int stacks = CorruptionOn(target);
                    bool rend = T(art, 10) && stacks >= MaxCorruption;
                    float power = info.Power * (T(art, 2) ? 1.1f : 1f) * (rend ? 1.5f : 1f);
                    if (ReaverStrike(player, art, target, power) <= 0) break;
                    int souls = 1 + voidSoul;
                    if (rend)
                    {
                        corruption[target] = (stacks - 2, Time.time + CorruptionDuration);
                        souls += 2;
                    }
                    else Corrupt(target, T(art, 4) && stacks == 0 ? 2 : 1);
                    // Rend: a heavily corrupted target gives up a Soul.
                    if (stacks >= 3) souls++;
                    if (T(art, 6) && (reaperMarks.ContainsKey(target) || soulBrands.ContainsKey(target))) souls++;
                    GainSouls(souls);
                    if (T(art, 8)) CutRecharge(ReaverArt.RiftCleave, 2f);
                    break;
                }
                case ReaverArt.RiftCleave:
                {
                    if (T(art, 2)) radius += 1f;
                    var center = target.transform.position;
                    ReaverEffect(art, center, 1.25f, VoidViolet);
                    KeystoneVisuals.Wave(center, radius, VoidViolet, .22f, .55f);
                    int cap = T(art, 8) ? 7 : 5;
                    var foes = new[] { target }.Concat(ReaverArea(caster, center, radius, cap).Where(foe => foe != target)).Take(cap).ToArray();
                    int consumed = 0, kills = 0;
                    foreach (var foe in foes)
                    {
                        int stacks = ConsumeCorruption(foe);
                        consumed += stacks;
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                        if (!foe.Alive) kills++;
                        else if (stacks == 0 && T(art, 6)) Corrupt(foe);
                    }
                    GainSouls(Math.Min(T(art, 4) ? 5 : 3, consumed / 2) + (T(art, 10) ? kills : 0));
                    if (consumed > 0) ReportSpellResult(name, $"rends {consumed} Corruption into Souls.");
                    break;
                }
                case ReaverArt.HexingStrike:
                {
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    int before = CorruptionOn(target);
                    if (ReaverStrike(player, art, target, info.Power) <= 0) break;
                    Corrupt(target, T(art, 10) && before >= 3 ? 2 : 1);
                    GainSouls(1 + voidSoul);
                    int ticks = T(art, 2) ? 5 : 4;
                    Afflict(target, art, 2f * ticks);
                    for (int i = 1; i <= ticks; i++)
                    {
                        bool last = i == ticks;
                        Schedule(player, 2f * i, () =>
                        {
                            if (!target || !player || !player.Myself || !player.Myself.Alive) return;
                            if (!target.Alive) return;
                            float tick = info.PerStack * (T(art, 4) ? 1f + .04f * CorruptionOn(target) : 1f);
                            ReaverStrike(player, art, target, tick, periodic: true);
                            if (!target.Alive && T(art, 8)) GainSouls(2);
                            else if (last && T(art, 6)) Corrupt(target);
                        });
                    }
                    break;
                }
                case ReaverArt.Unmaking:
                {
                    int stacks = CorruptionOn(target);
                    int souls = SpendReaperSouls(T(art, 2) ? 4 : 3);
                    if (T(art, 4) && stacks >= MaxCorruption) ArmorCrack(target, 20, 8f);
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power * (1f + (T(art, 8) ? .20f : .15f) * stacks + .10f * souls));
                    if (T(art, 10)) GainSouls(stacks / 2);
                    if (!target.Alive && T(art, 6) && stacks > 0)
                    {
                        var next = ReaverArea(caster, target.transform.position, 10f, 2).FirstOrDefault(foe => foe != target);
                        if (next != null) Corrupt(next, stacks);
                    }
                    if (souls > 0) ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.NullMantle:
                {
                    float seconds = T(art, 8) ? 16f : 12f;
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    Ward(caster, DreadWard(art, Pct(player.CurrentMaxHP, (T(art, 2) ? 22 : 18) + (T(art, 6) ? 2 * reaverSouls : 0))), seconds, spellName: name);
                    FortifyRank(caster, 15, seconds, defenseKey: ReaverKey(art));
                    nullMantleUntil = Time.time + seconds;
                    GainSouls(1);
                    if (T(art, 10)) ResetRecharge(ReaverArt.Backlash);
                    break;
                }
                case ReaverArt.Backlash:
                {
                    if (T(art, 8)) radius += 2f;
                    bool warded = barriers.TryGetValue(caster, out var ward) && ward.Amount > 0 && ward.Expires > Time.time;
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, radius, VoidViolet, .25f, .6f);
                    var foes = ReaverArea(caster, self, radius, 8);
                    int consumed = 0;
                    foreach (var foe in foes)
                    {
                        int stacks = ConsumeCorruption(foe);
                        consumed += stacks;
                        ReaverStrike(player, art, foe, (info.Power + info.PerStack * stacks) * (warded ? T(art, 2) ? 1.45f : 1.3f : 1f));
                        if (warded && T(art, 10) && foe.Alive) Corrupt(foe);
                    }
                    if (T(art, 4) && foes.Length > 0) Heal(player, 2 * foes.Length);
                    if (T(art, 6)) GainSouls(consumed / 3);
                    if (warded) ReportSpellResult(name, "lashes out through your ward.");
                    break;
                }
                case ReaverArt.WeaveOfRuin:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    Corrupt(target);
                    GainSouls(1 + voidSoul);
                    Weave(player, art, target, T(art, 8) ? 8 : 6, jumped: false);
                    break;
                case ReaverArt.Collapse:
                {
                    int stacks = ConsumeCorruption(target);
                    float reach = T(art, 2) ? 9f : 6f;
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * (T(art, 8) ? 1.3f : 1f) * stacks);
                    var near = ReaverArea(caster, target.transform.position, reach, 12).Where(foe => foe != target);
                    foreach (var foe in T(art, 10) ? near : near.Take(stacks))
                        Corrupt(foe, T(art, 4) ? 2 : 1);
                    if (T(art, 6)) GainSouls(stacks / 2);
                    break;
                }
                case ReaverArt.VoidLance:
                {
                    KeystoneVisuals.Bolt(self + Vector3.up, target.transform.position + Vector3.up, VoidViolet, .14f);
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    int stacks = CorruptionOn(target);
                    if (ReaverStrike(player, art, target, info.Power * (T(art, 2) ? 1.1f : 1f)) <= 0) break;
                    // Harvest: a saturated target gives up 2 Corruption as Souls instead of taking more.
                    if (stacks >= (T(art, 6) ? 4 : MaxCorruption))
                    {
                        corruption[target] = (stacks - 2, Time.time + CorruptionDuration);
                        GainSouls((T(art, 10) ? 3 : 2) + voidSoul);
                        ReportSpellResult(name, "harvests Souls from the target's Corruption.");
                    }
                    else { Corrupt(target); GainSouls(1 + voidSoul); }
                    if (T(art, 4))
                    {
                        var pierced = ReaverArea(caster, target.transform.position, 5f, 2).FirstOrDefault(foe => foe != target);
                        if (pierced != null) ReaverStrike(player, art, pierced, info.Power * .5f);
                    }
                    if (T(art, 8)) CutRecharge(ReaverArt.EventHorizon, 2f);
                    break;
                }
                case ReaverArt.EventHorizon:
                {
                    if (T(art, 8)) radius += 2f;
                    var center = target.transform.position;
                    int pulses = T(art, 2) ? 4 : 3;
                    ReaverEffect(art, center, 1.4f, VoidViolet);
                    for (int pulse = 0; pulse < pulses; pulse++)
                    {
                        bool first = pulse == 0, last = pulse == pulses - 1;
                        float r = radius;
                        Schedule(player, pulse * 1f, () =>
                        {
                            KeystoneVisuals.Wave(center, r, VoidViolet, .2f, .5f);
                            var foes = ReaverArea(caster, center, r, 8);
                            foreach (var foe in foes)
                            {
                                int stacks = last && T(art, 10) ? ConsumeCorruption(foe) * 2 : CorruptionOn(foe);
                                ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                                if (first) TryKeystoneRoot(caster, foe, T(art, 4) ? 4f : 3f, EnemyDebuff.Root);
                                if (!last) Afflict(foe, art, 1.1f);
                            }
                            if (T(art, 6) && foes.Length >= 3) GainSouls(1);
                        });
                    }
                    break;
                }

                // ================= Shadow: Reap =================
                case ReaverArt.Veilstep:
                {
                    var from = self;
                    if (TryVeilstepLanding(caster, target, out var landing)) Blink(caster, landing, target);
                    KeystoneVisuals.Bolt(from + Vector3.up, caster.transform.position + Vector3.up, VoidViolet, .12f);
                    ReaverEffect(art, from, .8f, VoidViolet);
                    ReaverEffect(art, target.transform.position, .8f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { Corrupt(target, T(art, 8) ? 2 : 1); GainSouls(1); }
                    float window = T(art, 2) ? 7f : VeilstepWindow;
                    veilstep = (target, Time.time + window);
                    if (T(art, 4)) shroudUntil = Math.Max(shroudUntil, Time.time + window);
                    if (T(art, 10)) freeSoulSpendUntil = Time.time + window;
                    if (T(art, 6))
                        Schedule(player, .1f, () => WatchDeath(player, target, window, () => ResetRecharge(ReaverArt.Veilstep)));
                    break;
                }
                case ReaverArt.SeveringAmbush:
                {
                    bool ambush = veilstep.Target == target && veilstep.Until > Time.time;
                    bool shrouded = shroudUntil > Time.time;
                    int souls = SpendReaperSouls(5);
                    float bonus = 1f + .12f * souls + (T(art, 4) ? .12f : .08f) * CorruptionOn(target)
                        + (ambush ? T(art, 2) ? .60f : .40f : 0f) + TakeShroud();
                    ReaverEffect(art, target.transform.position, 1.15f, Crimson);
                    ReaverStrike(player, art, target, info.Power * bonus);
                    if (ambush) veilstep = default;
                    if (T(art, 6) && (ambush || shrouded)) GainSouls(2);
                    if (T(art, 8) && ambush && target.Alive) Stun(caster, target, 1.5f);
                    if (T(art, 10) && !target.Alive) ResetRecharge(ReaverArt.Veilstep);
                    if (souls > 0 || ambush)
                        ReportSpellResult(name, (souls > 0 ? $"spends {souls} Souls" : "strikes") + (ambush ? " from the shadows." : "."));
                    break;
                }
                case ReaverArt.ReapersMark:
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    ReaverStrike(player, art, target, info.Power);
                    reaperMarks[target] = Time.time + (T(art, 2) ? 18f : 12f);
                    Corrupt(target, T(art, 8) ? 3 : 2);
                    GainSouls(1);
                    ReportSpellResult(name, $"marks {target.MyStats?.MyName}: your Reaver spells deal {(T(art, 4) ? 18 : 12)}% more to it.");
                    break;
                case ReaverArt.FinalCut:
                {
                    int souls = SpendReaperSouls(MaxSouls);
                    bool marked = reaperMarks.ContainsKey(target);
                    if (marked && !T(ReaverArt.ReapersMark, 10)) reaperMarks.Remove(target);
                    var stats = target.MyStats;
                    bool execute = stats != null && stats.CurrentHP <= stats.CurrentMaxHP * (T(art, 4) ? .50f : .35f);
                    ReaverEffect(art, target.transform.position, 1.3f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + (T(art, 2) ? .10f : .08f) * souls
                        + (marked ? T(art, 8) ? .50f : .30f : 0f) + (execute ? .40f : 0f) + TakeShroud()));
                    if (!target.Alive)
                    {
                        if (T(art, 6)) GainSouls(souls / 2);
                        if (T(art, 10))
                        {
                            ResetRecharge(ReaverArt.ReapersMark);
                            var next = ReaverArea(caster, target.transform.position, 15f, 2).FirstOrDefault(foe => foe != target);
                            if (next != null) reaperMarks[next] = Time.time + (T(ReaverArt.ReapersMark, 2) ? 18f : 12f);
                        }
                    }
                    ReportSpellResult(name, $"spends {souls} Souls" + (marked ? " on the mark." : execute ? " to finish the target." : "."));
                    break;
                }
                case ReaverArt.TwinFangs:
                {
                    ReaverEffect(art, target.transform.position, .9f, VoidViolet);
                    int fangs = T(art, 4) ? 3 : 2;
                    float power = info.Power * (T(art, 2) ? 1.1f : 1f);
                    bool marked = reaperMarks.ContainsKey(target);
                    for (int i = 0; i < fangs; i++)
                        Schedule(player, .25f * i, () =>
                        {
                            if (!target || !target.Alive) return;
                            if (ReaverStrike(player, art, target, power) <= 0) return;
                            Corrupt(target);
                            if (T(art, 8)) CutRecharge(ReaverArt.SeveringAmbush, 1f);
                        });
                    GainSouls(1 + (T(art, 6) && marked ? 1 : 0));
                    if (T(art, 10) && CorruptionOn(target) >= 3) ReaverDot(player, art, target, info.Power * .3f, 4, 2f);
                    break;
                }
                case ReaverArt.Shroud:
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    Ward(caster, DreadWard(art, Pct(player.CurrentMaxHP, T(art, 4) ? 20 : 15)), 8f, spellName: name);
                    foreach (var foe in EnemiesNear(caster, self, 15f))
                    {
                        var threat = foe.MyNPC?.GetAggroSlot(caster);
                        if (threat != null) threat.Hate = T(art, 8) ? 0 : threat.Hate / 2;
                    }
                    shroudUntil = Time.time + 8f;
                    GainSouls(T(art, 6) ? 2 : 1);
                    if (T(art, 10)) soulHoldUntil = freeSoulSpendUntil = Time.time + 8f;
                    ReportSpellResult(name, $"veils you: your next Reaper strike deals {(T(art, 2) ? 40 : 25)}% more.");
                    break;
                case ReaverArt.AtrophyBlade:
                {
                    ReaverEffect(art, target.transform.position, 1f, Venom);
                    if (ReaverStrike(player, art, target, info.Power) <= 0) break;
                    Corrupt(target);
                    GainSouls(1);
                    ArmorCrack(target, T(art, 4) ? 15 : 10, 8f);
                    atrophied[target] = Time.time + 10f;
                    float tick = info.PerStack * (T(art, 2) ? 1.2f : 1f);
                    for (int i = 1; i <= 5; i++)
                    {
                        bool last = i == 5;
                        Schedule(player, 2f * i, () =>
                        {
                            if (!target || !target.Alive || !player || !player.Myself || !player.Myself.Alive) return;
                            int dealt = ReaverStrike(player, art, target, tick, periodic: true);
                            if (T(art, 8) && dealt > 0) player.HealMe(Mathf.Max(1, Pct(dealt, 20)));
                            if (last && T(art, 6) && target.Alive) Corrupt(target);
                        });
                    }
                    break;
                }
                case ReaverArt.Wither:
                {
                    int stacks = ConsumeCorruption(target);
                    bool atrophy = atrophied.TryGetValue(target, out float until) && until > Time.time;
                    ReaverEffect(art, target.transform.position, 1.2f, Venom);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    if (stacks > 0)
                    {
                        float tick = 120f * stacks * (T(art, 2) ? 1.3f : 1f) * (atrophy && T(art, 8) ? 2f : 1f);
                        ReaverDot(player, art, target, tick, 4, 2f);
                        if (T(art, 10))
                            foreach (var foe in ReaverArea(caster, target.transform.position, 6f, 3).Where(foe => foe != target).Take(2))
                                ReaverDot(player, art, foe, tick * .5f, 4, 2f);
                        if (T(art, 6)) Schedule(player, 8.1f, () => { if (target && target.Alive) Corrupt(target); });
                    }
                    if (T(art, 4)) GainSouls(stacks / 2);
                    break;
                }
                case ReaverArt.ShadowEcho:
                {
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { Corrupt(target); GainSouls(1); }
                    int echoes = T(art, 8) ? 2 : 1;
                    Afflict(target, art, 1f * echoes);
                    float share = T(art, 2) ? .8f : .6f;
                    for (int i = 1; i <= echoes; i++)
                        Schedule(player, 1f * i, () =>
                        {
                            if (!target || !target.Alive) return;
                            ReaverEffect(art, target.transform.position, .8f, VoidViolet);
                            if (ReaverStrike(player, art, target, info.Power * share) > 0)
                            {
                                if (T(art, 4)) Corrupt(target);
                                if (T(art, 6) && reaperMarks.ContainsKey(target)) GainSouls(1);
                            }
                            if (T(art, 10))
                            {
                                var other = ReaverArea(caster, target.transform.position, 6f, 2).FirstOrDefault(foe => foe != target);
                                if (other != null) ReaverStrike(player, art, other, info.Power * share);
                            }
                        });
                    break;
                }
                case ReaverArt.SoulRend:
                {
                    int souls = SpendReaperSouls(T(art, 6) ? 7 : 5);
                    ReaverEffect(art, target.transform.position, 1.2f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + .12f * souls + TakeShroud()));
                    if (souls > 0)
                    {
                        int heal = Pct(player.CurrentMaxHP, (T(art, 2) ? 4 : 3) * souls);
                        int missing = Math.Max(0, player.CurrentMaxHP - player.CurrentHP);
                        player.HealMe(heal);
                        if (T(art, 4) && heal > missing) Ward(caster, heal - missing, 10f, spellName: name);
                        if (T(art, 8))
                            foreach (var ally in Allies(caster).Where(ally => ally != null && ally != caster && ally.Alive && ally.MyStats != null && Near(caster, ally, 12f)).Distinct())
                                ally.MyStats.HealMe(Pct(ally.MyStats.CurrentMaxHP, 2 * souls));
                        ReportSpellResult(name, $"spends {souls} Souls and restores health.");
                    }
                    if (T(art, 10) && !target.Alive) GainSouls(3);
                    break;
                }

                // ================= Blood: Feast =================
                case ReaverArt.Gorge:
                {
                    bool twoHanded = ReaverWeaponStyle() == ReaverStyle.TwoHanded;
                    ReaverEffect(art, target.transform.position, 1.1f, Crimson);
                    int dealt = ReaverStrike(player, art, target, info.Power * (twoHanded ? T(art, 6) ? 1.4f : 1.25f : 1f));
                    if (dealt <= 0) break;
                    Corrupt(target);
                    GainSouls(1 + (twoHanded ? 1 : 0));
                    int share = bloodPactUntil > Time.time && T(art, 10) ? 50 : T(art, 2) ? 30 : 20;
                    Feast(player, art, Pct(dealt, share), T(art, 4));
                    if (T(art, 8))
                    {
                        var cleave = ReaverArea(caster, target.transform.position, 4f, 2).FirstOrDefault(foe => foe != target);
                        if (cleave != null) ReaverStrike(player, art, cleave, info.Power * .5f);
                    }
                    break;
                }
                case ReaverArt.CrimsonTide:
                {
                    if (T(art, 2)) radius += 2f;
                    int souls = SpendSouls(MaxSouls);
                    ReaverEffect(art, self, 1.4f, Crimson);
                    KeystoneVisuals.Wave(self, radius, Crimson, .28f, .7f);
                    var foes = ReaverArea(caster, self, radius, (T(art, 8) ? 12 : 8) + BloodReach(art));
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * souls);
                        if (T(art, 6) && foe.Alive) Corrupt(foe);
                    }
                    int heal = Pct(player.CurrentMaxHP, (T(art, 4) ? 4 : 3) * souls + 2 * foes.Length);
                    if (heal > 0) player.HealMe(heal);
                    if (T(art, 10) && foes.Length >= 4) GainSouls(2);
                    ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.ReavingArc:
                {
                    if (T(art, 4)) radius += 1f;
                    bool twoHanded = ReaverWeaponStyle() == ReaverStyle.TwoHanded;
                    ReaverEffect(art, self, 1.2f, Crimson);
                    KeystoneVisuals.Wave(self, radius, Crimson, .2f, .4f);
                    var foes = ReaverArea(caster, self, radius, (T(art, 2) ? 7 : 5) + BloodReach(art));
                    int kills = 0;
                    foreach (var foe in foes)
                    {
                        if (ReaverStrike(player, art, foe, info.Power) > 0 && foe.Alive) Corrupt(foe);
                        if (!foe.Alive) kills++;
                    }
                    if (T(art, 8) && twoHanded)
                    {
                        float r = radius;
                        Schedule(player, .4f, () =>
                        {
                            KeystoneVisuals.Wave(caster.transform.position, r, Crimson, .2f, .35f);
                            foreach (var foe in foes.Where(foe => foe && foe.Alive)) ReaverStrike(player, art, foe, info.Power * .5f);
                        });
                    }
                    if (T(art, 6) && foes.Length > 0) Heal(player, 2 * foes.Length);
                    GainSouls(1 + (twoHanded ? 1 : 0) + (T(art, 10) ? kills : 0));
                    break;
                }
                case ReaverArt.GraveQuake:
                {
                    if (T(art, 8)) radius += 2f;
                    ReaverEffect(art, self, 1.4f, Crimson);
                    KeystoneVisuals.Wave(self, radius, Crimson, .3f, .7f);
                    int stunned = 0;
                    foreach (var foe in ReaverArea(caster, self, radius, 8 + BloodReach(art)))
                    {
                        int stacks = ConsumeCorruption(foe);
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                        if (T(art, 10) && foe.Alive) ArmorCrack(foe, 15, 10f);
                        if (stacks >= (T(art, 2) ? 2 : 3) && foe.Alive) { Stun(caster, foe, T(art, 4) ? 3f : 2f); stunned++; }
                    }
                    if (T(art, 6)) GainSouls(stunned);
                    break;
                }
                case ReaverArt.SoulBrand:
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    if (ReaverStrike(player, art, target, info.Power) > 0)
                    {
                        Corrupt(target);
                        float brand = Time.time + (T(art, 2) ? 15f : 10f);
                        soulBrands[target] = brand;
                        if (T(art, 8))
                        {
                            var second = ReaverArea(caster, target.transform.position, 8f, 2).FirstOrDefault(foe => foe != target);
                            if (second != null) soulBrands[second] = brand;
                        }
                        ReportSpellResult(name, $"brands the target: if it dies in time you gain {(T(art, 4) ? 4 : 3)} Souls.");
                    }
                    break;
                case ReaverArt.ReapersAscension:
                {
                    int souls = SpendSouls(MaxSouls);
                    float seconds = 4f + (T(art, 6) ? 1.2f : .8f) * souls;
                    ascensionUntil = Time.time + seconds;
                    MasteryWard(art, caster, seconds, name);
                    ReaverEffect(art, self, 1.6f, Crimson);
                    KeystoneVisuals.Wave(self, 4f, Crimson, .35f, .9f);
                    ReportSpellResult(name, $"spends {souls} Souls: +{(T(art, 8) ? 40 : 30)}% Reaver damage and {(T(art, 4) ? 15 : 10)}% lifesteal for {seconds:0.#}s.");
                    break;
                }
                case ReaverArt.Gravebreaker:
                {
                    bool twoHanded = ReaverWeaponStyle() == ReaverStyle.TwoHanded;
                    bool cracked = enemyDebuffs.TryGetValue((target, EnemyDebuff.ArmorCrack), out var crackEntry) && crackEntry.Ends > Time.time;
                    ReaverEffect(art, target.transform.position, 1.2f, Crimson);
                    if (ReaverStrike(player, art, target, info.Power * (T(art, 6) && cracked ? 1.25f : 1f)) <= 0) break;
                    int crack = T(art, 2) ? 20 : 15;
                    ArmorCrack(target, crack, 10f);
                    if (T(art, 10))
                        foreach (var foe in ReaverArea(caster, target.transform.position, 6f, 6).Where(foe => foe != target)) ArmorCrack(foe, crack, 10f);
                    Corrupt(target, twoHanded && T(art, 4) ? 2 : 1);
                    GainSouls(1 + (twoHanded ? 1 : 0));
                    if (T(art, 8) && target.Alive) Stun(caster, target, 1f);
                    break;
                }
                case ReaverArt.MarrowCrush:
                {
                    int souls = SpendReaperSouls(T(art, 8) ? 7 : 5);
                    ReaverEffect(art, target.transform.position, 1.3f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + .12f * souls));
                    if (target.Alive)
                    {
                        if (souls >= (T(art, 2) ? 2 : 3)) Stun(caster, target, T(art, 4) ? 3f : 2f);
                        if (T(art, 6)) ArmorCrack(target, 20, 10f);
                    }
                    else if (T(art, 10)) GainSouls(souls);
                    if (souls > 0) ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.Devour:
                {
                    int stacks = CorruptionOn(target);
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    int dealt = ReaverStrike(player, art, target, info.Power);
                    if (dealt <= 0) break;
                    int share = (T(art, 2) ? 40 : 30) + (T(art, 6) ? 5 * stacks : 0);
                    if (T(art, 10) && player.CurrentHP < player.CurrentMaxHP * .3f) share *= 2;
                    Feast(player, art, Pct(dealt, share), T(art, 4));
                    Corrupt(target);
                    GainSouls(1);
                    if (T(art, 8)) ReaverDot(player, art, target, info.Power * .25f, 4, 2f);
                    break;
                }
                case ReaverArt.BloodPact:
                {
                    int cost = Pct(player.CurrentHP, T(art, 6) ? 7 : 10);
                    player.CurrentHP = Math.Max(1, player.CurrentHP - cost);
                    GainSouls(T(art, 2) ? 4 : 3);
                    bloodPactUntil = Time.time + (T(art, 8) ? 14f : 10f);
                    MasteryWard(art, caster, 10f, name);
                    ReaverEffect(art, self, 1.1f, Crimson);
                    ReportSpellResult(name, $"costs {cost} health: Souls and +{(T(art, 4) ? 25 : 20)}% Reaver damage.");
                    break;
                }

                // ================= Dread: Bind =================
                case ReaverArt.CallOfSuffering:
                {
                    if (T(art, 2)) radius += 2f;
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, radius, VoidViolet, .25f, .8f);
                    var foes = ReaverArea(caster, self, radius, 10);
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power);
                        ReaverTaunt(caster, foe, DreadWard(art, Mathf.Max(400, ReaverDamage(player, art, info.Power) * 4)));
                        Corrupt(foe);
                    }
                    GainSouls(Math.Min(T(art, 6) ? 5 : 3, foes.Length));
                    FortifyRank(caster, T(art, 4) ? 35 : 25, 10f, defenseKey: ReaverKey(art));
                    if (T(art, 8) && foes.Length > 0) Ward(caster, DreadWard(art, Pct(player.CurrentMaxHP, 3 * foes.Length)), 10f, spellName: name);
                    if (T(art, 10)) ResetRecharge(ReaverArt.DreadHowl);
                    ReportSpellResult(name, $"draws {foes.Length} {(foes.Length == 1 ? "enemy" : "enemies")} to you.");
                    break;
                }
                case ReaverArt.SharedDoom:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.15f, VoidViolet);
                    KeystoneVisuals.Bolt(self + Vector3.up, target.transform.position + Vector3.up, VoidViolet, .1f);
                    int dealt = ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    if (dealt <= 0) break;
                    GainSouls(1 + (T(art, 4) ? stacks / 2 : 0));
                    Ward(caster, DreadWard(art, Mathf.Max(1, Pct(dealt, T(art, 2) ? 80 : 60))), T(art, 6) ? 15f : 10f, spellName: name);
                    if (T(art, 8)) player.HealMe(Mathf.Max(1, Pct(dealt, 10)));
                    if (T(art, 10)) ReaverTaunt(caster, target, DreadWard(art, Mathf.Max(300, dealt * 2)));
                    break;
                }
                case ReaverArt.DreadHowl:
                {
                    if (T(art, 10)) radius += 3f;
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, radius, VoidViolet, .3f, .8f);
                    var foes = ReaverArea(caster, self, radius, 10);
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power);
                        ReaverTaunt(caster, foe, DreadWard(art, Mathf.Max(300, ReaverDamage(player, art, info.Power) * 3)));
                        TryKeystoneRoot(caster, foe, T(art, 2) ? 4f : 3f, EnemyDebuff.Root);
                        Corrupt(foe, T(art, 8) ? 2 : 1);
                    }
                    GainSouls(Math.Min(T(art, 4) ? 4 : 2, foes.Length));
                    if (T(art, 6) && foes.Length > 0) Ward(caster, DreadWard(art, Pct(player.CurrentMaxHP, 2 * foes.Length)), 10f, spellName: name);
                    break;
                }
                case ReaverArt.InstillTerror:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * (T(art, 8) ? 1.4f : 1f) * stacks);
                    float stun = T(art, 2) ? Math.Min(4f, stacks) : Math.Min(3f, stacks / 2);
                    if (stun > 0f && target.Alive)
                    {
                        Stun(caster, target, stun);
                        if (T(art, 10)) WatchDeath(player, target, stun, () => ResetRecharge(ReaverArt.InstillTerror));
                    }
                    if (T(art, 4)) GainSouls(stacks / 2);
                    if (T(art, 6))
                        foreach (var foe in ReaverArea(caster, target.transform.position, 6f, 6).Where(foe => foe != target))
                            TryKeystoneRoot(caster, foe, 2f, EnemyDebuff.Root);
                    break;
                }
                case ReaverArt.SoulBarrier:
                {
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    int amount = DreadWard(art, Pct(player.CurrentMaxHP, (T(art, 2) ? 14 : 10) + (T(art, 4) ? 5 : 4) * reaverSouls));
                    float seconds = T(art, 6) ? 16f : 12f;
                    Ward(caster, amount, seconds, spellName: name);
                    if (T(art, 10))
                        foreach (var ally in Allies(caster).Where(ally => ally != null && ally != caster && ally.Alive && Near(caster, ally, 12f)).Distinct())
                            Ward(ally, amount / 2, seconds, spellName: name);
                    GainSouls(T(art, 8) ? 2 : 1);
                    break;
                }
                case ReaverArt.Undying:
                {
                    int souls = SpendSouls(MaxSouls);
                    ReaverEffect(art, self, 1.3f, Crimson);
                    if (souls > 0)
                    {
                        Heal(player, (T(art, 2) ? 8 : 6) * souls);
                        Ward(caster, DreadWard(art, Pct(player.CurrentMaxHP, 4 * souls)), 10f, spellName: name);
                    }
                    undyingUntil = Time.time + (T(art, 6) ? 30f : 20f);
                    ReportSpellResult(name, $"spends {souls} Souls. Falling low restores health once.");
                    break;
                }
                case ReaverArt.MutualTorment:
                {
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    ReaverTaunt(caster, target, DreadWard(art, 300));
                    Corrupt(target);
                    GainSouls(1);
                    int ticks = T(art, 8) ? 8 : 6;
                    Afflict(target, art, 2f * ticks);
                    KeystoneVisuals.ReaverChain(caster.transform, target.transform, 2f * ticks + .2f, FamilyTint(art));
                    for (int i = 1; i <= ticks; i++)
                    {
                        int index = i;
                        Schedule(player, 2f * i, () =>
                        {
                            if (!target || !target.Alive || !caster || !caster.Alive) return;
                            int tick = ReaverStrike(player, art, target, info.Power, periodic: true);
                            if (tick > 0) player.HealMe(Mathf.Max(1, Pct(tick, T(art, 2) ? 30 : 20)));
                            if (T(art, 4) && index % 2 == 0) Corrupt(target);
                            if (T(art, 6) && index == ticks) GainSouls(1);
                            if (T(art, 10))
                            {
                                var other = ReaverArea(caster, target.transform.position, 6f, 2).FirstOrDefault(foe => foe != target);
                                if (other != null) ReaverStrike(player, art, other, info.Power, periodic: true);
                            }
                        });
                    }
                    break;
                }
                case ReaverArt.Atonia:
                {
                    if (T(art, 4)) radius += 2f;
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, radius, VoidViolet, .25f, .6f);
                    var foes = ReaverArea(caster, self, radius, 8);
                    int consumed = 0;
                    foreach (var foe in foes)
                    {
                        int stacks = ConsumeCorruption(foe);
                        consumed += stacks;
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                        ArmorCrack(foe, T(art, 2) ? 25 : 20, T(art, 8) ? 15f : 10f);
                    }
                    if (T(art, 6)) GainSouls(consumed / 3);
                    if (T(art, 10) && foes.Length > 0) Heal(player, 2 * foes.Length);
                    break;
                }
                case ReaverArt.DarkRitual:
                {
                    int cost = Pct(player.CurrentMaxHP, T(art, 4) ? 6 : 8);
                    player.CurrentHP = Math.Max(1, player.CurrentHP - cost);
                    int restored = RestoreMana(player, Pct(player.GetCurrentMaxMana(), T(art, 2) ? 20 : 15) + ReaverMasteryAmount(art), name);
                    GainSouls(T(art, 6) ? 3 : 2);
                    if (T(art, 8)) Ward(caster, DreadWard(art, cost), 10f, spellName: name);
                    if (T(art, 10)) ResetRecharge(ReaverArt.SoulBarrier);
                    ReaverEffect(art, self, 1f, Crimson);
                    ReportSpellResult(name, $"trades {cost} health for {restored} mana and Souls.");
                    break;
                }
                case ReaverArt.EmitVitae:
                {
                    if (T(art, 2)) radius += 4f;
                    int souls = SpendSouls(T(art, 6) ? Math.Max(0, reaverSouls - 2) : MaxSouls);
                    int percent = 6 + (T(art, 4) ? 3 : 2) * souls;
                    ReaverEffect(art, self, 1.4f, Crimson);
                    float r = radius;
                    Character[] Mended() => Allies(caster).Where(ally => ally != null && ally.Alive && ally.MyStats != null
                        && Near(caster, ally, r)).Distinct().ToArray();
                    var allies = Mended();
                    foreach (var ally in allies)
                    {
                        ally.MyStats.HealMe(Pct(ally.MyStats.CurrentMaxHP, percent) + ReaverMasteryAmount(art));
                        if (T(art, 8)) Ward(ally, DreadWard(art, Pct(ally.MyStats.CurrentMaxHP, 3)), 10f, spellName: name);
                    }
                    if (T(art, 10))
                        Schedule(player, 3f, () =>
                        {
                            foreach (var ally in Mended()) ally.MyStats.HealMe(Pct(ally.MyStats.CurrentMaxHP, percent / 2));
                        });
                    ReportSpellResult(name, $"spends {souls} Souls and mends {allies.Length} {(allies.Length == 1 ? "ally" : "allies")} for {percent}% health.");
                    break;
                }
            }
        }

        // Weave of Ruin's ticks; with +10 it jumps to the nearest enemy when its target dies.
        private void Weave(Stats player, ReaverArt art, Character target, int ticks, bool jumped)
        {
            var info = ReaverArts[(int)art];
            Afflict(target, art, 2f * ticks);
            float tick = info.Power * (T(art, 2) ? 1.15f : 1f);
            for (int i = 1; i <= ticks; i++)
            {
                int index = i;
                Schedule(player, 2f * i, () =>
                {
                    if (!target || !player || !player.Myself || !player.Myself.Alive) return;
                    if (!target.Alive) return;
                    ReaverStrike(player, art, target, tick, periodic: true);
                    if (!target.Alive)
                    {
                        if (T(art, 10) && !jumped)
                        {
                            var next = ReaverArea(player.Myself, target.transform.position, 12f, 2).FirstOrDefault(foe => foe != target);
                            if (next != null) { Corrupt(next); Weave(player, art, next, ticks - index, jumped: true); }
                        }
                        return;
                    }
                    if (T(art, 4) && index == ticks / 2) Corrupt(target);
                    if (index == ticks)
                    {
                        Corrupt(target);
                        if (T(art, 6)) GainSouls(1);
                    }
                });
            }
        }

        // Blood healing; with the overfeed perk, healing beyond full health becomes a Soul.
        private void Feast(Stats player, ReaverArt art, int amount, bool overfeed)
        {
            amount = Mathf.Max(1, amount);
            int missing = Math.Max(0, player.CurrentMaxHP - player.CurrentHP);
            player.HealMe(amount);
            if (overfeed && amount > missing) GainSouls(1);
        }

        // Runs the action if the target dies within the given time.
        private void WatchDeath(Stats player, Character target, float seconds, Action onDeath)
        {
            for (float t = .5f; t <= seconds + .01f; t += .5f)
            {
                bool last = t + .5f > seconds + .01f;
                Schedule(player, t, () =>
                {
                    if (onDeath == null) return;
                    if (target == null || !target.Alive) { var run = onDeath; onDeath = null; run(); }
                    else if (last) onDeath = null;
                });
            }
        }
    }
}
