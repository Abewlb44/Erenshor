using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // Reaver class tree: Souls (player resource), Corruption (enemy stacks) and the 40 keystone spells,
    // two per constellation. Ranks come from Reaver keystone scrolls, fused like the Paladin's.
    internal sealed partial class FusionGameplay
    {
        // Saved hotbars store "ar_reaver_<index>": only ever append to this enum.
        internal enum ReaverArt
        {
            VoidEdge, RiftCleave, Veilstep, SeveringAmbush, Gorge, CrimsonTide, CallOfSuffering, SharedDoom,
            HexingStrike, Unmaking, NullMantle, Backlash, WeaveOfRuin, Collapse, VoidLance, EventHorizon,
            ReapersMark, FinalCut, TwinFangs, Shroud, AtrophyBlade, Wither, ShadowEcho, SoulRend,
            ReavingArc, GraveQuake, SoulBrand, ReapersAscension, Gravebreaker, MarrowCrush, Devour, BloodPact,
            DreadHowl, InstillTerror, SoulBarrier, Undying, MutualTorment, Atonia, DarkRitual, EmitVitae
        }
        internal enum ReaverRole { Builder, Detonator, Reaper, Warden }

        private sealed class ReaverArtInfo
        {
            internal readonly string Source;           // vanilla Reaver spell whose effect, sound and icon are reused
            internal readonly int Branch, Node, Mana, Power, PerStack;
            internal readonly float Recharge, Range, WeaponShare;   // Range > 0: target · 0: around you · < 0: self only
            internal readonly ReaverRole Role;
            internal readonly GameData.DamageType School;
            internal ReaverArtInfo(int branch, int node, ReaverRole role, string source, int mana, float recharge, float range,
                int power, int perStack, GameData.DamageType school, float weaponShare)
            {
                (Branch, Node, Role, Source, Mana, Recharge, Range) = (branch, node, role, source, mana, recharge, range);
                (Power, PerStack, School, WeaponShare) = (power, perStack, school, weaponShare);
            }
        }

        private const GameData.DamageType VoidSchool = GameData.DamageType.Void;
        private const GameData.DamageType PhysicalSchool = GameData.DamageType.Physical;
        private const GameData.DamageType PoisonSchool = GameData.DamageType.Poison;
        private const ReaverRole B = ReaverRole.Builder, D = ReaverRole.Detonator, R = ReaverRole.Reaper, W = ReaverRole.Warden;

        // Power is the level-35 damage figure; PerStack is extra per Corruption / Soul / tick as each spell describes.
        private static readonly ReaverArtInfo[] ReaverArts =
        {
            new ReaverArtInfo(0, 18, B, "1992694",  30, 4f,  5f,  1700, 0,   VoidSchool, .5f),     // Void Edge
            new ReaverArtInfo(0, 19, D, "12886874", 45, 10f, 6f,  1100, 500, VoidSchool, 0f),      // Rift Cleave
            new ReaverArtInfo(1, 18, B, "38406752", 35, 12f, 20f, 1500, 0,   PhysicalSchool, 1f),  // Veilstep
            new ReaverArtInfo(1, 19, R, "13424805", 50, 14f, 5f,  3000, 0,   PhysicalSchool, 1f),  // Severing Ambush
            new ReaverArtInfo(7, 18, B, "11292930", 35, 6f,  5f,  2300, 0,   PhysicalSchool, 1f),  // Gorge
            new ReaverArtInfo(7, 19, D, "38953983", 55, 16f, 0f,  1200, 260, VoidSchool, 0f),      // Crimson Tide
            new ReaverArtInfo(19, 18, W, "46767586", 40, 20f, 0f, 600,  0,   VoidSchool, 0f),      // Call of Suffering
            new ReaverArtInfo(19, 19, D, "6048821", 45, 14f, 18f, 1500, 450, VoidSchool, 0f),      // Shared Doom
            new ReaverArtInfo(2, 18, B, "21604437", 35, 5f,  5f,  1500, 220, VoidSchool, .5f),     // Hexing Strike
            new ReaverArtInfo(2, 19, R, "13424805", 50, 14f, 5f,  2600, 0,   VoidSchool, .5f),     // Unmaking
            new ReaverArtInfo(3, 18, W, "8349960",  40, 20f, -1f, 0,    0,   VoidSchool, 0f),      // Null Mantle
            new ReaverArtInfo(3, 19, D, "1071840",  45, 12f, 0f,  900,  350, VoidSchool, 0f),      // Backlash
            new ReaverArtInfo(6, 18, B, "41820233", 35, 8f,  20f, 450,  0,   VoidSchool, 0f),      // Weave of Ruin
            new ReaverArtInfo(6, 19, D, "12886874", 45, 12f, 20f, 1000, 500, VoidSchool, 0f),      // Collapse
            new ReaverArtInfo(11, 18, B, "1992694", 35, 5f,  22f, 1900, 0,   VoidSchool, 0f),      // Void Lance
            new ReaverArtInfo(11, 19, D, "12886874", 55, 18f, 20f, 700, 150, VoidSchool, 0f),      // Event Horizon
            new ReaverArtInfo(5, 18, B, "37127232", 30, 10f, 20f, 600,  0,   PhysicalSchool, .5f), // Reaper's Mark
            new ReaverArtInfo(5, 19, R, "13424805", 55, 16f, 5f,  2800, 0,   PhysicalSchool, 1f),  // Final Cut
            new ReaverArtInfo(12, 18, B, "54184180", 30, 5f, 5f,  900,  0,   PhysicalSchool, .6f), // Twin Fangs
            new ReaverArtInfo(12, 19, W, "4643750", 35, 20f, -1f, 0,    0,   VoidSchool, 0f),      // Shroud
            new ReaverArtInfo(16, 18, B, "8658560", 35, 6f,  5f,  1200, 300, PoisonSchool, .6f),   // Atrophy Blade
            new ReaverArtInfo(16, 19, D, "54184180", 45, 12f, 20f, 800, 400, PoisonSchool, 0f),    // Wither
            new ReaverArtInfo(17, 18, B, "38406752", 35, 6f, 5f,  1300, 0,   VoidSchool, .6f),     // Shadow Echo
            new ReaverArtInfo(17, 19, R, "2411208", 50, 14f, 5f,  2400, 0,   VoidSchool, .6f),     // Soul Rend
            new ReaverArtInfo(9, 18, B, "11292930", 35, 6f,  0f,  1300, 0,   PhysicalSchool, 1f),  // Reaving Arc
            new ReaverArtInfo(9, 19, D, "2220176",  50, 14f, 0f,  1500, 300, PhysicalSchool, .5f), // Grave Quake
            new ReaverArtInfo(13, 18, B, "21604437", 35, 8f, 5f,  1600, 0,   VoidSchool, .6f),     // Soul Brand
            new ReaverArtInfo(13, 19, R, "51193140", 60, 45f, -1f, 0,   0,   VoidSchool, 0f),      // Reaper's Ascension
            new ReaverArtInfo(14, 18, B, "2220176", 40, 8f,  5f,  2400, 0,   PhysicalSchool, 1f),  // Gravebreaker
            new ReaverArtInfo(14, 19, R, "13424805", 55, 16f, 5f, 3200, 0,   PhysicalSchool, 1f),  // Marrow Crush
            new ReaverArtInfo(18, 18, B, "2411208", 35, 6f,  5f,  1500, 0,   VoidSchool, .6f),     // Devour
            new ReaverArtInfo(18, 19, W, "8349960", 0,  30f, -1f, 0,    0,   VoidSchool, 0f),      // Blood Pact
            new ReaverArtInfo(4, 18, W, "1071840",  40, 18f, 0f,  500,  0,   VoidSchool, 0f),      // Dread Howl
            new ReaverArtInfo(4, 19, D, "19328580", 45, 14f, 20f, 1000, 400, VoidSchool, 0f),      // Instill Terror
            new ReaverArtInfo(8, 18, W, "8349960",  40, 18f, -1f, 0,    0,   VoidSchool, 0f),      // Soul Barrier
            new ReaverArtInfo(8, 19, W, "38953983", 50, 40f, -1f, 0,    0,   VoidSchool, 0f),      // Undying
            new ReaverArtInfo(10, 18, B, "19059884", 35, 8f, 20f, 300,  0,   VoidSchool, 0f),      // Mutual Torment
            new ReaverArtInfo(10, 19, D, "2220176", 50, 14f, 0f,  800,  350, VoidSchool, 0f),      // Atonia
            new ReaverArtInfo(15, 18, W, "51193140", 0, 25f, -1f, 0,    0,   VoidSchool, 0f),      // Dark Ritual
            new ReaverArtInfo(15, 19, W, "38953983", 55, 24f, -1f, 0,   0,   VoidSchool, 0f)       // Emit Vitae
        };

        internal const int MaxSouls = 10;
        internal const int MaxCorruption = 5;
        private const float CorruptionDuration = 15f;
        private const float ReaverGlobalCooldown = 1.1f;
        private const float SoulFadeDelay = 20f;
        private const float VeilstepWindow = 5f;
        private const float ReaverComboWindow = 6f;
        private const string ReaverSpellPrefix = "ar_reaver_";
        private const string ReaverScrollPrefix = "ar_reaver_scroll_";
        private static readonly Color VoidViolet = new Color(.62f, .32f, 1f);
        private static readonly Color Crimson = new Color(.86f, .12f, .24f);
        private static readonly Color Venom = new Color(.45f, .85f, .30f);

        private int reaverSouls;
        private float nextSoulFade, reaverGlobalUntil;
        private readonly float[] reaverCooldowns = new float[ReaverArts.Length];
        private readonly Spell[] reaverSpells = new Spell[ReaverArts.Length];
        private readonly Item[] reaverScrolls = new Item[ReaverArts.Length];
        private readonly Dictionary<Character, (int Stacks, float Until)> corruption = new Dictionary<Character, (int Stacks, float Until)>();
        private readonly Dictionary<Character, float> reaperMarks = new Dictionary<Character, float>();
        private readonly Dictionary<Character, float> soulBrands = new Dictionary<Character, float>();
        private (Character Target, float Until) veilstep;
        private (ReaverArt Art, float Until) reaverCombo;
        private float shroudUntil, ascensionUntil, bloodPactUntil, undyingUntil;

        internal static bool IsReaver(Stats stats) => stats != null && GameData.ClassDB?.Reaver != null
            && stats.CharacterClass == GameData.ClassDB.Reaver;
        internal static bool ReaverActive => IsReaver(GameData.PlayerStats) && FusionTestSession.IsActive(GameData.PlayerStats);
        internal static IReadOnlyList<ReaverArt> ReaverAvailableArts { get; } = Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().ToArray();

        internal int ReaverSouls => reaverSouls;
        internal static string ReaverArtName(ReaverArt art) => ReaverConstellations.KeystoneName(ReaverArts[(int)art].Branch, ReaverArts[(int)art].Node);
        internal static ReaverRole ReaverRoleOf(ReaverArt art) => ReaverArts[(int)art].Role;
        private static string ReaverKey(ReaverArt art) => "reaver_" + (int)art;
        internal int ReaverRank(ReaverArt art) => Rank(ReaverKey(art));
        private static bool ReaverPayoff(ReaverArt art) => ReaverArts[(int)art].Role is ReaverRole.Detonator or ReaverRole.Reaper;

        internal static bool TryReaverArt(int branch, int node, out ReaverArt art)
        {
            for (int i = 0; i < ReaverArts.Length; i++)
                if (ReaverArts[i].Branch == branch && ReaverArts[i].Node == node) { art = (ReaverArt)i; return true; }
            art = default;
            return false;
        }

        internal bool OwnReaverArt(ReaverArt art) => ReaverActive
            && worldroot.CurrentAtlas.IsReaver && worldroot.CurrentAtlas.Owned[ReaverArts[(int)art].Branch, ReaverArts[(int)art].Node];

        private static bool DecodeReaver(string id, out ReaverArt art) => DecodeReaverId(id, ReaverSpellPrefix, out art);

        private static bool DecodeReaverId(string id, string prefix, out ReaverArt art)
        {
            art = default;
            if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal)
                || !int.TryParse(id.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index < 0 || index >= ReaverArts.Length || id.Length != prefix.Length + (index < 10 ? 1 : 2)) return false;
            art = (ReaverArt)index;
            return true;
        }

        internal static bool IsReaverKeystoneSpell(Spell spell) => DecodeReaver(spell?.Id, out _);

        private static Spell ReaverSource(ReaverArt art)
        {
            string id = ReaverArts[(int)art].Source;
            return GameData.SpellDatabase?.SpellDatabase?.FirstOrDefault(spell => spell && spell.Id == id);
        }

        internal Spell ReaverSpell(ReaverArt art)
        {
            int index = (int)art;
            if (reaverSpells[index] != null) return reaverSpells[index];
            var info = ReaverArts[index];
            var spell = ScriptableObject.CreateInstance<Spell>();
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = ReaverSpellPrefix + index;
            spell.name = spell.SpellName = ReaverArtName(art);
            spell.Type = info.Power > 0 ? Spell.SpellType.Damage : Spell.SpellType.Beneficial;
            spell.MyDamageType = info.School;
            spell.SpellIcon = ReaverKeystoneIcon(art) ?? ReaverSource(art)?.SpellIcon;
            reaverSpells[index] = spell;
            return spell;
        }

        private static float ReaverRadius(ReaverArt art) => art switch
        {
            ReaverArt.CrimsonTide => 6f,
            ReaverArt.CallOfSuffering or ReaverArt.DreadHowl => 8f,
            ReaverArt.Backlash or ReaverArt.GraveQuake or ReaverArt.Atonia => 6f,
            ReaverArt.ReavingArc => 5f,
            ReaverArt.RiftCleave or ReaverArt.EventHorizon => 5f,
            ReaverArt.EmitVitae => 12f,
            _ => 0f
        };

        internal void UpdateReaverCard(Spell spell, ReaverArt art, Stats player)
        {
            if (spell == null || player == null) return;
            var info = ReaverArts[(int)art];
            spell.ManaCost = ReaverMana(art, player);
            spell.Cooldown = ReaverRecharge(art);
            spell.SpellChargeTime = 0f;
            spell.SpellRange = info.Range > 0f ? info.Range : ReaverRadius(art);
            string range = info.Range > 0f ? $" · {info.Range:0}m" : info.Range == 0f ? $" · {ReaverRadius(art):0}m around you" : " · Self";
            string cost = info.Mana > 0 ? $"{spell.ManaCost} mana" : art == ReaverArt.BloodPact ? "10% of current health" : "No mana";
            int rank = ReaverRank(art);
            spell.SpellDesc = ReaverDescription(art, player)
                + $"\n{cost} · Instant · {ReaverRecharge(art):0.#}s recharge{range}" + (rank > 0 ? $" · Rank +{rank}" : "");
        }

        internal float ReaverCooldownRemaining(ReaverArt art) =>
            Math.Max(0f, Math.Max(reaverCooldowns[(int)art], reaverGlobalUntil) - Time.time);

        private int ReaverMana(ReaverArt art, Stats player) => ReaverArts[(int)art].Mana <= 0 ? 0
            : Mathf.Max(1, Mathf.RoundToInt(ReaverArts[(int)art].Mana * PaladinManaLevelShare(player?.Level ?? 1) * (1f - ReaverManaCut(art))));

        // --- Spell tiers: five perks per role, unlocked at fusion ranks +2, +4, +6, +8 and +10 -----------------------

        internal static string[] ReaverTierPerks(ReaverArt art) => ReaverArts[(int)art].Role switch
        {
            ReaverRole.Builder => new[]
            {
                "10% shorter recharge.",
                "Applies 1 extra Corruption.",
                "+10% damage to a target already carrying 3 or more Corruption.",
                "Grants 1 extra Soul.",
                "Your next Detonator or Reaper gains +25% instead of +15% from the Builder combo."
            },
            ReaverRole.Detonator => new[]
            {
                "10% lower mana cost.",
                "+10% damage.",
                "15% shorter recharge.",
                "+15% damage.",
                "Hitting 3 or more enemies with one cast grants 1 Soul."
            },
            ReaverRole.Reaper => new[]
            {
                "10% lower mana cost.",
                "+12% damage to enemies at or below 35% health.",
                "15% shorter recharge.",
                "+15% damage.",
                "A killing blow refunds half the recharge and grants 1 Soul."
            },
            _ => new[]
            {
                "10% shorter recharge.",
                "Casting heals you for 4% of your max health.",
                "Casting grants 1 Soul.",
                "A further 15% shorter recharge (25% in total).",
                "Casting raises your armor by 10% for 10s."
            }
        };

        internal AtlasTextSection ReaverTierSection(ReaverArt art) =>
            KeystoneMilestoneRows(ReaverTierPerks(art), ReaverRank(art), nodeOwned: true);

        private float ReaverManaCut(ReaverArt art) =>
            ReaverPayoff(art) && ReaverRank(art) >= 2 ? .10f : 0f;

        internal float ReaverRecharge(ReaverArt art)
        {
            var info = ReaverArts[(int)art];
            int rank = ReaverRank(art);
            float cut = info.Role switch
            {
                ReaverRole.Builder => rank >= 2 ? .10f : 0f,
                ReaverRole.Warden => rank >= 8 ? .25f : rank >= 2 ? .10f : 0f,
                _ => rank >= 6 ? .15f : 0f
            };
            return info.Recharge * (1f - cut);
        }

        private int reaverCastHits;
        private bool reaverCastKill;
        private float reaverComboBonus = .15f;

        // Perks that follow a whole cast rather than a single hit.
        private void ApplyReaverCastTiers(Stats player, ReaverArt art)
        {
            var info = ReaverArts[(int)art];
            int rank = ReaverRank(art);
            switch (info.Role)
            {
                case ReaverRole.Detonator:
                    if (rank >= 10 && reaverCastHits >= 3) GainSouls(1);
                    break;
                case ReaverRole.Reaper:
                    if (rank >= 10 && reaverCastKill)
                    {
                        reaverCooldowns[(int)art] -= ReaverRecharge(art) / 2f;
                        GainSouls(1);
                    }
                    break;
                case ReaverRole.Warden:
                    if (rank >= 4) player.HealMe(Mathf.Max(1, Pct(player.CurrentMaxHP, 4)));
                    if (rank >= 6) GainSouls(1);
                    if (rank >= 10) FortifyRank(player.Myself, 10, 10f, defenseKey: ReaverKey(art));
                    break;
            }
        }

        private static bool HasReaverTwoHander
        {
            get
            {
                var weapon = HeroicSlots.EffectiveItem(GameData.PlayerInv?.EquipmentSlots?.FirstOrDefault(slot =>
                    slot != null && EquipmentSlotType(slot) == Item.SlotType.Primary));
                return weapon != null && weapon.ThisWeaponType == Item.WeaponType.TwoHandMelee && weapon.WeaponDmg > 0;
            }
        }

        // Base power is the level-35 figure, scaled linearly down to level 1, like the Paladin keystones; fusion rank scales it.
        private int ReaverDamage(Stats player, ReaverArt art, float power)
        {
            var info = ReaverArts[(int)art];
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, ReaverSpell(art), false);
            float flat = info.WeaponShare > 0f ? PhysicalSpellFlat(player, false) * info.WeaponShare : 0f;
            float school = info.School == PhysicalSchool ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            float amount = power * Mathf.Clamp(player.Level, 1, 35) / 35f + flat;
            amount = RankedDamage(amount, ReaverRank(art));
            return Mathf.Max(1, Mathf.RoundToInt(amount * (1f + general / 100f) * (1f + specific / 100f)
                * (1f + school / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        // Temporary multipliers from Reaper's Mark, Ascension, Blood Pact, the builder combo and rank perks.
        private float ReaverMultiplier(ReaverArt art, Character foe)
        {
            float bonus = 0f;
            if (foe != null && reaperMarks.TryGetValue(foe, out float marked) && marked > Time.time) bonus += .12f;
            if (ascensionUntil > Time.time) bonus += .30f;
            if (bloodPactUntil > Time.time) bonus += .20f;
            int rank = ReaverRank(art);
            var role = ReaverArts[(int)art].Role;
            if (ReaverPayoff(art))
            {
                if (reaverCombo.Until > Time.time) bonus += reaverComboBonus;
                if (rank >= 8) bonus += .15f;
            }
            if (role == ReaverRole.Builder && rank >= 6 && CorruptionOn(foe) >= 3) bonus += .10f;
            if (role == ReaverRole.Detonator && rank >= 4) bonus += .10f;
            if (role == ReaverRole.Reaper && rank >= 4 && foe != null && foe.MyStats != null
                && foe.MyStats.CurrentHP <= foe.MyStats.CurrentMaxHP * .35f) bonus += .12f;
            return 1f + bonus;
        }

        internal int CorruptionOn(Character target) =>
            target != null && corruption.TryGetValue(target, out var entry) && entry.Until > Time.time ? entry.Stacks : 0;

        private void Corrupt(Character target, int stacks = 1)
        {
            if (target == null || !target.Alive || stacks <= 0) return;
            int now = Math.Min(MaxCorruption, CorruptionOn(target) + stacks);
            corruption[target] = (now, Time.time + CorruptionDuration);
        }

        // Builders apply one extra Corruption from fusion rank +4.
        private void BuilderCorrupt(ReaverArt art, Character target, int stacks = 1) =>
            Corrupt(target, stacks + (ReaverRank(art) >= 4 ? 1 : 0));

        private int ConsumeCorruption(Character target)
        {
            int stacks = CorruptionOn(target);
            if (target != null) corruption.Remove(target);
            return stacks;
        }

        private void GainSouls(int amount)
        {
            if (amount <= 0) return;
            reaverSouls = Math.Min(MaxSouls, reaverSouls + amount);
            nextSoulFade = Time.time + SoulFadeDelay;
        }

        private int SpendSouls(int most)
        {
            int spent = Math.Min(most, reaverSouls);
            reaverSouls -= spent;
            return spent;
        }

        private void UpdateReaver(Stats player)
        {
            if (corruption.Count > 0)
            {
                foreach (var entry in corruption.ToArray())
                {
                    var foe = entry.Key;
                    if (foe == null) { corruption.Remove(foe); continue; }
                    if (!foe.Alive)
                    {
                        // A corrupted enemy's death feeds the Reaver a Soul.
                        if (entry.Value.Until > Time.time && ReaverActive) GainSouls(1);
                        corruption.Remove(foe);
                    }
                    else if (entry.Value.Until <= Time.time) corruption.Remove(foe);
                }
            }
            if (soulBrands.Count > 0)
            {
                foreach (var entry in soulBrands.ToArray())
                {
                    if (entry.Key == null) { soulBrands.Remove(entry.Key); continue; }
                    if (!entry.Key.Alive && entry.Value > Time.time && ReaverActive)
                    {
                        GainSouls(3);
                        ReportSpellResult(ReaverArtName(ReaverArt.SoulBrand), "claims 3 Souls.");
                    }
                    if (!entry.Key.Alive || entry.Value <= Time.time) soulBrands.Remove(entry.Key);
                }
            }
            if (reaperMarks.Count > 0)
                foreach (var expired in reaperMarks.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time)
                    .Select(entry => entry.Key).ToArray()) reaperMarks.Remove(expired);
            // Undying: once, a fall below 20% health is caught and healed.
            if (undyingUntil > Time.time && player != null && player.Myself != null && player.Myself.Alive
                && player.CurrentHP < player.CurrentMaxHP / 5)
            {
                undyingUntil = 0f;
                player.HealMe(Pct(player.CurrentMaxHP, 25));
                ReaverEffect(ReaverArt.Undying, player.transform.position, 1.2f, Crimson);
                ReportSpellResult(ReaverArtName(ReaverArt.Undying), "refuses death and restores 25% health.");
            }
            if (reaverSouls > 0 && Time.time >= nextSoulFade && ascensionUntil <= Time.time)
            {
                reaverSouls--;
                nextSoulFade = Time.time + 2f;
            }
        }

        private void ResetReaverRuntime()
        {
            corruption.Clear();
            reaperMarks.Clear();
            soulBrands.Clear();
            reaverSouls = 0;
            veilstep = default;
            reaverCombo = default;
            shroudUntil = ascensionUntil = bloodPactUntil = undyingUntil = 0f;
            Array.Clear(reaverCooldowns, 0, reaverCooldowns.Length);
            reaverGlobalUntil = 0f;
        }

        internal bool CastReaverArt(ReaverArt art)
        {
            Status = null;
            var player = GameData.PlayerStats;
            if (!OwnReaverArt(art)) { Status = "Allocate this keystone in the Reaver Grand Atlas."; return false; }
            if (!CanCastKeystone(player) || pendingKeystoneCast.HasValue) { Status = "Wait until you can cast again."; return false; }
            if (ReaverCooldownRemaining(art) > 0f) { Status = "Ability is cooling down."; return false; }
            var info = ReaverArts[(int)art];
            var caster = player.Myself;
            Character target = null;
            if (info.Range > 0f)
            {
                target = AsCharacter(GameData.PlayerControl?.CurrentTarget);
                if (!CanOpenAgainst(target, caster) || !Near(caster, target, info.Range) || !Visible(target))
                { Status = "Select an eligible target in range and line of sight."; return false; }
                if (art == ReaverArt.Veilstep && !TryVeilstepLanding(caster, target, out _))
                { Status = "No room to step behind that target."; return false; }
            }
            else if (info.Range == 0f && !EnemiesNear(caster, caster.transform.position, ReaverRadius(art)).Any(Visible))
            { Status = "No enemies close enough."; return false; }
            if (art == ReaverArt.ReapersAscension && reaverSouls < 5) { Status = "Requires at least 5 Souls."; return false; }
            if (art == ReaverArt.BloodPact && player.CurrentHP <= player.CurrentMaxHP / 5) { Status = "Too wounded to make a Blood Pact."; return false; }
            int mana = ReaverMana(art, player);
            if (player.CurrentMana < mana) { Status = $"Requires {mana} mana."; return false; }
            player.CurrentMana -= mana;
            reaverCooldowns[(int)art] = Time.time + ReaverRecharge(art);
            reaverGlobalUntil = Time.time + ReaverGlobalCooldown;
            var animator = caster.GetMyAnim();
            animator?.ResetTrigger("CastAtkEnd");
            animator?.SetTrigger("CastAtk");
            Schedule(player, .35f, () => { if (caster) caster.GetMyAnim()?.SetTrigger("CastAtkEnd"); });
            reaverCastHits = 0;
            reaverCastKill = false;
            ReleaseReaverArt(player, art, target);
            ApplyReaverCastTiers(player, art);
            // Builder → payoff combo: the next Detonator or Reaper within 6s is stronger; a different family adds a Soul.
            if (info.Role == ReaverRole.Builder)
            {
                reaverCombo = (art, Time.time + ReaverComboWindow);
                reaverComboBonus = ReaverRank(art) >= 10 ? .25f : .15f;
            }
            else if (ReaverPayoff(art) && reaverCombo.Until > Time.time)
            {
                if (GrandAtlas.MotherOf(ReaverArts[(int)reaverCombo.Art].Branch) != GrandAtlas.MotherOf(info.Branch)) GainSouls(1);
                reaverCombo = default;
            }
            return true;
        }

        private int ReaverStrike(Stats player, ReaverArt art, Character foe, float power, bool periodic = false, GameData.DamageType? school = null)
        {
            if (foe == null || !foe.Alive || power <= 0f) return 0;
            var spell = ReaverSpell(art);
            int amount = Mathf.Max(1, Mathf.RoundToInt(ReaverDamage(player, art, power) * ReaverMultiplier(art, foe)));
            int dealt = Hit(player.Myself, foe, amount, canOpen: true, type: school ?? ReaverArts[(int)art].School,
                spellName: spell.SpellName, periodic: periodic, spellSource: spell);
            if (dealt > 0 && ascensionUntil > Time.time) player.HealMe(Mathf.Max(1, Pct(dealt, 10)));
            if (dealt > 0 && !periodic)
            {
                reaverCastHits++;
                if (!foe.Alive) reaverCastKill = true;
            }
            return dealt;
        }

        private void ReaverDot(Stats player, ReaverArt art, Character foe, float perTick, int ticks, float interval, GameData.DamageType? school = null)
        {
            for (int i = 1; i <= ticks; i++)
                Schedule(player, interval * i, () =>
                {
                    if (foe && foe.Alive && player && player.Myself && player.Myself.Alive) ReaverStrike(player, art, foe, perTick, periodic: true, school: school);
                });
        }

        private Character[] ReaverArea(Character caster, Vector3 center, float radius, int limit) =>
            EnemiesNear(caster, center, radius).Where(Visible).OrderBy(foe => (foe.transform.position - center).sqrMagnitude).Take(limit).ToArray();

        private void ReaverTaunt(Character caster, Character foe, int hate)
        {
            if (foe == null || !foe.Alive || foe.MyNPC == null) return;
            foe.MyNPC.AggroOn(caster);
            var threat = foe.MyNPC.GetAggroSlot(caster);
            if (threat != null) threat.Hate += hate;
        }

        private void ReleaseReaverArt(Stats player, ReaverArt art, Character target)
        {
            var caster = player.Myself;
            var info = ReaverArts[(int)art];
            string name = ReaverArtName(art);
            var self = caster.transform.position;
            int builderSouls = ReaverRank(art) >= 8 ? 2 : 1;
            switch (art)
            {
                // ---------------- Void Spellblade ----------------
                case ReaverArt.VoidEdge:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { BuilderCorrupt(art, target); GainSouls(builderSouls); }
                    break;
                case ReaverArt.RiftCleave:
                {
                    var center = target.transform.position;
                    ReaverEffect(art, center, 1.25f, VoidViolet);
                    KeystoneVisuals.Wave(center, ReaverRadius(art), VoidViolet, .22f, .55f);
                    var foes = new[] { target }.Concat(ReaverArea(caster, center, ReaverRadius(art), 5).Where(foe => foe != target)).Take(5).ToArray();
                    int consumed = 0;
                    foreach (var foe in foes)
                    {
                        int stacks = ConsumeCorruption(foe);
                        consumed += stacks;
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                    }
                    GainSouls(Math.Min(3, consumed / 2));
                    if (consumed > 0) ReportSpellResult(name, $"detonates {consumed} Corruption.");
                    break;
                }
                case ReaverArt.HexingStrike:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0)
                    {
                        BuilderCorrupt(art, target);
                        GainSouls(builderSouls);
                        ReaverDot(player, art, target, info.PerStack, 4, 2f);
                    }
                    break;
                case ReaverArt.Unmaking:
                {
                    int souls = SpendSouls(3);
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power * (1f + .15f * CorruptionOn(target) + .10f * souls));
                    if (souls > 0) ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.NullMantle:
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    Ward(caster, Pct(player.CurrentMaxHP, 18), 12f, spellName: name);
                    FortifyRank(caster, 15, 12f, defenseKey: ReaverKey(art));
                    GainSouls(1);
                    break;
                case ReaverArt.Backlash:
                {
                    bool warded = barriers.TryGetValue(caster, out var ward) && ward.Amount > 0 && ward.Expires > Time.time;
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), VoidViolet, .25f, .6f);
                    foreach (var foe in ReaverArea(caster, self, ReaverRadius(art), 8))
                        ReaverStrike(player, art, foe, (info.Power + info.PerStack * ConsumeCorruption(foe)) * (warded ? 1.3f : 1f));
                    if (warded) ReportSpellResult(name, "lashes out through your ward.");
                    break;
                }
                case ReaverArt.WeaveOfRuin:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    BuilderCorrupt(art, target);
                    GainSouls(builderSouls);
                    ReaverDot(player, art, target, info.Power, 6, 2f);
                    Schedule(player, 12f, () => { if (target && target.Alive) Corrupt(target); });
                    break;
                case ReaverArt.Collapse:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    // Each consumed stack leaps to a nearby enemy.
                    foreach (var foe in ReaverArea(caster, target.transform.position, 6f, 6).Where(foe => foe != target).Take(stacks))
                        Corrupt(foe);
                    break;
                }
                case ReaverArt.VoidLance:
                    KeystoneVisuals.Bolt(self + Vector3.up, target.transform.position + Vector3.up, VoidViolet, .14f);
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { BuilderCorrupt(art, target); GainSouls(builderSouls); }
                    break;
                case ReaverArt.EventHorizon:
                {
                    var center = target.transform.position;
                    ReaverEffect(art, center, 1.4f, VoidViolet);
                    for (int pulse = 0; pulse < 3; pulse++)
                    {
                        bool first = pulse == 0;
                        Schedule(player, pulse * 1f, () =>
                        {
                            KeystoneVisuals.Wave(center, ReaverRadius(art), VoidViolet, .2f, .5f);
                            foreach (var foe in ReaverArea(caster, center, ReaverRadius(art), 8))
                            {
                                ReaverStrike(player, art, foe, info.Power + info.PerStack * CorruptionOn(foe));
                                if (first) TryKeystoneRoot(caster, foe, 3f, EnemyDebuff.Root);
                            }
                        });
                    }
                    break;
                }

                // ---------------- Shadow Assassin ----------------
                case ReaverArt.Veilstep:
                {
                    var from = self;
                    if (TryVeilstepLanding(caster, target, out var landing)) Blink(caster, landing, target);
                    KeystoneVisuals.Bolt(from + Vector3.up, caster.transform.position + Vector3.up, VoidViolet, .12f);
                    ReaverEffect(art, from, .8f, VoidViolet);
                    ReaverEffect(art, target.transform.position, .8f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { BuilderCorrupt(art, target); GainSouls(builderSouls); }
                    veilstep = (target, Time.time + VeilstepWindow);
                    break;
                }
                case ReaverArt.SeveringAmbush:
                {
                    int souls = SpendSouls(5);
                    bool ambush = veilstep.Target == target && veilstep.Until > Time.time;
                    float bonus = 1f + .12f * souls + .08f * CorruptionOn(target) + (ambush ? .40f : 0f) + TakeShroud();
                    ReaverEffect(art, target.transform.position, 1.15f, Crimson);
                    ReaverStrike(player, art, target, info.Power * bonus);
                    if (ambush) veilstep = default;
                    if (souls > 0 || ambush)
                        ReportSpellResult(name, (souls > 0 ? $"spends {souls} Souls" : "strikes") + (ambush ? " from the shadows." : "."));
                    break;
                }
                case ReaverArt.ReapersMark:
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    ReaverStrike(player, art, target, info.Power);
                    reaperMarks[target] = Time.time + 12f;
                    BuilderCorrupt(art, target, 2);
                    GainSouls(builderSouls);
                    ReportSpellResult(name, $"marks {target.MyStats?.MyName}: your Reaver spells deal 12% more to it.");
                    break;
                case ReaverArt.FinalCut:
                {
                    int souls = SpendSouls(MaxSouls);
                    bool marked = reaperMarks.Remove(target);
                    ReaverEffect(art, target.transform.position, 1.3f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + .08f * souls + (marked ? .30f : 0f) + TakeShroud()));
                    ReportSpellResult(name, $"spends {souls} Souls" + (marked ? " and claims the mark." : "."));
                    break;
                }
                case ReaverArt.TwinFangs:
                    ReaverEffect(art, target.transform.position, .9f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) BuilderCorrupt(art, target);
                    Schedule(player, .25f, () =>
                    {
                        if (target && target.Alive && ReaverStrike(player, art, target, info.Power) > 0) Corrupt(target);
                    });
                    GainSouls(builderSouls);
                    break;
                case ReaverArt.Shroud:
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    Ward(caster, Pct(player.CurrentMaxHP, 15), 8f, spellName: name);
                    foreach (var foe in EnemiesNear(caster, self, 15f))
                    {
                        var threat = foe.MyNPC?.GetAggroSlot(caster);
                        if (threat != null) threat.Hate /= 2;
                    }
                    shroudUntil = Time.time + 8f;
                    GainSouls(1);
                    ReportSpellResult(name, "veils you: enemies lose half their hatred and your next Reaper strike deals 25% more.");
                    break;
                case ReaverArt.AtrophyBlade:
                    ReaverEffect(art, target.transform.position, 1f, Venom);
                    if (ReaverStrike(player, art, target, info.Power) > 0)
                    {
                        BuilderCorrupt(art, target);
                        GainSouls(builderSouls);
                        ArmorCrack(target, 10, 8f);
                        ReaverDot(player, art, target, info.PerStack, 5, 2f);
                    }
                    break;
                case ReaverArt.Wither:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.2f, Venom);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    if (stacks > 0) ReaverDot(player, art, target, 120f * stacks, 4, 2f);
                    break;
                }
                case ReaverArt.ShadowEcho:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    if (ReaverStrike(player, art, target, info.Power) > 0) { BuilderCorrupt(art, target); GainSouls(builderSouls); }
                    Schedule(player, 1f, () =>
                    {
                        if (!target || !target.Alive) return;
                        ReaverEffect(art, target.transform.position, .8f, VoidViolet);
                        ReaverStrike(player, art, target, info.Power * .6f);
                    });
                    break;
                case ReaverArt.SoulRend:
                {
                    int souls = SpendSouls(5);
                    ReaverEffect(art, target.transform.position, 1.2f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + .12f * souls + TakeShroud()));
                    if (souls > 0)
                    {
                        player.HealMe(Pct(player.CurrentMaxHP, 3 * souls));
                        ReportSpellResult(name, $"spends {souls} Souls and restores {3 * souls}% health.");
                    }
                    break;
                }

                // ---------------- Bloodletter ----------------
                case ReaverArt.Gorge:
                {
                    bool twoHanded = HasReaverTwoHander;
                    ReaverEffect(art, target.transform.position, 1.1f, Crimson);
                    int dealt = ReaverStrike(player, art, target, info.Power * (twoHanded ? 1.25f : 1f));
                    if (dealt > 0)
                    {
                        BuilderCorrupt(art, target);
                        GainSouls(builderSouls + (twoHanded ? 1 : 0));
                        player.HealMe(Mathf.Max(1, Pct(dealt, 20)));
                    }
                    break;
                }
                case ReaverArt.CrimsonTide:
                {
                    int souls = SpendSouls(MaxSouls);
                    ReaverEffect(art, self, 1.4f, Crimson);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), Crimson, .28f, .7f);
                    var foes = ReaverArea(caster, self, ReaverRadius(art), 8);
                    foreach (var foe in foes) ReaverStrike(player, art, foe, info.Power + info.PerStack * souls);
                    int heal = Pct(player.CurrentMaxHP, 3 * souls + 2 * foes.Length);
                    if (heal > 0) player.HealMe(heal);
                    ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.ReavingArc:
                {
                    bool twoHanded = HasReaverTwoHander;
                    ReaverEffect(art, self, 1.2f, Crimson);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), Crimson, .2f, .4f);
                    var foes = ReaverArea(caster, self, ReaverRadius(art), 5);
                    foreach (var foe in foes) if (ReaverStrike(player, art, foe, info.Power) > 0) BuilderCorrupt(art, foe);
                    GainSouls(builderSouls + (twoHanded ? 1 : 0));
                    break;
                }
                case ReaverArt.GraveQuake:
                    ReaverEffect(art, self, 1.4f, Crimson);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), Crimson, .3f, .7f);
                    foreach (var foe in ReaverArea(caster, self, ReaverRadius(art), 8))
                    {
                        int stacks = ConsumeCorruption(foe);
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * stacks);
                        if (stacks >= 3 && foe.Alive) Stun(caster, foe, 2f);
                    }
                    break;
                case ReaverArt.SoulBrand:
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    if (ReaverStrike(player, art, target, info.Power) > 0)
                    {
                        BuilderCorrupt(art, target);
                        soulBrands[target] = Time.time + 10f;
                        ReportSpellResult(name, "brands the target: if it dies within 10s you gain 3 Souls.");
                    }
                    break;
                case ReaverArt.ReapersAscension:
                {
                    int souls = SpendSouls(MaxSouls);
                    float seconds = 4f + .8f * souls;
                    ascensionUntil = Time.time + seconds;
                    ReaverEffect(art, self, 1.6f, Crimson);
                    KeystoneVisuals.Wave(self, 4f, Crimson, .35f, .9f);
                    ReportSpellResult(name, $"spends {souls} Souls: +30% Reaver damage and 10% lifesteal for {seconds:0.#}s.");
                    break;
                }
                case ReaverArt.Gravebreaker:
                {
                    bool twoHanded = HasReaverTwoHander;
                    ReaverEffect(art, target.transform.position, 1.2f, Crimson);
                    if (ReaverStrike(player, art, target, info.Power) > 0)
                    {
                        ArmorCrack(target, 15, 10f);
                        BuilderCorrupt(art, target);
                        GainSouls(builderSouls + (twoHanded ? 1 : 0));
                    }
                    break;
                }
                case ReaverArt.MarrowCrush:
                {
                    int souls = SpendSouls(5);
                    ReaverEffect(art, target.transform.position, 1.3f, Crimson);
                    ReaverStrike(player, art, target, info.Power * (1f + .12f * souls));
                    if (souls >= 3 && target.Alive) Stun(caster, target, 2f);
                    if (souls > 0) ReportSpellResult(name, $"spends {souls} Souls.");
                    break;
                }
                case ReaverArt.Devour:
                {
                    ReaverEffect(art, target.transform.position, 1f, Crimson);
                    int dealt = ReaverStrike(player, art, target, info.Power);
                    if (dealt > 0)
                    {
                        player.HealMe(Mathf.Max(1, Pct(dealt, 30)));
                        BuilderCorrupt(art, target);
                        GainSouls(builderSouls);
                    }
                    break;
                }
                case ReaverArt.BloodPact:
                {
                    int cost = Pct(player.CurrentHP, 10);
                    player.CurrentHP = Math.Max(1, player.CurrentHP - cost);
                    GainSouls(3);
                    bloodPactUntil = Time.time + 10f;
                    ReaverEffect(art, self, 1.1f, Crimson);
                    ReportSpellResult(name, $"costs {cost} health: 3 Souls and +20% Reaver damage for 10s.");
                    break;
                }

                // ---------------- Dread Warden ----------------
                case ReaverArt.CallOfSuffering:
                {
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), VoidViolet, .25f, .8f);
                    var foes = ReaverArea(caster, self, ReaverRadius(art), 10);
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power);
                        ReaverTaunt(caster, foe, Mathf.Max(400, ReaverDamage(player, art, info.Power) * 4));
                        Corrupt(foe);
                    }
                    GainSouls(Math.Min(3, foes.Length));
                    FortifyRank(caster, 25, 10f, defenseKey: ReaverKey(art));
                    ReportSpellResult(name, $"draws {foes.Length} {(foes.Length == 1 ? "enemy" : "enemies")} to you.");
                    break;
                }
                case ReaverArt.SharedDoom:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.15f, VoidViolet);
                    KeystoneVisuals.Bolt(self + Vector3.up, target.transform.position + Vector3.up, VoidViolet, .1f);
                    int dealt = ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    if (dealt > 0)
                    {
                        GainSouls(1);
                        Ward(caster, Mathf.Max(1, Pct(dealt, 60)), 10f, spellName: name);
                    }
                    break;
                }
                case ReaverArt.DreadHowl:
                {
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), VoidViolet, .3f, .8f);
                    var foes = ReaverArea(caster, self, ReaverRadius(art), 10);
                    foreach (var foe in foes)
                    {
                        ReaverStrike(player, art, foe, info.Power);
                        ReaverTaunt(caster, foe, Mathf.Max(300, ReaverDamage(player, art, info.Power) * 3));
                        TryKeystoneRoot(caster, foe, 3f, EnemyDebuff.Root);
                        Corrupt(foe);
                    }
                    GainSouls(Math.Min(2, foes.Length));
                    break;
                }
                case ReaverArt.InstillTerror:
                {
                    int stacks = ConsumeCorruption(target);
                    ReaverEffect(art, target.transform.position, 1.2f, VoidViolet);
                    ReaverStrike(player, art, target, info.Power + info.PerStack * stacks);
                    float stun = Math.Min(3f, stacks / 2);
                    if (stun > 0f && target.Alive) Stun(caster, target, stun);
                    break;
                }
                case ReaverArt.SoulBarrier:
                    ReaverEffect(art, self, 1.1f, VoidViolet);
                    Ward(caster, Pct(player.CurrentMaxHP, 10 + 4 * reaverSouls), 12f, spellName: name);
                    GainSouls(1);
                    break;
                case ReaverArt.Undying:
                {
                    int souls = SpendSouls(MaxSouls);
                    ReaverEffect(art, self, 1.3f, Crimson);
                    if (souls > 0)
                    {
                        player.HealMe(Pct(player.CurrentMaxHP, 6 * souls));
                        Ward(caster, Pct(player.CurrentMaxHP, 4 * souls), 10f, spellName: name);
                    }
                    undyingUntil = Time.time + 20f;
                    ReportSpellResult(name, $"spends {souls} Souls. For 20s, falling below 20% health restores 25% once.");
                    break;
                }
                case ReaverArt.MutualTorment:
                    ReaverEffect(art, target.transform.position, 1f, VoidViolet);
                    ReaverTaunt(caster, target, 300);
                    BuilderCorrupt(art, target);
                    GainSouls(builderSouls);
                    for (int i = 1; i <= 6; i++)
                        Schedule(player, 2f * i, () =>
                        {
                            if (!target || !target.Alive || !caster || !caster.Alive) return;
                            int tick = ReaverStrike(player, art, target, info.Power, periodic: true);
                            if (tick > 0) player.HealMe(Mathf.Max(1, Pct(tick, 20)));
                        });
                    break;
                case ReaverArt.Atonia:
                    ReaverEffect(art, self, 1.3f, VoidViolet);
                    KeystoneVisuals.Wave(self, ReaverRadius(art), VoidViolet, .25f, .6f);
                    foreach (var foe in ReaverArea(caster, self, ReaverRadius(art), 8))
                    {
                        ReaverStrike(player, art, foe, info.Power + info.PerStack * ConsumeCorruption(foe));
                        ArmorCrack(foe, 20, 10f);
                    }
                    break;
                case ReaverArt.DarkRitual:
                {
                    int cost = Pct(player.CurrentMaxHP, 8);
                    player.CurrentHP = Math.Max(1, player.CurrentHP - cost);
                    int restored = RestoreMana(player, Pct(player.GetCurrentMaxMana(), 15), name);
                    GainSouls(2);
                    ReaverEffect(art, self, 1f, Crimson);
                    ReportSpellResult(name, $"trades {cost} health for {restored} mana and 2 Souls.");
                    break;
                }
                case ReaverArt.EmitVitae:
                {
                    int souls = SpendSouls(MaxSouls);
                    ReaverEffect(art, self, 1.4f, Crimson);
                    int healed = 0;
                    foreach (var ally in Allies(caster).Where(ally => ally != null && ally.Alive && ally.MyStats != null
                        && Near(caster, ally, ReaverRadius(art))).Distinct())
                    {
                        ally.MyStats.HealMe(Pct(ally.MyStats.CurrentMaxHP, 6 + 2 * souls));
                        healed++;
                    }
                    ReportSpellResult(name, $"spends {souls} Souls and mends {healed} {(healed == 1 ? "ally" : "allies")} for {6 + 2 * souls}% health.");
                    break;
                }
            }
        }

        private float TakeShroud()
        {
            if (shroudUntil <= Time.time) return 0f;
            shroudUntil = 0f;
            return .25f;
        }

        private static bool TryVeilstepLanding(Character caster, Character target, out Vector3 landing)
        {
            var origin = caster.transform.position;
            landing = origin;
            var behind = target.transform.position - target.transform.forward * 1.6f;
            if (!caster.GetComponent<CharacterController>()
                || !NavMesh.SamplePosition(behind, out var to, 1.2f, NavMesh.AllAreas)) return false;
            if (NavMesh.SamplePosition(origin, out var from, 1.1f, NavMesh.AllAreas)) landing = to.position + Vector3.up * (origin.y - from.position.y);
            else landing = to.position;
            return true;
        }

        private static void Blink(Character caster, Vector3 landing, Character target)
        {
            var controller = caster.GetComponent<CharacterController>();
            if (!controller) return;
            bool enabled = controller.enabled;
            controller.enabled = false;
            caster.transform.position = landing;
            var facing = Vector3.ProjectOnPlane(target.transform.position - landing, Vector3.up);
            if (facing.sqrMagnitude > .01f) caster.transform.rotation = Quaternion.LookRotation(facing);
            Physics.SyncTransforms();
            controller.enabled = enabled;
        }

        // Vanilla Reaver spell effect, recoloured toward violet, crimson or venom green.
        private static void ReaverEffect(ReaverArt art, Vector3 position, float scale, Color tint)
        {
            try
            {
                var source = ReaverSource(art);
                var effects = GameData.EffectDB?.SpellEffects;
                if (source != null && effects != null)
                {
                    int index = source.SpellResolveFXIndex;
                    if (index >= 0 && index < effects.Count && effects[index])
                    {
                        var layer = KeystoneSpellEffects.NativeLayer(effects[index], position, Quaternion.identity, scale, 2.5f,
                            name: "Reaver " + art + " FX");
                        if (layer != null)
                            foreach (var system in layer.GetComponentsInChildren<ParticleSystem>(true))
                            {
                                var main = system.main;
                                main.startColor = new ParticleSystem.MinMaxGradient(Color.Lerp(main.startColor.color, tint, .55f));
                            }
                    }
                    KeystoneSpellEffects.PlayNativeSound(source.CompleteSound, position, .7f);
                }
                KeystoneVisuals.Ring(position, .9f * scale, tint);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Reaver effect: " + exception.Message); }
        }

        internal string ReaverDescription(ReaverArt art, Stats player)
        {
            var info = ReaverArts[(int)art];
            int Dmg(float power) => player == null ? Mathf.RoundToInt(power) : ReaverDamage(player, art, power);
            int damage = Dmg(info.Power);
            int per = info.PerStack == 0 ? 0 : player == null ? info.PerStack : Dmg(info.Power + info.PerStack) - damage;
            int tickPer = player == null ? info.PerStack : Dmg(info.PerStack);
            string s = info.School == PhysicalSchool ? "physical" : info.School == PoisonSchool ? "poison" : "void";
            float r = ReaverRadius(art);
            string text = art switch
            {
                ReaverArt.VoidEdge => $"Cut the target with a void-charged blade for {damage} {s} damage.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.RiftCleave => $"Tear open a rift on the target. It and up to 4 enemies within {r:0}m take {damage} {s} damage, plus {per} per Corruption stack, which it consumes.\nGrants 1 Soul for every 2 Corruption consumed (up to 3).",
                ReaverArt.Veilstep => $"Step through the shadows behind the target and strike for {damage} {s} damage.\nApplies 1 Corruption and grants 1 Soul. For {VeilstepWindow:0}s, Severing Ambush on that target deals 40% more.",
                ReaverArt.SeveringAmbush => $"A killing cut for {damage} {s} damage.\nSpends up to 5 Souls: +12% damage each. +8% per Corruption on the target. +40% right after Veilstep.",
                ReaverArt.Gorge => $"A heavy reaving blow for {damage} {s} damage that heals you for 20% of the damage dealt.\nApplies 1 Corruption and grants 1 Soul. With a two-handed weapon: +25% damage and 1 more Soul.",
                ReaverArt.CrimsonTide => $"Spend every Soul in a crimson wave: up to 8 enemies within {r:0}m take {damage} {s} damage, plus {per} per Soul spent.\nHeals 3% of your max health per Soul, plus 2% per enemy hit.",
                ReaverArt.CallOfSuffering => $"Call every enemy within {r:0}m to you: each takes {damage} {s} damage, attacks you and gains 1 Corruption.\nYou gain +25% armor for 10s and 1 Soul per enemy (up to 3).",
                ReaverArt.SharedDoom => $"Bind your doom to the target's: {damage} {s} damage, plus {per} per Corruption stack, which it consumes.\nWards you for 60% of the damage dealt for 10s and grants 1 Soul.",
                ReaverArt.HexingStrike => $"A hexed cut for {damage} {s} damage, then {tickPer} {s} damage every 2s for 8s.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.Unmaking => $"Unmake the target for {damage} {s} damage.\n+15% per Corruption on the target (not consumed). Spends up to 3 Souls: +10% each.",
                ReaverArt.NullMantle => "Wrap yourself in null: a ward of 18% of your max health and +15% armor for 12s.\nGrants 1 Soul.",
                ReaverArt.Backlash => $"Lash out at up to 8 enemies within {r:0}m: {damage} {s} damage, plus {per} per Corruption, which it consumes.\n+30% damage while you have a ward.",
                ReaverArt.WeaveOfRuin => $"Weave ruin into the target: {damage} {s} damage every 2s for 12s.\nApplies 1 Corruption now and 1 more when it ends. Grants 1 Soul.",
                ReaverArt.Collapse => $"Collapse the target's Corruption: {damage} {s} damage, plus {per} per stack consumed.\nEach consumed stack leaps as 1 Corruption to a nearby enemy.",
                ReaverArt.VoidLance => $"Hurl a lance of void for {damage} {s} damage.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.EventHorizon => $"Open a horizon on the target: 3 pulses over 2s, each hitting up to 8 enemies within {r:0}m for {damage} {s} damage, plus {per} per Corruption (not consumed).\nThe first pulse roots them for 3s.",
                ReaverArt.ReapersMark => $"Mark the target for {damage} {s} damage: for 12s your Reaver spells deal 12% more to it.\nApplies 2 Corruption and grants 1 Soul.",
                ReaverArt.FinalCut => $"The final cut: {damage} {s} damage.\nSpends every Soul: +8% damage each. +30% against a marked target, consuming the mark.",
                ReaverArt.TwinFangs => $"Two quick cuts, each for {damage} {s} damage and 1 Corruption.\nGrants 1 Soul.",
                ReaverArt.Shroud => "Vanish into shadow: a ward of 15% of your max health for 8s, enemies near you lose half their hatred, and your next Reaper strike deals 25% more.\nGrants 1 Soul.",
                ReaverArt.AtrophyBlade => $"A withering cut for {damage} {s} damage, then {tickPer} {s} damage every 2s for 10s. Cracks armor by 10% for 8s.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.Wither => $"Wither the target: {damage} {s} damage, plus {per} per Corruption consumed, and more poison over 8s for each stack.",
                ReaverArt.ShadowEcho => $"Strike for {damage} {s} damage; a shadow echo repeats 60% of it a second later.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.SoulRend => $"Rend the target's soul for {damage} {s} damage.\nSpends up to 5 Souls: +12% damage and 3% of your max health healed each.",
                ReaverArt.ReavingArc => $"A wide reaving arc: up to 5 enemies within {r:0}m take {damage} {s} damage and 1 Corruption.\nGrants 1 Soul, 2 with a two-handed weapon.",
                ReaverArt.GraveQuake => $"Break the ground: up to 8 enemies within {r:0}m take {damage} {s} damage, plus {per} per Corruption consumed.\nEnemies that lose 3 or more stacks are stunned for 2s.",
                ReaverArt.SoulBrand => $"Brand the target for {damage} {s} damage and 1 Corruption.\nIf it dies within 10s, you gain 3 Souls.",
                ReaverArt.ReapersAscension => "Spend every Soul (at least 5) to ascend: +30% Reaver damage and 10% lifesteal on Reaver hits for 4s plus 0.8s per Soul. Souls do not fade while ascended.",
                ReaverArt.Gravebreaker => $"A grave-breaking blow for {damage} {s} damage that cracks armor by 15% for 10s.\nApplies 1 Corruption and grants 1 Soul, 2 with a two-handed weapon.",
                ReaverArt.MarrowCrush => $"Crush to the marrow for {damage} {s} damage.\nSpends up to 5 Souls: +12% damage each. Spending 3 or more stuns for 2s.",
                ReaverArt.Devour => $"Devour the target's life: {damage} {s} damage, healing you for 30% of it.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.BloodPact => "Pay 10% of your current health: gain 3 Souls and +20% Reaver damage for 10s.",
                ReaverArt.DreadHowl => $"Howl: up to 10 enemies within {r:0}m take {damage} {s} damage, turn on you, are rooted for 3s and gain 1 Corruption.\nGrants up to 2 Souls.",
                ReaverArt.InstillTerror => $"Terrify the target: {damage} {s} damage, plus {per} per Corruption consumed.\nStuns for 1s per 2 stacks consumed (up to 3s).",
                ReaverArt.SoulBarrier => "A barrier of souls: a ward of 10% of your max health, plus 4% per Soul you hold (not spent), for 12s.\nGrants 1 Soul.",
                ReaverArt.Undying => "Spend every Soul: heal 6% and ward 4% of your max health per Soul. For 20s, the first time you fall below 20% health you restore 25%.",
                ReaverArt.MutualTorment => $"Share your torment: the target attacks you and takes {damage} {s} damage every 2s for 12s; each tick heals you for 20% of it.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.Atonia => $"Up to 8 enemies within {r:0}m take {damage} {s} damage, plus {per} per Corruption consumed, and have their armor cracked by 20% for 10s.",
                ReaverArt.DarkRitual => "Trade 8% of your max health for 15% of your max mana and 2 Souls.",
                ReaverArt.EmitVitae => $"Spend every Soul to mend you and allies within {r:0}m for 6% of max health, plus 2% per Soul spent.",
                _ => ""
            };
            int rank = ReaverRank(art);
            int tiers = Math.Min(5, rank / 2);
            string perks = (ReaverPayoff(art) ? "After a Builder: +15% (other family: +1 Soul)\n" : "")
                + $"Spell tier {tiers}/5" + (tiers < 5 ? $" · next tier perk at rank +{2 * tiers + 2}" : " · all tier perks active");
            return $"{info.Role} · {ReaverConstellations.FamilyName(info.Branch)}\n{text}" + (perks != null ? "\n" + perks : "");
        }

        // --- Scrolls and fusion ranks -----------------------------------------------------------------------------------

        private Item ReaverScroll(ReaverArt art)
        {
            int index = (int)art;
            if (reaverScrolls[index] != null) return reaverScrolls[index];
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.Id = ReaverScrollPrefix + index;
            item.name = item.ItemName = "Keystone Scroll: " + ReaverArtName(art);
            item.Lore = "Fuse matching scrolls in the Reaver Grand Atlas.";
            item.ItemIcon = NativeScrollIcon() ?? ReaverSpell(art).SpellIcon;
            item.Classes = new List<Class>();
            if (GameData.ClassDB?.Reaver != null) item.Classes.Add(GameData.ClassDB.Reaver);
            item.RequiredSlot = Item.SlotType.General;
            item.Stackable = true;
            item.PlayerCannotSell = true;
            reaverScrolls[index] = item;
            return item;
        }

        // Scroll items are runtime objects: keep them findable by id so they survive in the backpack across saves.
        internal static Item ReaverScrollById(string id) =>
            active != null && DecodeReaverId(id, ReaverScrollPrefix, out var art) ? active.ReaverScroll(art) : null;

        private void DropReaverScroll(LootTable loot, FusionLedger save)
        {
            // Mostly scrolls for keystones you own, sometimes any Reaver keystone.
            var all = ReaverAvailableArts.Where(art => EligibleCopy(save, ReaverKey(art))).ToArray();
            if (all.Length == 0) return;
            var owned = all.Where(OwnReaverArt).ToArray();
            var pool = owned.Length > 0 && UnityEngine.Random.value < .75f ? owned : all;
            AddLoot(loot, ReaverScroll(pool[UnityEngine.Random.Range(0, pool.Length)]));
        }

        private IEnumerable<ItemIcon> ReaverStacks(ReaverArt art) =>
            BackpackStacks(GameData.PlayerInv).Where(slot => slot.MyItem.Id == ReaverScrollPrefix + (int)art);

        internal int ReaverScrollCount(ReaverArt art) => ReaverStacks(art).Sum(ScrollQuantity);

        internal bool FuseReaverArt(ReaverArt art, bool all)
        {
            if (!ReaverActive) return false;
            bool upgraded = MergePhysicalScrolls(ReaverKey(art), GameData.PlayerInv, ReaverStacks(art), learned: true, all: all);
            if (upgraded)
            {
                LogSpellProgress($"{ReaverArtName(art)} reached fusion rank +{ReaverRank(art)}.");
                RefreshKeystoneBook();
            }
            return upgraded;
        }

        // --- Status HUD: Souls and the current target's Corruption -----------------------------------------------------
        private static Texture2D reaverPip;
        private static GUIStyle reaverLabel;

        private string DrawReaverResources(float x, float y, float scale, Vector2 mouse)
        {
            if (!reaverPip)
            {
                reaverPip = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                reaverPip.SetPixel(0, 0, Color.white);
                reaverPip.Apply();
            }
            reaverLabel ??= new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            reaverLabel.fontSize = Mathf.Max(8, Mathf.RoundToInt(11f * scale));
            string tooltip = null;
            var target = AsCharacter(GameData.PlayerControl?.CurrentTarget);
            int stacks = CorruptionOn(target);
            var souls = DrawReaverRow(x, y, scale, ascensionUntil > Time.time ? "Ascend" : "Souls", reaverSouls, MaxSouls, new Color(.74f, .52f, 1f));
            if (souls.Contains(mouse))
                tooltip = $"Souls {reaverSouls}/{MaxSouls}\nBuilders and Wardens gather Souls; a corrupted enemy's death grants one. Reapers and some Detonators spend them. Souls fade after {SoulFadeDelay:0}s without gaining one."
                    + (reaverCombo.Until > Time.time ? $"\nCombo ready: your next Detonator or Reaper deals 15% more ({reaverCombo.Until - Time.time:0}s)." : "");
            if (target != null && !Friendly(target, GameData.PlayerStats?.Myself))
            {
                var row = DrawReaverRow(x, y + 20f * scale, scale, "Corrupt", stacks, MaxCorruption, new Color(.93f, .25f, .38f));
                if (row.Contains(mouse))
                    tooltip = $"Corruption {stacks}/{MaxCorruption} on {target.MyStats?.MyName}\nReaver builders apply Corruption ({CorruptionDuration:0}s). Detonators consume it for extra damage."
                        + (reaperMarks.TryGetValue(target, out float mark) && mark > Time.time ? "\nReaper's Mark: your Reaver spells deal 12% more." : "");
            }
            return tooltip;
        }

        private static Rect DrawReaverRow(float x, float y, float scale, string label, int value, int max, Color color)
        {
            float labelWidth = 52f * scale, pip = 12f * scale, step = 15f * scale, height = 18f * scale;
            var bounds = new Rect(x, y, labelWidth + step * max + 6f * scale, height);
            var old = GUI.color;
            AtlasBoardSkin.Fill(bounds, new Color(.055f, .045f, .085f, .90f));
            reaverLabel.normal.textColor = color;
            GUI.color = Color.white;
            GUI.Label(new Rect(x + 4f * scale, y, labelWidth, height), label, reaverLabel);
            for (int i = 0; i < max; i++)
            {
                GUI.color = i < value ? color : new Color(.45f, .42f, .52f, .45f);
                GUI.DrawTexture(new Rect(x + labelWidth + i * step, y + (height - pip) / 2f, pip, pip), reaverPip);
            }
            GUI.color = old;
            return bounds;
        }
    }
}
