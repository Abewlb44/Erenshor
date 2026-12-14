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

        internal static void Apply(Item item, string scene, int family, int tier, int gear)
        {
            Effect? kind = scene switch
            {
                "Krakengard" => (family, gear) switch
                {
                    (0 or 1 or 5, 6 or 7 or 9 or 10) => Effect.Breakwater,
                    (2, 8 or 11 or 13 or 14) => Effect.Regeneration,
                    (3 or 6, 1 or 4 or 5 or 12) => Effect.Tideglass,
                    (0, 0 or 3) => Effect.Nourished,
                    _ => null
                },
                DungeonLoot.IslandTombScene => (family, gear) switch
                {
                    (0, 0 or 3 or 12 or 13) => Effect.Candleward,
                    (1 or 3, 5 or 7 or 11 or 14) => Effect.Regeneration,
                    (2, 8 or 9) => Effect.EmbalmedGuard,
                    (1, 1) => Effect.MinorProtection,
                    _ => null
                },
                DungeonLoot.BonepitsScene => (family, gear) switch
                {
                    (0, 0 or 2 or 3) => Effect.Bloodbane,
                    (0, 7 or 11 or 14) => Effect.Regeneration,
                    (1, 6 or 9 or 10 or 14) => Effect.OssuaryGuard,
                    (1, 1 or 4 or 5 or 13) => Effect.SivakayasTouch,
                    _ => null
                },
                _ => null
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
                spell.SpellIcon = NativeSource(Effect.Regeneration, database)?.SpellIcon;
            }
            if (!source || spell.StatusEffectToApply == source) spell.StatusEffectToApply = spell;
            int growth = (tier - 1) / 2;
            switch (kind)
            {
                case Effect.Regeneration:
                    spell.TargetHealing = source.TargetHealing / 2 + tier;
                    spell.SpellDesc = $"Restores {spell.TargetHealing} health per tick while equipped.";
                    break;
                case Effect.Nourished:
                    spell.HP = 10 + 2 * tier;
                    spell.SpellDesc = $"+{spell.HP} base maximum health while equipped.";
                    break;
                case Effect.MinorProtection:
                    spell.AC = 3 + tier;
                    spell.SpellDesc = $"+{spell.AC} AC while equipped.";
                    break;
                case Effect.SivakayasTouch:
                    spell.DamageShield = 3 + tier;
                    spell.SpellDesc = $"Returns {spell.DamageShield} damage to melee attackers while equipped.";
                    break;
                case Effect.Breakwater:
                    spell.SpellName = "Breakwater Plating";
                    spell.AC = 2 + tier;
                    spell.ER = 1 + growth;
                    spell.SpellDesc = $"+{spell.AC} AC and +{spell.ER} elemental resistance while equipped.";
                    break;
                case Effect.Tideglass:
                    spell.SpellName = "Tideglass Focus";
                    spell.Wis = 1 + growth;
                    spell.MR = 2 + tier;
                    spell.SpellDesc = $"+{spell.Wis} Wisdom and +{spell.MR} magic resistance while equipped.";
                    break;
                case Effect.Candleward:
                    spell.SpellName = "Candleward";
                    spell.VR = 2 + tier;
                    spell.MR = 1 + growth;
                    spell.SpellDesc = $"+{spell.VR} void and +{spell.MR} magic resistance while equipped.";
                    break;
                case Effect.EmbalmedGuard:
                    spell.SpellName = "Embalmed Guard";
                    spell.AC = 1 + tier;
                    spell.PR = 1 + growth;
                    spell.SpellDesc = $"+{spell.AC} AC and +{spell.PR} poison resistance while equipped.";
                    break;
                case Effect.Bloodbane:
                    spell.SpellName = "Bloodbane's Edge";
                    spell.AtkRollModifier = 1 + growth;
                    spell.PR = 2 + tier;
                    spell.SpellDesc = $"+{spell.AtkRollModifier} attack bonus and +{spell.PR} poison resistance while equipped.";
                    break;
                case Effect.OssuaryGuard:
                    spell.SpellName = "Ossuary Guard";
                    spell.AC = 2 + tier;
                    spell.End = 1 + growth;
                    spell.SpellDesc = $"+{spell.AC} AC and +{spell.End} Endurance while equipped.";
                    break;
            }
            spell.name = spell.SpellName;
            return Variants[(kind, tier)] = spell;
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

        internal static bool IsDungeonWorn(Spell spell) => Decode(spell?.Id, out _, out _);

        private static bool ResolveSaved(SpellDB __instance, string __0, ref Spell __result)
        {
            if (!Decode(__0, out var kind, out int tier)) return true;
            __result = Get(kind, tier, __instance);
            return __result == null;
        }

        private static void KeepStrongestWorn(Inventory __instance)
        {
            var worn = __instance.WornEffects;
            if (worn == null) return;
            for (int i = worn.Count - 1; i >= 0; i--)
            {
                if (!Decode(worn[i]?.Id, out var kind, out int tier)) continue;
                for (int j = 0; j < worn.Count; j++)
                {
                    if (i == j || !Decode(worn[j]?.Id, out var other, out int otherTier) || other != kind) continue;
                    if (otherTier <= tier && (otherTier < tier || j > i)) continue;
                    worn.RemoveAt(i);
                    break;
                }
            }
            var player = GameData.PlayerStats;
            if (refreshing || player?.MyInv != __instance || player.Myself == null || GameData.InCharSelect
                || !worn.Any(effect => Decode(effect?.Id, out _, out _))
                && player.StatusEffects?.Any(status => Decode(status?.Effect?.Id, out _, out _)) != true) return;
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
                if (status?.Effect != null && Decode(status.Effect.Id, out _, out _)
                    && !__instance.MyInv.WornEffects.Contains(status.Effect))
                    __instance.RemoveStatusEffect(index);
            }
        }
    }
}
