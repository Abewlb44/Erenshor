using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class DungeonItemSpells
    {
        internal enum Effect { MinorHealing, MinorRegeneration, Shell, LunarPulse, PhoenixEmber }
        private static readonly Dictionary<Spell, (Effect Kind, int Tier)> Clicks =
            new Dictionary<Spell, (Effect Kind, int Tier)>();
        private static readonly Dictionary<string, float> ReadyAt = new Dictionary<string, float>(StringComparer.Ordinal);
        private const float Recharge = 75f;

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemIcon), "UseConsumable"),
                prefix: new HarmonyMethod(typeof(DungeonItemSpells), nameof(Use)));

        internal static void Apply(Item item, KrakengardRelicProfile profile, int turn = 0)
        {
            if (!profile.Boss || DungeonLoot.IsAttackWeapon(profile.Basis) || (profile.Family + profile.Tier + profile.Entry) % 4 != 0) return;
            var spells = GameData.SpellDatabase?.SpellDatabase;
            if (spells == null) return;
            var kind = (Effect)((profile.Family * 3 + profile.Tier + profile.Basis + turn + turn / 5 + (profile.IslandTomb ? 2 : profile.Bonepits ? 4 : 0)) % 5);
            string spellName = kind == Effect.MinorRegeneration ? "Minor Regeneration" : "Minor Healing";
            var native = spells.FirstOrDefault(spell => spell && spell.SpellName == spellName);
            if (!native) return;

            var click = UnityEngine.Object.Instantiate(native);
            click.hideFlags = HideFlags.HideAndDontSave;
            click.Id = item.Id + "_click";
            click.SelfOnly = kind != Effect.PhoenixEmber;
            click.Cooldown = Recharge;
            click.NoResonate = true;
            switch (kind)
            {
                case Effect.Shell: click.SpellName = "Ancient Shell Echo"; break;
                case Effect.LunarPulse: click.SpellName = "Lunar Cycle Echo"; break;
                case Effect.PhoenixEmber:
                    click.SpellName = "Phoenix Flame Echo";
                    click.Type = Spell.SpellType.Damage;
                    click.SpellRange = 20f;
                    break;
            }
            click.SpellDesc = kind switch
            {
                Effect.Shell => $"Grants a {Shell(profile.Tier)} HP ward for 6s.",
                Effect.LunarPulse => $"Restores {Mana(profile.Tier)} mana.",
                Effect.PhoenixEmber => $"Burns a visible target for {Ember(profile.Tier)} damage twice over 3s.",
                _ => native.SpellDesc
            };
            item.ItemEffectOnClick = click;
            item.MustBeEquippedToClick = true;
            item.SpellCastTime = kind is Effect.MinorHealing or Effect.MinorRegeneration ? 1f : 0f;
            item.Disposable = false;
            item.Lore += $"\nUse while equipped · {click.SpellName} · {Recharge:0}s shared item recharge\n{click.SpellDesc}";
            Clicks[click] = (kind, profile.Tier);
        }

        internal static int Shell(int tier) => 25 + 8 * tier;
        internal static int Mana(int tier) => 12 + 3 * tier;
        internal static int Ember(int tier) => 15 + 5 * tier;
        internal static bool TryGet(Spell spell, out (Effect Kind, int Tier) result)
        {
            result = default;
            return spell != null && Clicks.TryGetValue(spell, out result);
        }

        internal static int Amount(Spell spell, int basis, int tier, Stats wearer, int rank = -1) =>
            FusionGameplay.ScaleItemSpellAmount(spell, wearer,
                EquipmentEffectScaling.Scale(basis, EquipmentEffectScaling.TierMultiplier(tier)), rank);

        internal static string Describe(Spell spell, Stats wearer, int rank)
        {
            if (!TryGet(spell, out var effect)) return spell.SpellDesc;
            int tier = effect.Tier;
            return effect.Kind switch
            {
                Effect.Shell => $"Grants a {Amount(spell, Shell(tier), tier, wearer, rank)} HP ward for 6s.",
                Effect.LunarPulse => $"Restores {Amount(spell, Mana(tier), tier, wearer, rank)} mana.",
                Effect.PhoenixEmber => $"Burns a visible target twice over 3s for {Amount(spell, Ember(tier), tier, wearer, rank)} damage per tick before resistance.",
                Effect.MinorHealing => $"Base healing {Amount(spell, FusionGameplay.NativeDirectHealing(spell), tier, wearer, rank)} before healing modifiers.",
                _ => $"Base healing {Amount(spell, (spell.StatusEffectToApply ?? spell).TargetHealing, tier, wearer, rank)} per tick before healing modifiers."
            };
        }

        private static bool Use(ItemIcon __instance)
        {
            var spell = __instance.MyItem?.ItemEffectOnClick;
            if (spell == null || !TryGet(spell, out var effect)) return true;
            var caster = GameData.PlayerStats?.Myself;
            if (caster == null || !caster.Alive || caster.MySpells == null || caster.MySpells.isCasting()
                || __instance.DisplayOnly || GameData.PlayerInv?.EquipmentSlots?.Contains(__instance) != true
                || __instance.MyItem.Classes?.Contains(caster.MyStats.CharacterClass) != true) return false;
            string owner = caster.MyStats.MyName;
            if (ReadyAt.TryGetValue(owner, out float readyAt) && readyAt > Time.time)
            {
                FusionGameplay.DungeonClickMessage(spell.SpellName, $"recharges in {Mathf.CeilToInt(readyAt - Time.time)}s.");
                return false;
            }
            bool cast = effect.Kind is Effect.MinorHealing or Effect.MinorRegeneration
                ? caster.MySpells.StartSpell(spell, caster.MyStats, __instance.MyItem.SpellCastTime)
                : FusionGameplay.CastDungeonEcho(caster, spell, effect, EquipmentFusion.RankOf(__instance.Quantity));
            if (cast) ReadyAt[owner] = Time.time + Recharge;
            return false;
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static void DungeonClickMessage(string name, string message) => ReportSpellResult(name, message);

        internal static bool CastDungeonEcho(Character caster, Spell spell, (DungeonItemSpells.Effect Kind, int Tier) effect, int rank = -1)
        {
            var game = active;
            if (game == null) return false;
            int Amount(int basis) => DungeonItemSpells.Amount(spell, basis, effect.Tier, caster.MyStats, rank);
            switch (effect.Kind)
            {
                case DungeonItemSpells.Effect.Shell:
                    if (!game.Ward(caster, Amount(DungeonItemSpells.Shell(effect.Tier)), 6f, scaleBuff: false, spellName: spell.SpellName)) return false;
                    TrainItemEffect(caster, spell);
                    return true;
                case DungeonItemSpells.Effect.LunarPulse:
                    if (RestoreMana(caster.MyStats, Amount(DungeonItemSpells.Mana(effect.Tier)), spell.SpellName) <= 0) return false;
                    TrainItemEffect(caster, spell);
                    return true;
                case DungeonItemSpells.Effect.PhoenixEmber:
                    var target = GameData.PlayerControl?.CurrentTarget;
                    if (!CanOpenAgainst(target, caster) || !Visible(target) || !Near(caster, target, spell.SpellRange))
                    {
                        DungeonClickMessage(spell.SpellName, "requires a visible enemy within 20 m.");
                        return false;
                    }
                    int damage = Amount(DungeonItemSpells.Ember(effect.Tier));
                    for (int pulse = 1; pulse <= 2; pulse++)
                    {
                        game.Schedule(caster.MyStats, pulse * 1.5f, () =>
                        {
                            if (!caster.Alive || !CanOpenAgainst(target, caster)) return;
                            int dealt = game.Hit(caster, target, damage, canOpen: true,
                                type: GameData.DamageType.Elemental, spellName: spell.SpellName,
                                periodic: true, masteryScaled: false, spellSource: spell);
                            if (dealt > 0) TrainItemEffect(caster, spell);
                        });
                    }
                    return true;
                default: return false;
            }
        }
    }
}
