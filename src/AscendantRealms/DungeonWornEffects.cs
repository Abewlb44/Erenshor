using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class DungeonWornEffects
    {
        private enum Effect
        {
            Regeneration, Nourished, MinorProtection, SivakayasTouch,
            Breakwater, Tideglass, Candleward, EmbalmedGuard, Bloodbane, OssuaryGuard
        }

        private const string Prefix = "ar_dungeon_worn_";
        private const string NativeRegenerationId = "11784192";
        private static readonly Dictionary<(Effect Kind, int Tier), Spell> Variants =
            new Dictionary<(Effect, int), Spell>();
        private static readonly Dictionary<(Spell Base, int Rank, float Power), Spell> TrainedVariants =
            new Dictionary<(Spell, int, float), Spell>();
        private static readonly HashSet<Spell> NativeSources = new HashSet<Spell>();
        private static bool refreshing;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellDB), "GetSpellByID", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(DungeonWornEffects), nameof(ResolveSaved)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Inventory), "UpdatePlayerInventory"),
                postfix: new HarmonyMethod(typeof(DungeonWornEffects), nameof(KeepStrongestWorn)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CheckAuras"),
                prefix: new HarmonyMethod(typeof(DungeonWornEffects), nameof(ExpireUnequipped)));
        }

        // The effects each raid's armor is known for, in the order of RaidSets.All.
        private static readonly Effect[][] RaidEffects =
        {
            new[] { Effect.Regeneration, Effect.Nourished, Effect.EmbalmedGuard }, new[] { Effect.Tideglass, Effect.Candleward, Effect.Regeneration },
            new[] { Effect.Bloodbane, Effect.SivakayasTouch, Effect.Breakwater }, new[] { Effect.OssuaryGuard, Effect.MinorProtection, Effect.Nourished }
        };

        // "turn" is zero outside raids.
        internal static void Apply(Item item, string scene, int family, int tier, int gear, int turn = 0)
        {
            Effect? kind = scene switch
            {
                "Krakengard" => (family, gear) switch
                {
                    (0 or 1 or 5, 6 or 7 or 9 or 10 or DungeonLoot.ShieldBase or DungeonLoot.ShoulderBase) => Effect.Breakwater,
                    (3 or 6, DungeonLoot.GlovesBase) => Effect.Tideglass,
                    (2, 8 or 11 or 13 or 14) => Effect.Regeneration,
                    (3 or 6, 1 or 4 or 5 or 12) => Effect.Tideglass,
                    (0, 0 or 3) => Effect.Nourished,
                    _ => null
                },
                DungeonLoot.IslandTombScene => (family, gear) switch
                {
                    (0, 0 or 3 or 12 or 13) => Effect.Candleward,
                    (1 or 3, 5 or 7 or 11 or 14) => Effect.Regeneration,
                    (2, 8 or 9 or DungeonLoot.ShieldBase or DungeonLoot.GlovesBase) => Effect.EmbalmedGuard,
                    (1, 1) => Effect.MinorProtection,
                    _ => null
                },
                DungeonLoot.BonepitsScene => (family, gear) switch
                {
                    (0, 0 or 2 or 3 or DungeonLoot.TwoHandedBase or DungeonLoot.DaggerBase) => Effect.Bloodbane,
                    (1, DungeonLoot.ShieldBase or DungeonLoot.ShoulderBase or DungeonLoot.GlovesBase) => Effect.OssuaryGuard,
                    (0, 7 or 11 or 14) => Effect.Regeneration,
                    (1, 6 or 9 or 10 or 14) => Effect.OssuaryGuard,
                    (1, 1 or 4 or 5 or 13) => Effect.SivakayasTouch,
                    _ => null
                },
                // Dungeons without a hand-made table: by loot group and gear kind.
                _ when DungeonLoot.GenericScene(scene) => (family % 4, gear) switch
                {
                    (0 or 2, 6 or 7 or 9 or 10 or DungeonLoot.ShieldBase or DungeonLoot.ShoulderBase) => Effect.Breakwater,
                    (1 or 3, 8 or 11 or 13 or 14) => Effect.Regeneration,
                    (0 or 1, 0 or 3 or DungeonLoot.TwoHandedBase or DungeonLoot.DaggerBase) => Effect.Nourished,
                    (2 or 3, 1 or 4 or 5 or 12) => Effect.Candleward,
                    (_, DungeonLoot.GlovesBase) => Effect.MinorProtection,
                    _ => null
                },
                _ => null
            };
            if (turn > 0 && kind != null && !item.Instrument && Array.IndexOf(DungeonLoot.SetSlots, item.RequiredSlot) >= 0)
            {
                // A marked piece can have any of them, by its boss.
                int mark = (turn - 1) / 5;
                kind = mark == 0 ? RaidEffects[turn - 1][(family + gear) % 3] : (Effect)((mark * 3 + gear) % 10);
            }
            if (item.Instrument)
                kind = ((tier + family) % 4) switch
                {
                    0 => Effect.Nourished,
                    1 => Effect.Tideglass,
                    2 => Effect.Regeneration,
                    _ => Effect.Candleward
                };
            if (kind == null || !GameData.SpellDatabase) return;
            var effect = Get(kind.Value, tier, GameData.SpellDatabase);
            if (!effect) return;
            item.WornEffect = effect;
            item.Lore += $"\nWorn · {effect.SpellName}\n{effect.SpellDesc}";
            var proc = item.IsWand ? item.WandEffect : item.IsBow ? item.BowEffect : item.WeaponProcOnHit;
            float chance = item.IsWand ? item.WandProcChance : item.IsBow ? item.BowProcChance : item.WeaponProcChance;
            if (proc && chance > 0) item.Lore += FormattableString.Invariant($"\nOn hit · {proc.SpellName} · {chance:0.#}%");
        }

        private static Spell Get(Effect kind, int tier, SpellDB database)
        {
            if (Variants.TryGetValue((kind, tier), out var cached) && cached) return cached;
            var source = NativeSource(kind, database);
            if (kind <= Effect.SivakayasTouch && !source) return null;
            var spell = source ? UnityEngine.Object.Instantiate(source) : ScriptableObject.CreateInstance<Spell>();
            spell.hideFlags = HideFlags.HideAndDontSave;
            spell.Id = FormattableString.Invariant($"{Prefix}{(int)kind}_{tier}");
            spell.WornEffect = true;
            if (!source)
            {
                spell.Type = Spell.SpellType.Beneficial;
                spell.SpellDurationInTicks = 2;
                // A vanilla buff icon that changes with the tier, so each tier's effect reads as its own.
                spell.SpellIcon = DungeonWeaponProcs.BuffIcon(database.SpellDatabase, (int)kind * 7 + tier)
                    ?? NativeSource(Effect.Regeneration, database)?.SpellIcon;
            }
            if (!source || spell.StatusEffectToApply == source) spell.StatusEffectToApply = spell;
            int growth = (tier - 1) / 2;
            switch (kind)
            {
                case Effect.Regeneration:
                    spell.TargetHealing = source.TargetHealing / 2 + tier;
                    break;
                case Effect.Nourished:
                    spell.HP = 10 + 2 * tier;
                    break;
                case Effect.MinorProtection:
                    spell.AC = 3 + tier;
                    break;
                case Effect.SivakayasTouch:
                    spell.DamageShield = 3 + tier;
                    break;
                case Effect.Breakwater:
                    spell.SpellName = "Breakwater Plating";
                    spell.AC = 2 + tier;
                    spell.ER = 1 + growth;
                    break;
                case Effect.Tideglass:
                    spell.SpellName = "Tideglass Focus";
                    spell.Wis = 1 + growth;
                    spell.MR = 2 + tier;
                    break;
                case Effect.Candleward:
                    spell.SpellName = "Candleward";
                    spell.VR = 2 + tier;
                    spell.MR = 1 + growth;
                    break;
                case Effect.EmbalmedGuard:
                    spell.SpellName = "Embalmed Guard";
                    spell.AC = 1 + tier;
                    spell.PR = 1 + growth;
                    break;
                case Effect.Bloodbane:
                    spell.SpellName = "Bloodbane's Edge";
                    spell.AtkRollModifier = 1 + growth;
                    spell.PR = 2 + tier;
                    break;
                case Effect.OssuaryGuard:
                    spell.SpellName = "Ossuary Guard";
                    spell.AC = 2 + tier;
                    spell.End = 1 + growth;
                    break;
            }
            EquipmentEffectScaling.ScaleBuff(spell, EquipmentEffectScaling.TierMultiplier(tier));
            spell.SpellDesc = Description(spell, kind);
            spell.name = spell.SpellName;
            return Variants[(kind, tier)] = spell;
        }

        private static string Description(Spell spell, Effect kind) => kind switch
        {
            Effect.Regeneration => $"Restores {spell.TargetHealing} health per tick while equipped.",
            Effect.Nourished => $"+{spell.HP} base maximum health while equipped.",
            Effect.MinorProtection => $"+{spell.AC} AC while equipped.",
            Effect.SivakayasTouch => $"Returns {spell.DamageShield} damage to melee attackers while equipped.",
            Effect.Breakwater => $"+{spell.AC} AC and +{spell.ER} elemental resistance while equipped.",
            Effect.Tideglass => $"+{spell.Wis} Wisdom and +{spell.MR} magic resistance while equipped.",
            Effect.Candleward => $"+{spell.VR} void and +{spell.MR} magic resistance while equipped.",
            Effect.EmbalmedGuard => $"+{spell.AC} AC and +{spell.PR} poison resistance while equipped.",
            Effect.Bloodbane => $"+{spell.AtkRollModifier} attack bonus and +{spell.PR} poison resistance while equipped.",
            _ => $"+{spell.AC} AC and +{spell.End} Endurance while equipped."
        };

        private const string MasteryPrefix = "spell_gear_worn_";

        internal static bool IsMasteryKey(string key) => key?.StartsWith(MasteryPrefix, StringComparison.Ordinal) == true;

        internal static string MasteryKey(Spell spell)
        {
            if (Decode(spell?.Id, out var kind, out _)) return MasteryPrefix + (int)kind;
            return spell != null && NativeSources.Contains(spell) ? MasteryPrefix + "native_" + spell.Id : null;
        }

        internal static void Register(Spell spell)
        {
            if (spell != null && !string.IsNullOrEmpty(spell.Id) && WornValue(spell) > 0
                && !Decode(spell.Id, out _, out _)) NativeSources.Add(spell);
        }

        private static int WornValue(Spell spell) => spell.Str + spell.End + spell.Dex + spell.Agi + spell.Int
            + spell.Wis + spell.Cha + spell.HP + spell.Mana + spell.AC + spell.MR + spell.ER + spell.PR + spell.VR
            + spell.TargetHealing + spell.DamageShield + spell.AtkRollModifier;

        internal static IEnumerable<string> Values(Spell spell)
        {
            var stats = new (string Label, int Amount)[]
            {
                ("Strength", spell.Str), ("Endurance", spell.End), ("Dexterity", spell.Dex), ("Agility", spell.Agi),
                ("Intelligence", spell.Int), ("Wisdom", spell.Wis), ("Charisma", spell.Cha), ("max HP", spell.HP),
                ("max mana", spell.Mana), ("AC", spell.AC), ("magic resist", spell.MR), ("elemental resist", spell.ER),
                ("poison resist", spell.PR), ("void resist", spell.VR), ("attack bonus", spell.AtkRollModifier),
                ("healing per tick", spell.TargetHealing), ("damage to melee attackers", spell.DamageShield)
            };
            foreach (var (label, amount) in stats)
                if (amount != 0) yield return $"{amount:+0;-0} {label}";
        }

        internal static Spell Effective(Spell source, int rank, Stats player)
        {
            string mastery = MasteryKey(source);
            if (mastery == null) return source;
            float power = FusionGameplay.ItemEffectMasteryPower(mastery, player);
            rank = Math.Max(0, rank);
            if (rank == 0 && power == 0f) return source;
            var key = (source, rank, power);
            if (TrainedVariants.TryGetValue(key, out var variant) && variant) return variant;
            variant = UnityEngine.Object.Instantiate(source);
            variant.hideFlags = HideFlags.HideAndDontSave;
            variant.WornEffect = true;
            if (NativeSources.Contains(source)) NativeSources.Add(variant);
            if (source.StatusEffectToApply == source) variant.StatusEffectToApply = variant;
            EquipmentEffectScaling.ScaleBuff(variant, EquipmentEffectScaling.ProgressMultiplier(rank, power));
            variant.SpellDesc = Decode(source.Id, out var kind, out _) ? Description(variant, kind)
                : string.Join(" · ", Values(variant));
            return TrainedVariants[key] = variant;
        }

        internal static void Train(Character wearer, bool offensive)
        {
            if (wearer != GameData.PlayerStats?.Myself || wearer.MyStats?.MyInv?.WornEffects == null) return;
            var trained = wearer.MyStats.MyInv.WornEffects.Where(spell => spell != null
                && (spell.AtkRollModifier > 0) == offensive).Select(MasteryKey)
                .Where(key => key != null).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string key in trained) FusionGameplay.TrainItemEffect(wearer, key);
        }

        private static Spell NativeSource(Effect kind, SpellDB database)
        {
            string id = kind switch
            {
                Effect.Regeneration => NativeRegenerationId,
                Effect.Nourished => "1735287",
                Effect.MinorProtection => "15855356",
                Effect.SivakayasTouch => "11671960",
                _ => null
            };
            return id == null ? null : database?.GetSpellByID(id);
        }

        private static bool Decode(string id, out Effect kind, out int tier)
        {
            kind = default;
            tier = default;
            if (id == null || !id.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            var parts = id.Substring(Prefix.Length).Split('_');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || !Enum.IsDefined(typeof(Effect), index)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out tier) || tier < 1 || tier > 10)
                return false;
            kind = (Effect)index;
            return true;
        }


        private static bool ResolveSaved(SpellDB __instance, string __0, ref Spell __result)
        {
            if (!Decode(__0, out var kind, out int tier)) return true;
            __result = Get(kind, tier, __instance);
            return __result == null;
        }

        private static void KeepStrongestWorn(Inventory __instance)
        {
            if (GameData.PlayerStats?.MyInv == __instance) Refresh(__instance);
        }

        internal static void Refresh(Inventory inventory)
        {
            var player = GameData.PlayerStats;
            var worn = inventory?.WornEffects;
            if (refreshing || player?.MyInv != inventory || player?.Myself == null || worn == null || GameData.InCharSelect) return;
            var strongest = new Dictionary<string, (Spell Spell, int Score)>(StringComparer.Ordinal);
            foreach (var slot in inventory.EquipmentSlots)
            {
                var spell = slot?.MyItem?.WornEffect;
                Register(spell);
                string key = MasteryKey(spell);
                if (key == null) continue;
                var effective = Effective(spell, EquipmentFusion.RankOf(slot.Quantity), player);
                int score = WornValue(effective);
                if (!strongest.TryGetValue(key, out var previous) || score > previous.Score)
                    strongest[key] = (effective, score);
            }
            if (strongest.Count == 0 && !worn.Any(spell => MasteryKey(spell) != null)
                && player.StatusEffects?.Any(status => MasteryKey(status?.Effect) != null) != true) return;
            worn.RemoveAll(spell => MasteryKey(spell) != null);
            worn.AddRange(strongest.Values.Select(entry => entry.Spell));
            try
            {
                refreshing = true;
                player.CheckAuras();
                player.CalcStats();
            }
            finally { refreshing = false; }
        }

        private static void ExpireUnequipped(Stats __instance)
        {
            if (__instance.MyInv?.WornEffects == null || __instance.StatusEffects == null) return;
            for (int index = __instance.StatusEffects.Length - 1; index >= 0; index--)
            {
                var status = __instance.StatusEffects[index];
                if (status?.Effect != null && MasteryKey(status.Effect) != null
                    && !__instance.MyInv.WornEffects.Contains(status.Effect))
                    __instance.RemoveStatusEffect(index);
            }
        }
    }
}
