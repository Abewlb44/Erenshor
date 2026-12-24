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
            new ReaverArtInfo(0, 18, B, "1992694", 30, 8f, 5f, 2200, 0,   VoidSchool, .5f),     // Void Edge
            new ReaverArtInfo(0, 19, D, "12886874", 45, 16f, 6f, 1400, 620, VoidSchool, 0f),      // Rift Cleave
            new ReaverArtInfo(1, 18, B, "38406752", 35, 16f, 20f, 1950, 0,   PhysicalSchool, 1f),  // Veilstep
            new ReaverArtInfo(1, 19, R, "13424805", 50, 22f, 5f, 3750, 0,   PhysicalSchool, 1f),  // Severing Ambush
            new ReaverArtInfo(7, 18, B, "11292930", 35, 12f, 5f, 3000, 0,   PhysicalSchool, 1f),  // Gorge
            new ReaverArtInfo(7, 19, D, "38953983", 55, 26f, 0f, 1500, 320, VoidSchool, 0f),      // Crimson Tide
            new ReaverArtInfo(19, 18, W, "46767586", 40, 20f, 0f, 600, 0,   VoidSchool, 0f),      // Call of Suffering
            new ReaverArtInfo(19, 19, D, "6048821", 45, 22f, 18f, 1900, 560, VoidSchool, 0f),      // Shared Doom
            new ReaverArtInfo(2, 18, B, "21604437", 35, 10f, 5f, 1950, 290, VoidSchool, .5f),     // Hexing Strike
            new ReaverArtInfo(2, 19, R, "13424805", 50, 22f, 5f, 3250, 0,   VoidSchool, .5f),     // Unmaking
            new ReaverArtInfo(3, 18, W, "8349960", 40, 20f, -1f, 0, 0,   VoidSchool, 0f),      // Null Mantle
            new ReaverArtInfo(3, 19, D, "1071840", 45, 19f, 0f, 1100, 440, VoidSchool, 0f),      // Backlash
            new ReaverArtInfo(6, 18, B, "41820233", 35, 16f, 20f, 600, 0,   VoidSchool, 0f),      // Weave of Ruin
            new ReaverArtInfo(6, 19, D, "12886874", 45, 19f, 20f, 1250, 620, VoidSchool, 0f),      // Collapse
            new ReaverArtInfo(11, 18, B, "1992694", 35, 10f, 22f, 2450, 0,   VoidSchool, 0f),      // Void Lance
            new ReaverArtInfo(11, 19, D, "12886874", 55, 29f, 20f, 900, 190, VoidSchool, 0f),      // Event Horizon
            new ReaverArtInfo(5, 18, B, "37127232", 30, 16f, 20f, 800, 0,   PhysicalSchool, .5f), // Reaper's Mark
            new ReaverArtInfo(5, 19, R, "13424805", 55, 26f, 5f, 3500, 0,   PhysicalSchool, 1f),  // Final Cut
            new ReaverArtInfo(12, 18, B, "54184180", 30, 10f, 5f, 1150, 0,   PhysicalSchool, .6f), // Twin Fangs
            new ReaverArtInfo(12, 19, W, "4643750", 35, 20f, -1f, 0, 0,   VoidSchool, 0f),      // Shroud
            new ReaverArtInfo(16, 18, B, "8658560", 35, 12f, 5f, 1550, 390, PoisonSchool, .6f),   // Atrophy Blade
            new ReaverArtInfo(16, 19, D, "54184180", 45, 19f, 20f, 1000, 500, PoisonSchool, 0f),    // Wither
            new ReaverArtInfo(17, 18, B, "38406752", 35, 12f, 5f, 1700, 0,   VoidSchool, .6f),     // Shadow Echo
            new ReaverArtInfo(17, 19, R, "2411208", 50, 22f, 5f, 3000, 0,   VoidSchool, .6f),     // Soul Rend
            new ReaverArtInfo(9, 18, B, "11292930", 35, 12f, 0f, 1700, 0,   PhysicalSchool, 1f),  // Reaving Arc
            new ReaverArtInfo(9, 19, D, "2220176", 50, 22f, 0f, 1900, 380, PhysicalSchool, .5f), // Grave Quake
            new ReaverArtInfo(13, 18, B, "21604437", 35, 16f, 5f, 2100, 0,   VoidSchool, .6f),     // Soul Brand
            new ReaverArtInfo(13, 19, R, "51193140", 60, 45f, -1f, 0, 0,   VoidSchool, 0f),      // Reaper's Ascension
            new ReaverArtInfo(14, 18, B, "2220176", 40, 16f, 5f, 3100, 0,   PhysicalSchool, 1f),  // Gravebreaker
            new ReaverArtInfo(14, 19, R, "13424805", 55, 26f, 5f, 4000, 0,   PhysicalSchool, 1f),  // Marrow Crush
            new ReaverArtInfo(18, 18, B, "2411208", 35, 12f, 5f, 1950, 0,   VoidSchool, .6f),     // Devour
            new ReaverArtInfo(18, 19, W, "8349960", 0, 30f, -1f, 0, 0,   VoidSchool, 0f),      // Blood Pact
            new ReaverArtInfo(4, 18, W, "1071840", 40, 18f, 0f, 500, 0,   VoidSchool, 0f),      // Dread Howl
            new ReaverArtInfo(4, 19, D, "19328580", 45, 22f, 20f, 1250, 500, VoidSchool, 0f),      // Instill Terror
            new ReaverArtInfo(8, 18, W, "8349960", 40, 18f, -1f, 0, 0,   VoidSchool, 0f),      // Soul Barrier
            new ReaverArtInfo(8, 19, W, "38953983", 50, 40f, -1f, 0, 0,   VoidSchool, 0f),      // Undying
            new ReaverArtInfo(10, 18, B, "19059884", 35, 16f, 20f, 400, 0,   VoidSchool, 0f),      // Mutual Torment
            new ReaverArtInfo(10, 19, D, "2220176", 50, 22f, 0f, 1000, 440, VoidSchool, 0f),      // Atonia
            new ReaverArtInfo(15, 18, W, "51193140", 0, 25f, -1f, 0, 0,   VoidSchool, 0f),      // Dark Ritual
            new ReaverArtInfo(15, 19, W, "38953983", 55, 24f, -1f, 0, 0,   VoidSchool, 0f)       // Emit Vitae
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
        internal static float HeldSoulPercent => 100f * HeldSoulBonus;
        internal static string ReaverArtName(ReaverArt art) => ReaverConstellations.KeystoneName(ReaverArts[(int)art].Branch, ReaverArts[(int)art].Node);
        internal static ReaverRole ReaverRoleOf(ReaverArt art) => ReaverArts[(int)art].Role;
        private static string ReaverKey(ReaverArt art) => "reaver_" + (int)art;
        // Spell XP for a Reaver keystone is kept under its spell, as the spellbook and hotbar show it.
        internal static string ReaverMasteryKey(ReaverArt art) => "spell_" + ReaverSpellPrefix + (int)art;
        internal static bool TryReaverMasteryKey(string key, out ReaverArt art)
        {
            art = default;
            const string prefix = "spell_" + ReaverSpellPrefix;
            if (key == null || !key.StartsWith(prefix, StringComparison.Ordinal)
                || !int.TryParse(key.Substring(prefix.Length), out int index) || index < 0 || index >= ReaverArts.Length) return false;
            art = (ReaverArt)index;
            return true;
        }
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
            string damage = ReaverDamageLine(art, player);
            spell.SpellDesc = (damage.Length > 0 ? damage + "\n" : "") + ReaverDescription(art, player)
                + $"\n{cost} · Instant · {ReaverRecharge(art):0.#}s recharge{range}" + (rank > 0 ? $" · Rank +{rank}" : "");
        }

        internal float ReaverCooldownRemaining(ReaverArt art) =>
            Math.Max(0f, Math.Max(reaverCooldowns[(int)art], reaverGlobalUntil) - Time.time);

        private int ReaverMana(ReaverArt art, Stats player) => ReaverArts[(int)art].Mana <= 0 ? 0
            : Mathf.Max(1, Mathf.RoundToInt(ReaverArts[(int)art].Mana * PaladinManaLevelShare(player?.Level ?? 1) * ReaverManaScale(art)));

        // Base power is the level-35 figure, scaled linearly down to level 1, like the Paladin keystones; fusion rank scales it.
        private int ReaverDamage(Stats player, ReaverArt art, float power, bool periodic = false)
        {
            var info = ReaverArts[(int)art];
            var spell = ReaverSpell(art);
            var (general, specific) = WorldrootGameplay.SpellDamageModifiers(player, spell, false);
            // Reaver ticks keep the direct-hit spell power above; only the signature bonus follows the tick.
            if (periodic)
            {
                var sigSchool = AtlasSpellSchools.Native(spell, spell.MyDamageType);
                specific += DungeonLoot.SignatureSpellBonus(player, spell.Id, true, sigSchool, spell.MyDamageType)
                    - DungeonLoot.SignatureSpellBonus(player, spell.Id, false, sigSchool, spell.MyDamageType);
            }
            float flat = info.WeaponShare > 0f ? PhysicalSpellFlat(player, false) * info.WeaponShare : 0f;
            float school = info.School == PhysicalSchool ? WorldrootGameplay.PhysicalDamagePercent(player) : 0f;
            float amount = power * Mathf.Clamp(player.Level, 1, 35) / 35f + flat
                + MasteryBonus(MasteryPower(ReaverMasteryKey(art)), healing: false, periodic: periodic);
            amount = RankedDamage(amount, ReaverRank(art));
            return Mathf.Max(1, Mathf.RoundToInt(amount * (1f + general / 100f) * (1f + specific / 100f)
                * (1f + school / 100f) * (1f + RebirthBonuses.DamagePercent(player) / 100f)));
        }

        // Temporary multipliers: Souls held, weapon style, Reaper's Mark, atrophy, Ascension, Blood Pact and the Builder combo.
        private float ReaverMultiplier(ReaverArt art, Character foe)
        {
            float bonus = HeldSoulBonus * reaverSouls + StyleDamage(art);
            if (foe != null && reaperMarks.TryGetValue(foe, out float marked) && marked > Time.time)
                bonus += T(ReaverArt.ReapersMark, 4) ? .18f : .12f;
            if (ReaverArts[(int)art].Role == ReaverRole.Reaper && foe != null && T(ReaverArt.AtrophyBlade, 10)
                && atrophied.TryGetValue(foe, out float atrophy) && atrophy > Time.time) bonus += .10f;
            if (ascensionUntil > Time.time) bonus += T(ReaverArt.ReapersAscension, 8) ? .40f : .30f;
            if (bloodPactUntil > Time.time) bonus += T(ReaverArt.BloodPact, 4) ? .25f : .20f;
            if (ReaverPayoff(art) && reaverCombo.Until > Time.time) bonus += .15f;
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
            KeystoneVisuals.ReaverSouls(GameData.PlayerStats?.Myself, gained: true, VoidViolet);
        }

        private int SpendSouls(int most)
        {
            int spent = Math.Min(Math.Max(0, most), reaverSouls);
            reaverSouls -= spent;
            if (spent > 0) KeystoneVisuals.ReaverSouls(GameData.PlayerStats?.Myself, gained: false, Crimson);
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
                        int souls = T(ReaverArt.SoulBrand, 4) ? 4 : 3;
                        GainSouls(souls);
                        if (T(ReaverArt.SoulBrand, 6) && player != null) Heal(player, 10);
                        if (T(ReaverArt.SoulBrand, 10)) ResetRecharge(ReaverArt.SoulBrand);
                        ReportSpellResult(ReaverArtName(ReaverArt.SoulBrand), $"claims {souls} Souls.");
                    }
                    if (!entry.Key.Alive || entry.Value <= Time.time) soulBrands.Remove(entry.Key);
                }
            }
            if (reaperMarks.Count > 0)
                foreach (var expired in reaperMarks.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time).ToArray())
                {
                    if (expired.Key != null && !expired.Key.Alive && expired.Value > Time.time && ReaverActive && T(ReaverArt.ReapersMark, 6))
                        GainSouls(2);
                    reaperMarks.Remove(expired.Key);
                }
            if (atrophied.Count > 0)
                foreach (var expired in atrophied.Where(entry => entry.Key == null || !entry.Key.Alive || entry.Value <= Time.time)
                    .Select(entry => entry.Key).ToArray()) atrophied.Remove(expired);
            // Undying: once, a fall below 20% health (30% at +8) is caught and healed.
            if (undyingUntil > Time.time && player != null && player.Myself != null && player.Myself.Alive
                && player.CurrentHP < player.CurrentMaxHP * (T(ReaverArt.Undying, 8) ? .30f : .20f))
            {
                undyingUntil = 0f;
                int restore = T(ReaverArt.Undying, 4) ? 35 : 25;
                player.HealMe(Pct(player.CurrentMaxHP, restore));
                if (T(ReaverArt.Undying, 10)) GainSouls(3);
                ReaverEffect(ReaverArt.Undying, player.transform.position, 1.2f, Crimson);
                ReportSpellResult(ReaverArtName(ReaverArt.Undying), $"refuses death and restores {restore}% health.");
            }
            if (reaverSouls > 0 && Time.time >= nextSoulFade && ascensionUntil <= Time.time && soulHoldUntil <= Time.time)
            {
                reaverSouls--;
                nextSoulFade = Time.time + 2f;
            }
            UpdateReaverStatus(player);
        }

        private void ResetReaverRuntime()
        {
            corruption.Clear();
            reaperMarks.Clear();
            soulBrands.Clear();
            atrophied.Clear();
            reaverSouls = 0;
            veilstep = default;
            reaverCombo = default;
            shroudUntil = ascensionUntil = bloodPactUntil = undyingUntil = 0f;
            nullMantleUntil = soulHoldUntil = freeSoulSpendUntil = 0f;
            Array.Clear(reaverCooldowns, 0, reaverCooldowns.Length);
            reaverGlobalUntil = 0f;
            ClearReaverStatus();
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
            int ascend = T(ReaverArt.ReapersAscension, 2) ? 4 : 5;
            if (art == ReaverArt.ReapersAscension && reaverSouls < ascend) { Status = $"Requires at least {ascend} Souls."; return false; }
            if (art == ReaverArt.BloodPact && player.CurrentHP <= player.CurrentMaxHP / 5) { Status = "Too wounded to make a Blood Pact."; return false; }
            int mana = ReaverMana(art, player);
            if (player.CurrentMana < mana) { Status = $"Requires {mana} mana."; return false; }
            player.CurrentMana -= mana;
            reaverCooldowns[(int)art] = Time.time + ReaverRecharge(art);
            reaverGlobalUntil = Time.time + ReaverGlobalCooldown;
            // Swing, throw or channel first; a thrown bolt resolves when it lands.
            float travel = KeystoneVisuals.ReaverCast(art, caster, target, ReaverSource(art), FamilyTint(art));
            var previousResonance = resonanceCast;
            resonanceCast = BeginKeystoneResonance(player, CombatSpellRecordKey(ReaverSpell(art)), ReaverSpell(art).SpellName);
            try
            {
                if (travel > .05f && target != null)
                    Schedule(player, travel, () =>
                    {
                        if (target && target.Alive && player && player.Myself && player.Myself.Alive) ReleaseReaverArt(player, art, target);
                    });
                else ReleaseReaverArt(player, art, target);
            }
            finally { resonanceCast = previousResonance; }
            AddMasteryExperience(caster, ReaverMasteryKey(art));
            BossBoons.KeystoneUsed(ReaverMasteryKey(art), mana, ReaverPayoff(art));
            // Builder → payoff combo: the next Detonator or Reaper within 6s deals 15% more; a different family adds a Soul.
            if (info.Role == ReaverRole.Builder) reaverCombo = (art, Time.time + ReaverComboWindow);
            else if (ReaverPayoff(art) && reaverCombo.Until > Time.time)
            {
                if (GrandAtlas.MotherOf(ReaverArts[(int)reaverCombo.Art].Branch) != GrandAtlas.MotherOf(info.Branch)) GainSouls(1);
                reaverCombo = default;
            }
            return true;
        }

        private int ReaverStrike(Stats player, ReaverArt art, Character foe, float power, bool periodic = false,
            GameData.DamageType? school = null, bool offhand = false)
        {
            if (foe == null || !foe.Alive || power <= 0f) return 0;
            var spell = ReaverSpell(art);
            int amount = Mathf.Max(1, Mathf.RoundToInt(ReaverDamage(player, art, power, periodic) * ReaverMultiplier(art, foe)));
            int dealt = Hit(player.Myself, foe, amount, canOpen: true, type: school ?? ReaverArts[(int)art].School,
                spellName: spell.SpellName, periodic: periodic, spellSource: spell);
            ConsiderKeystoneResonance(resonanceCast, player.Myself, foe, dealt, school ?? ReaverArts[(int)art].School);
            if (dealt > 0 && ascensionUntil > Time.time)
                player.HealMe(Mathf.Max(1, Pct(dealt, T(ReaverArt.ReapersAscension, 4) ? 15 : 10)));
            if (dealt > 0 && !foe.Alive) OnReaverKill(player, art, foe);
            // Shadow, dual-wielding: the off-hand follows each direct strike.
            if (dealt > 0 && !periodic && !offhand && FamilyOf(art) == ReaverFamily.Shadow && ReaverWeaponStyle() == ReaverStyle.DualWield)
                Schedule(player, .2f, () =>
                {
                    if (foe && foe.Alive && player && player.Myself && player.Myself.Alive)
                        ReaverStrike(player, art, foe, power * .25f, school: school, offhand: true);
                });
            return dealt;
        }

        private void ReaverDot(Stats player, ReaverArt art, Character foe, float perTick, int ticks, float interval, GameData.DamageType? school = null)
        {
            Afflict(foe, art, interval * ticks);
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
            try { KeystoneVisuals.ReaverImpact(art, position, scale, FamilyTint(art)); }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Reaver effect: " + exception.Message); }
        }

        internal string ReaverDescription(ReaverArt art, Stats player)
        {
            var info = ReaverArts[(int)art];
            int Dmg(float power, bool tick = false) => player == null ? Mathf.RoundToInt(power) : ReaverDamage(player, art, power, tick);
            int damage = Dmg(info.Power, art is ReaverArt.WeaveOfRuin or ReaverArt.MutualTorment);
            int per = info.PerStack == 0 ? 0 : player == null ? info.PerStack : Dmg(info.Power + info.PerStack) - damage;
            int tickPer = player == null ? info.PerStack : Dmg(info.PerStack, true);
            string s = info.School == PhysicalSchool ? "physical" : info.School == PoisonSchool ? "poison" : "void";
            float r = ReaverRadius(art);
            string text = art switch
            {
                ReaverArt.VoidEdge => $"Cut the target with a void-charged blade for {damage} {s} damage.\nApplies 1 Corruption and grants 1 Soul; a target already at 3 or more Corruption gives up 1 more Soul.",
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
                ReaverArt.VoidLance => $"Hurl a lance of void for {damage} {s} damage.\nApplies 1 Corruption and grants 1 Soul. Harvest: against a target at 5 Corruption, it takes 2 stacks as 2 Souls instead.",
                ReaverArt.EventHorizon => $"Open a horizon on the target: 3 pulses over 2s, each hitting up to 8 enemies within {r:0}m for {damage} {s} damage, plus {per} per Corruption (not consumed).\nThe first pulse roots them for 3s.",
                ReaverArt.ReapersMark => $"Mark the target for {damage} {s} damage: for 12s your Reaver spells deal 12% more to it.\nApplies 2 Corruption and grants 1 Soul.",
                ReaverArt.FinalCut => $"The final cut: {damage} {s} damage, +40% against a target at or below 35% health.\nSpends every Soul: +8% damage each. +30% against a marked target, consuming the mark.",
                ReaverArt.TwinFangs => $"Two quick cuts, each for {damage} {s} damage and 1 Corruption.\nGrants 1 Soul.",
                ReaverArt.Shroud => "Vanish into shadow: a ward of 15% of your max health for 8s, enemies near you lose half their hatred, and your next Reaper strike deals 25% more.\nGrants 1 Soul.",
                ReaverArt.AtrophyBlade => $"A withering cut for {damage} {s} damage, then {tickPer} {s} damage every 2s for 10s. Cracks armor by 10% for 8s.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.Wither => $"Wither the target: {damage} {s} damage, plus {per} per Corruption consumed, and more poison over 8s for each stack.",
                ReaverArt.ShadowEcho => $"Strike for {damage} {s} damage; a shadow echo repeats 60% of it a second later.\nApplies 1 Corruption and grants 1 Soul.",
                ReaverArt.SoulRend => $"Rend the target's soul for {damage} {s} damage.\nSpends up to 5 Souls: +12% damage and 3% of your max health healed each.",
                ReaverArt.ReavingArc => $"A wide reaving arc: up to 5 enemies within {r:0}m take {damage} {s} damage and 1 Corruption.\nGrants 1 Soul, 2 with a two-handed weapon.",
                ReaverArt.GraveQuake => $"Break the ground: up to 8 enemies within {r:0}m take {damage} {s} damage, plus {per} per Corruption consumed.\nEnemies that lose 3 or more stacks are stunned for 2s.",
                ReaverArt.SoulBrand => $"Brand the target for {damage} {s} damage and 1 Corruption.\nIf it dies within 10s, you gain 3 Souls.",
                ReaverArt.ReapersAscension => "Spend every Soul (at least 5, or 4 at +2) to ascend: +30% Reaver damage and 10% lifesteal on Reaver hits for 4s plus 0.8s per Soul. Souls do not fade while ascended.",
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
            string style = (StyleMatches(art) ? "Weapon style (active): " : "Weapon style: ") + ReaverStyleText(art);
            string combo = ReaverPayoff(art) ? "\nAfter a Builder: +15% (another family's Builder: +1 Soul)." : "";
            string tier = $"Spell tier {tiers}/5" + (tiers < 5 ? $" · next tier perk at rank +{2 * tiers + 2}" : " · all tier perks active");
            return $"{info.Role} · {ReaverConstellations.FamilyName(info.Branch)}\n{text}{combo}\n{style}\n{tier}";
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
