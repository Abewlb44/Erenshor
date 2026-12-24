using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal static class DungeonWeaponProcs
    {
        internal enum Effect
        {
            Strike, Chain, Sunder, Siphon, Leech, Snare, Interrupt, Ward,
            Venom, Burn, Rally, Protection, Mending,
            // Lesser versions of keystone effects.
            Nova, Echo, Execute
        }

        private static readonly Effect[] Krakengard =
        {
            Effect.Chain, Effect.Sunder, Effect.Siphon, Effect.Snare, Effect.Ward, Effect.Nova,
            Effect.Interrupt, Effect.Burn, Effect.Rally, Effect.Leech, Effect.Protection, Effect.Echo, Effect.Execute
        };
        private static readonly Effect[] IslandTomb =
        {
            Effect.Ward, Effect.Burn, Effect.Protection, Effect.Echo, Effect.Interrupt, Effect.Snare,
            Effect.Leech, Effect.Rally, Effect.Execute, Effect.Chain, Effect.Siphon, Effect.Sunder, Effect.Nova
        };
        private static readonly Effect[] Bonepits =
        {
            Effect.Strike, Effect.Venom, Effect.Execute, Effect.Leech, Effect.Sunder, Effect.Snare,
            Effect.Protection, Effect.Nova, Effect.Siphon, Effect.Rally, Effect.Chain, Effect.Echo, Effect.Interrupt
        };

        internal const int NovaPercent = 35, EchoPercent = 30, ExecutePercent = 50, ExecuteHealth = 35;

        // Simple single-target vanilla damage spells, so procs borrow existing spell art that changes from tier to tier.
        private static Spell VanillaStrike(Spell[] spells, GameData.DamageType type, int seed)
        {
            var pool = spells.Where(spell => spell && spell.Type == Spell.SpellType.Damage && spell.MyDamageType == type
                    && spell.SpellIcon != null && spell.TargetDamage > 0 && spell.StatusEffectToApply == null
                    && !spell.GroupEffect && !spell.Lifetap && !spell.SelfOnly && !spell.InflictOnSelf && !spell.ApplyToCaster
                    && !spell.HardcodedUseCase && !spell.WornEffect && !spell.RootTarget && !spell.StunTarget && !spell.CharmTarget
                    && !spell.FearTarget && !spell.CrowdControlSpell && !spell.JoltSpell && !spell.TauntSpell && !spell.BardSong
                    && !spell.BardAura && spell.PetToSummon == null && !string.IsNullOrEmpty(spell.Id))
                .OrderBy(spell => spell.Id, StringComparer.Ordinal).ToArray();
            return pool.Length == 0 ? null : pool[seed % pool.Length];
        }

        // Vanilla buff icons for item buffs that have no vanilla spell of their own.
        internal static Sprite BuffIcon(IEnumerable<Spell> spells, int seed)
        {
            var pool = spells?.Where(spell => spell && spell.Type == Spell.SpellType.Beneficial && spell.SpellIcon != null
                    && !spell.WornEffect && !spell.BardSong && !spell.BardAura && !spell.HardcodedUseCase && !string.IsNullOrEmpty(spell.Id))
                .OrderBy(spell => spell.Id, StringComparer.Ordinal).Select(spell => spell.SpellIcon).Distinct().ToArray();
            return pool == null || pool.Length == 0 ? null : pool[seed % pool.Length];
        }
        private static readonly Dictionary<Spell, (Effect Kind, int Tier)> Effects =
            new Dictionary<Spell, (Effect Kind, int Tier)>();

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellDB), "GetSpellByID", new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(DungeonWeaponProcs), nameof(ResolveSaved)));

        internal static bool TryGet(Spell spell, out (Effect Kind, int Tier) effect)
        {
            effect = default;
            return spell != null && Effects.TryGetValue(spell, out effect);
        }

        private static bool ResolveSaved(string __0, ref Spell __result)
        {
            if (string.IsNullOrEmpty(__0)) return true;
            bool tick = __0.EndsWith("_proc_tick", StringComparison.Ordinal);
            bool click = __0.EndsWith("_click", StringComparison.Ordinal);
            int suffix = tick ? 10 : click ? 6 : __0.EndsWith("_proc", StringComparison.Ordinal) ? 5 : 0;
            if (suffix == 0) return true;
            string itemId = __0.Substring(0, __0.Length - suffix);
            if (!DungeonLoot.IsGearId(itemId)) return true;
            var item = GameData.ItemDB?.GetItemByID(itemId);
            if (item == null) return true;
            var proc = click ? item.ItemEffectOnClick : item.IsWand ? item.WandEffect : item.IsBow ? item.BowEffect : item.WeaponProcOnHit;
            if (proc == null || proc.Id != itemId + (click ? "_click" : "_proc")) return true;
            __result = tick ? proc.StatusEffectToApply : proc;
            return __result == null;
        }

        internal static void Apply(Item item, KrakengardRelicProfile profile, string maker, GameData.DamageType school, bool mending)
        {
            bool bracer = item.RequiredSlot == Item.SlotType.Bracer;
            if ((profile.IslandTomb || profile.Bonepits) && item.IsWand) { item.WandEffect = null; item.WandProcChance = 0; }
            if ((profile.IslandTomb || profile.Bonepits) && item.IsBow) { item.BowEffect = null; item.BowProcChance = 0; }
            if (!profile.Boss || (item.WeaponDmg <= 0 && !bracer) || item.Instrument) return;
            var spells = GameData.SpellDatabase?.SpellDatabase;
            if (spells == null) return;
            int tier = profile.Tier;
            var table = profile.Bonepits ? Bonepits : profile.IslandTomb ? IslandTomb : Krakengard;
            var kind = mending ? Effect.Mending : table[(tier - 1 + profile.Family * 3 + profile.Entry * 7) % table.Length];
            bool buff = kind is Effect.Rally or Effect.Protection;
            bool burn = kind == Effect.Burn;
            string nativeName = kind switch
            {
                Effect.Chain => "Minor Lightning",
                Effect.Mending => "Minor Healing",
                Effect.Protection => "Minor Protection",
                Effect.Rally => "Blessing of Strength",
                Effect.Leech => "Theft of Life",
                Effect.Venom => "Weak Poison",
                Effect.Snare => "Tangle",
                _ => "Magic Bolt"
            };
            Spell Native(string name) => spells.FirstOrDefault(spell => spell && spell.SpellName == name);
            var cosmetic = Native(nativeName);
            var source = mending ? spells.Where(spell => spell && spell.Type == Spell.SpellType.Heal && spell.HP > 0
                    && spell.Mana == 0 && spell.PercentManaRestoration == 0 && spell.LevelScaledManaRestoration == 0f
                    && spell.StatusEffectToApply == null && !spell.Lifetap && !spell.GroupEffect && !spell.InflictOnSelf
                    && !spell.SelfOnly && !spell.HardcodedUseCase && !spell.WornEffect)
                .OrderBy(spell => spell.SpellName != "Minor Healing").ThenBy(spell => spell.RequiredLevel).FirstOrDefault()
                : Native("Magic Bolt");
            if (kind == Effect.Chain && cosmetic is { Type: Spell.SpellType.Damage, StatusEffectToApply: null, GroupEffect: false })
                source = cosmetic;
            var damageType = kind switch
            {
                Effect.Chain or Effect.Snare or Effect.Burn => GameData.DamageType.Elemental,
                Effect.Sunder => GameData.DamageType.Physical,
                Effect.Leech or Effect.Siphon => GameData.DamageType.Void,
                Effect.Venom => GameData.DamageType.Poison,
                _ => school
            };
            int seed = tier * 5 + profile.Family * 3 + profile.Entry + (profile.IslandTomb ? 11 : profile.Bonepits ? 23 : 0);
            Sprite icon = cosmetic?.SpellIcon;
            if (!buff && !mending)
            {
                // Mix in a different vanilla damage spell's look per tier and family.
                var look = VanillaStrike(spells, damageType, seed) ?? VanillaStrike(spells, GameData.DamageType.Magic, seed);
                if (look)
                {
                    source = look;
                    icon = look.SpellIcon;
                }
            }
            else if (buff) icon = BuffIcon(spells, seed) ?? icon;
            if (!source) return;
            var proc = UnityEngine.Object.Instantiate(source);
            proc.hideFlags = HideFlags.HideAndDontSave;
            proc.Id = item.Id + "_proc";
            proc.SpellName = proc.name = $"{maker} {Title(kind)}";
            proc.SpellIcon = icon ?? source.SpellIcon;
            proc.SpellChargeTime = 0;
            proc.ManaCost = 0;
            proc.NoResonate = true;
            proc.Cooldown = 0;
            // Procs grow with the item's other stats, not with the slower weapon damage.
            int strike = 16 + 4 * tier + Mathf.RoundToInt(item.WeaponDmg * .55f * DungeonLoot.Budget(tier, false) / DungeonLoot.WeaponBudgetOf(tier, false));
            proc.TargetDamage = buff || mending ? 0 : kind == Effect.Strike ? strike
                : Mathf.Max(1, strike * (kind is Effect.Venom or Effect.Burn ? 45 : 65) / 100);
            proc.MyDamageType = damageType;
            if (mending)
            {
                proc.HP = proc.TargetHealing = 4 + 2 * tier;
                proc.CasterHealing = 0;
            }
            if (buff)
            {
                proc.Type = Spell.SpellType.Beneficial;
                proc.SelfOnly = true;
                proc.StatusEffectToApply = proc;
                proc.SpellDurationInTicks = 2;
                if (kind == Effect.Rally) proc.AtkRollModifier = 1 + tier / 3;
                else proc.AC = 4 + tier;
            }
            if (kind is Effect.Venom or Effect.Burn)
            {
                var nativeTick = Native("Weak Poison");
                var template = nativeTick?.StatusEffectToApply ?? nativeTick;
                if (template != null)
                {
                    var dot = UnityEngine.Object.Instantiate(template);
                    dot.hideFlags = HideFlags.HideAndDontSave;
                    dot.Id = proc.Id + "_tick";
                    dot.SpellName = dot.name = proc.SpellName;
                    dot.StatusEffectToApply = null;
                    dot.SpellDurationInTicks = burn ? 2 : 3;
                    dot.TargetDamage = Math.Max(1, strike / (burn ? 4 : 5));
                    dot.MyDamageType = proc.MyDamageType;
                    dot.SpellIcon = proc.SpellIcon;
                    dot.NoResonate = true;
                    proc.StatusEffectToApply = dot;
                }
            }
            float tierFactor = EquipmentEffectScaling.TierMultiplier(tier);
            EquipmentEffectScaling.ScaleBuff(proc, tierFactor);
            proc.TargetDamage = EquipmentEffectScaling.Scale(proc.TargetDamage, tierFactor);
            if (proc.StatusEffectToApply != null && proc.StatusEffectToApply.Id == proc.Id + "_tick")
                proc.StatusEffectToApply.TargetDamage = EquipmentEffectScaling.Scale(proc.StatusEffectToApply.TargetDamage, tierFactor);
            proc.SpellDesc = Description(proc, kind, tier);
            Effects[proc] = (kind, tier);
            float chance = 3 + tier / 3 + (profile.Entry % 3 == 2 ? 1 : 0) - (bracer ? 1 : 0);
            if (item.IsWand) { item.WandEffect = proc; item.WandProcChance = chance; }
            else if (item.IsBow) { item.BowEffect = proc; item.BowProcChance = chance; }
            else { item.WeaponProcOnHit = proc; item.WeaponProcChance = chance; }
        }

        private static string Title(Effect kind) => kind switch
        {
            Effect.Chain => "Arc", Effect.Sunder => "Sunder", Effect.Siphon => "Siphon",
            Effect.Leech => "Life Draw", Effect.Snare => "Snare", Effect.Interrupt => "Disruption",
            Effect.Ward => "Ward", Effect.Venom => "Venom", Effect.Burn => "Embers",
            Effect.Rally => "Rally", Effect.Protection => "Protection", Effect.Mending => "Mending",
            Effect.Nova => "Nova", Effect.Echo => "Echo", Effect.Execute => "Reckoning",
            _ => "Strike"
        };

        internal static int Sunder(int tier) => 4 + tier / 2;
        internal static int Mana(int tier) => 3 + tier;
        internal static int Ward(int tier) => 12 + tier * 4;

        internal static int Rider(int value, int tier, float progress, int maximum = int.MaxValue) =>
            Math.Min(maximum, EquipmentEffectScaling.Scale(value, EquipmentEffectScaling.TierMultiplier(tier) * progress));

        private static string Description(Spell proc, Effect kind, int tier)
        {
            string hit = proc.TargetDamage > 0 ? $"Deals {proc.TargetDamage} {proc.MyDamageType.ToString().ToLowerInvariant()} damage." : "";
            return (hit + " " + EffectDescription(proc, kind, tier, 1f)).Trim();
        }

        internal static string EffectDescription(Spell proc, Effect kind, int tier, float progress) =>
            kind switch
            {
                Effect.Chain => "Arcs to a second engaged enemy within 6 m for half the landed hit.",
                Effect.Sunder => $"Reduces the target’s armor by {Rider(Sunder(tier), tier, progress, 25)}% for 5s.",
                Effect.Siphon => $"Restores up to {Rider(Mana(tier), tier, progress)} mana from a landed hit.",
                Effect.Leech => "Returns 40% of the landed hit as healing.",
                Effect.Snare => $"Slows the target’s movement by {Rider(25, tier, progress, 60)}% for 4s.",
                Effect.Interrupt => "Interrupts an active cast on a landed hit against eligible enemies.",
                Effect.Ward => $"A landed hit grants a {Rider(Ward(tier), tier, progress)} HP ward for 5s.",
                Effect.Venom or Effect.Burn when proc.StatusEffectToApply != null =>
                    $"Applies {proc.StatusEffectToApply.TargetDamage} damage per tick for {proc.StatusEffectToApply.SpellDurationInTicks} ticks.",
                Effect.Rally => $"+{EquipmentEffectScaling.Scale(proc.AtkRollModifier, progress)} attack bonus for 2 ticks.",
                Effect.Protection => $"+{EquipmentEffectScaling.Scale(proc.AC, progress)} armor for 2 ticks.",
                Effect.Mending => $"Restores {proc.TargetHealing} health.",
                Effect.Nova => $"Bursts onto up to 2 other engaged enemies within 6 m for {NovaPercent}% of the landed hit.",
                Effect.Echo => $"Echoes {EchoPercent}% of the landed hit onto the target 1s later.",
                Effect.Execute => $"Deals {ExecutePercent}% of the landed hit again to targets below {ExecuteHealth}% health.",
                _ => ""
            };
    }

    internal sealed partial class FusionGameplay
    {
        private static bool ResolveDungeonSupportProc(ResolveFrame frame)
        {
            if (!frame.ItemProc || !DungeonWeaponProcs.TryGet(frame.Spell, out var effect)) return false;
            var wearer = frame.Caster.MyStats;
            if (effect.Kind == DungeonWeaponProcs.Effect.Mending)
            {
                wearer.HealMe(frame.Spell, frame.Spell.TargetHealing, false, false, frame.Caster);
                return true;
            }
            if (effect.Kind is not DungeonWeaponProcs.Effect.Rally and not DungeonWeaponProcs.Effect.Protection) return false;
            var buff = frame.Spell;
            wearer.AddStatusEffect(buff, true, buff.SpellDurationInTicks, frame.Caster);
            return true;
        }

        private void ApplyDungeonWeaponRider(ResolveFrame frame)
        {
            if (!frame.ItemProc || frame.Best is not { Healing: false, Amount: > 0 } hit
                || !DungeonWeaponProcs.TryGet(frame.Spell, out var effect)) return;
            var caster = frame.Caster;
            var target = hit.Target.Myself;
            if (caster == null || target == null || !caster.Alive || Friendly(target, caster)) return;
            float progress = ItemEffectProgress(frame.Spell, caster.MyStats);
            switch (effect.Kind)
            {
                case DungeonWeaponProcs.Effect.Chain:
                    var next = TierEnemies(caster, target.transform.position, target, 1).FirstOrDefault();
                    if (next != null)
                    {
                        Schedule(caster.MyStats, 0f, () =>
                        {
                            if (!caster.Alive) return;
                            int dealt = Hit(caster, next, hit.Amount / 2, type: GameData.DamageType.Elemental,
                                masteryScaled: false, spellSource: frame.Spell);
                            if (dealt > 0) ReportSpellResult(frame.Spell.SpellName, $"arcs to {next.MyStats.MyName} for {dealt} damage.");
                        });
                    }
                    break;
                case DungeonWeaponProcs.Effect.Sunder:
                    ArmorCrack(target, DungeonWeaponProcs.Rider(DungeonWeaponProcs.Sunder(effect.Tier), effect.Tier, progress, 25), 5f);
                    break;
                case DungeonWeaponProcs.Effect.Siphon:
                    RestoreMana(caster.MyStats, DungeonWeaponProcs.Rider(DungeonWeaponProcs.Mana(effect.Tier), effect.Tier, progress), frame.Spell.SpellName);
                    break;
                case DungeonWeaponProcs.Effect.Leech:
                    int before = caster.MyStats.CurrentHP;
                    caster.MyStats.HealMe(Pct(hit.Amount, 40));
                    int restored = caster.MyStats.CurrentHP - before;
                    if (restored > 0)
                    {
                        RecordMeter(CombatSpellRecordKey(frame.Spell), frame.Spell.SpellName, restored, true, frame.Spell);
                        ReportSpellResult(frame.Spell.SpellName, $"restores {restored} HP.");
                    }
                    break;
                case DungeonWeaponProcs.Effect.Snare: ApplyShortSlow(target, DungeonWeaponProcs.Rider(25, effect.Tier, progress, 60), 4f); break;
                case DungeonWeaponProcs.Effect.Interrupt: TryTierInterrupt(caster, target); break;
                case DungeonWeaponProcs.Effect.Ward:
                    Ward(caster, DungeonWeaponProcs.Rider(DungeonWeaponProcs.Ward(effect.Tier), effect.Tier, progress), 5f,
                        scaleBuff: false, spellName: frame.Spell.SpellName);
                    break;
                case DungeonWeaponProcs.Effect.Nova:
                    var type = frame.Spell.MyDamageType;
                    int splash = Pct(hit.Amount, DungeonWeaponProcs.NovaPercent);
                    foreach (var other in TierEnemies(caster, target.transform.position, target, 2))
                    {
                        int dealt = Hit(caster, other, splash, type: type, masteryScaled: false, spellSource: frame.Spell);
                        if (dealt > 0) ReportSpellResult(frame.Spell.SpellName, $"bursts onto {other.MyStats.MyName} for {dealt} damage.");
                    }
                    break;
                case DungeonWeaponProcs.Effect.Echo:
                    int echo = Pct(hit.Amount, DungeonWeaponProcs.EchoPercent);
                    var echoType = frame.Spell.MyDamageType;
                    Schedule(caster.MyStats, 1f, () =>
                    {
                        if (!caster.Alive || target == null || !target.Alive) return;
                        int dealt = Hit(caster, target, echo, type: echoType, masteryScaled: false, spellSource: frame.Spell);
                        if (dealt > 0) ReportSpellResult(frame.Spell.SpellName, $"echoes for {dealt} damage.");
                    });
                    break;
                case DungeonWeaponProcs.Effect.Execute:
                    var health = target.MyStats;
                    if (health == null || health.CurrentMaxHP <= 0
                        || health.CurrentHP * 100 > health.CurrentMaxHP * DungeonWeaponProcs.ExecuteHealth) break;
                    int extra = Hit(caster, target, Pct(hit.Amount, DungeonWeaponProcs.ExecutePercent),
                        type: frame.Spell.MyDamageType, masteryScaled: false, spellSource: frame.Spell);
                    if (extra > 0) ReportSpellResult(frame.Spell.SpellName, $"strikes the wounded target for {extra} more damage.");
                    break;
            }
        }
    }
}
