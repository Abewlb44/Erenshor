using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The other human players in a co-op session (ErenshorCoop). On your screen each is a stand-in character; their real
    // stats live on their own computer, so this mod's bonuses must be applied there, not to the stand-in.
    internal static class CoopRoster
    {
        private static bool resolved;
        private static FieldInfo instanceField, playersField, characterField, zoneField;
        private static PropertyInfo runningProperty;
        private static int cachedFrame = -1;
        private static readonly List<Character> cached = new List<Character>();

        private static void Resolve()
        {
            if (resolved) return;
            var client = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ErenshorCoop.Client.ClientConnectionManager"))
                .FirstOrDefault(type => type != null);
            if (client == null) return;
            resolved = true;
            instanceField = AccessTools.Field(client, "Instance");
            playersField = AccessTools.Field(client, "Players");
            runningProperty = AccessTools.Property(client, "IsRunning");
            var entity = client.Assembly.GetType("ErenshorCoop.Shared.Entity");
            characterField = entity == null ? null : AccessTools.Field(entity, "character");
            zoneField = entity == null ? null : AccessTools.Field(entity, "zone");
        }

        internal static bool Running
        {
            get
            {
                Resolve();
                var instance = instanceField?.GetValue(null) as UnityEngine.Object;
                return instance != null && runningProperty?.GetValue(instance) is true;
            }
        }

        // Other human players in your zone, as their stand-in characters on your screen.
        internal static IReadOnlyList<Character> Remote()
        {
            if (cachedFrame == Time.frameCount) return cached;
            cachedFrame = Time.frameCount;
            cached.Clear();
            try
            {
                if (!Running || !(playersField?.GetValue(instanceField.GetValue(null)) is IDictionary players)) return cached;
                string scene = SceneManager.GetActiveScene().name;
                foreach (var proxy in players.Values)
                {
                    if (!(proxy is Component component) || component == null) continue;
                    if (zoneField != null && !Equals(zoneField.GetValue(proxy), scene)) continue;
                    if (characterField?.GetValue(proxy) is Character character && character != null
                        && character.gameObject.activeInHierarchy && character.MyStats != null) cached.Add(character);
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AscendantRealms] Could not read co-op players: " + exception.Message);
            }
            return cached;
        }

        internal static bool IsRemote(Character character) => character != null && Remote().Contains(character);
    }

    internal sealed partial class FusionGameplay
    {
        // --- Paladin auras -------------------------------------------------------------------------------------------
        // Each second, a co-op player standing in your aura gets a marker buff named after it. ErenshorCoop sends status
        // effects with a spare number (the damage bonus, unused by these markers): it carries the aura's tier and mastery,
        // so the friend's own game grants the same stats you see on your side.
        private const string AuraLinkPrefix = "ascendant_aura_link_";
        private const int AuraLinkTierUnit = 100000;
        private static readonly Dictionary<PaladinArt, Spell> auraLinks = new Dictionary<PaladinArt, Spell>();

        private static IEnumerable<PaladinArt> LinkedAuraArts => new[] { DawnAuraArt, VigilAuraArt, BannerArt };

        private Spell AuraLinkSpell(PaladinArt art)
        {
            if (auraLinks.TryGetValue(art, out var spell) && spell != null) return spell;
            spell = ScriptableObject.CreateInstance<Spell>();
            spell.name = spell.Id = AuraLinkPrefix + (int)art;
            spell.SpellName = PaladinArtName(art);
            spell.SpellDesc = $"Inside a co-op ally's {PaladinArtName(art)}.";
            spell.Type = Spell.SpellType.Beneficial;
            spell.SpellDurationInTicks = 1;
            spell.StatusEffectMessageOnPlayer = spell.StatusEffectMessageOnNPC = "";
            try { spell.SpellIcon = VanillaPaladinIcon(art); } catch { }
            auraLinks[art] = spell;
            return spell;
        }

        private static bool ResolveAuraLink(string __0, ref Spell __result)
        {
            if (active == null || __0 == null || !__0.StartsWith(AuraLinkPrefix, StringComparison.Ordinal)
                || !int.TryParse(__0.Substring(AuraLinkPrefix.Length), out int index)) return true;
            var art = (PaladinArt)index;
            if (!IsAuraArt(art)) return true;
            __result = active.AuraLinkSpell(art);
            return false;
        }

        private void ShareAurasWithCoop(Character caster)
        {
            if (caster == null || !caster.Alive || paladinAuras.Count == 0) return;
            var friends = CoopRoster.Remote();
            if (friends.Count == 0) return;
            foreach (var art in LinkedAuraArts)
            {
                if (!AuraActive(art, out int tier)) continue;
                int code = tier * AuraLinkTierUnit + Mathf.Clamp(Mathf.RoundToInt(AuraScale(art) * 1000f), 0, AuraLinkTierUnit - 1);
                var link = AuraLinkSpell(art);
                foreach (var friend in friends)
                    if (friend.Alive && InAura(art, caster, friend))
                        friend.MyStats.AddStatusEffect(link, true, code, caster, 1f);
            }
        }

        // On the receiving side: the aura bonus a co-op Paladin's marker grants this character.
        private static float LinkedAuraStat(Stats stats, AuraStat stat)
        {
            var effects = stats?.StatusEffects;
            if (effects == null) return 0f;
            string id = AuraLinkPrefix + (int)AuraStatArt(stat);
            float best = 0f;
            foreach (var status in effects)
            {
                if (status?.Effect == null || status.Duration <= 0f || status.Effect.Id != id) continue;
                int code = Mathf.RoundToInt(status.bonusDmg);
                int tier = code / AuraLinkTierUnit;
                float scale = code % AuraLinkTierUnit / 1000f;
                if (tier <= 0 || scale <= 0f) continue;
                best = Mathf.Max(best, AuraStatBase(stat, tier) * scale);
            }
            return best;
        }

        // --- Buffs you cast on a co-op player --------------------------------------------------------------------------
        // Your buff potency (mastery, rank, Atlas, enchantments) and buff duration ride in the same spare number:
        //   7,PPP,DDD  ->  +PPP% stats and +DDD% duration (spell buffs)
        //   8,PPP,RRR  ->  +PPP% stats and +RRR% haste/lifesteal (your levelled aura item)
        private const int BuffLinkCode = 7000000, AuraItemLinkCode = 8000000;

        private void InstallCoopBuffSync()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SpellDB), "GetSpellByID", new[] { typeof(string) }),
                prefix: PatchMethod(nameof(ResolveAuraLink)));
            var four = AccessTools.DeclaredMethod(typeof(Stats), "AddStatusEffect",
                new[] { typeof(Spell), typeof(bool), typeof(float), typeof(Character) });
            var five = AccessTools.DeclaredMethod(typeof(Stats), "AddStatusEffect",
                new[] { typeof(Spell), typeof(bool), typeof(int), typeof(Character), typeof(float) });
            if (four != null)
                harmony.Patch(four, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(TagBuffForCoop))) { priority = Priority.First },
                    postfix: PatchMethod(nameof(ExtendLinkedBuff)));
            if (five != null)
                harmony.Patch(five, prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(TagTimedBuffForCoop))) { priority = Priority.First },
                    postfix: PatchMethod(nameof(ExtendLinkedBuff)));
        }

        private static void TagBuffForCoop(Stats __instance, Spell __0, ref float __2, Character __3)
        {
            int code = CoopBuffCode(__instance, __0, Mathf.RoundToInt(__2), __3);
            if (code != 0) __2 = code;
        }

        private static void TagTimedBuffForCoop(Stats __instance, Spell __0, ref int __2, Character __3)
        {
            int code = CoopBuffCode(__instance, __0, __2, __3);
            if (code != 0) __2 = code;
        }

        private static int CoopBuffCode(Stats target, Spell spell, int current, Character caster)
        {
            var player = GameData.PlayerStats;
            if (current != 0 || spell == null || player == null || caster == null || caster != player.Myself
                || target == null || !CoopRoster.Running || !CoopRoster.IsRemote(target.Myself)) return 0;
            // Only plain stat buffs: the game reads the number as a damage, healing or (for bard songs) duration bonus otherwise.
            if (spell.BardSong || spell.TargetDamage > 0 || spell.TargetHealing > 0 || spell.DamageShield > 0 || spell.AddProc != null
                || spell.Id != null && spell.Id.StartsWith(AuraLinkPrefix, StringComparison.Ordinal)) return 0;
            if (WorldrootGameplay.IsEquippedAura(spell, player))
            {
                var aura = WorldrootGameplay.EquippedAura(player);
                int stats = Mathf.Clamp(WorldrootGameplay.LevelledAuraAmount(aura, 1000, player) / 10 - 100, 0, 999);
                int rates = Mathf.Clamp(Mathf.RoundToInt(WorldrootGameplay.LevelledAuraRate(aura, 100f, player) - 100f), 0, 999);
                return stats == 0 && rates == 0 ? 0 : AuraItemLinkCode + stats * 1000 + rates;
            }
            if (!WorldrootGameplay.IsTimedStatBuff(spell)) return 0;
            var source = active?.resolver?.Caster == caster && active.resolver.Spell is Spell cast
                && (cast == spell || cast.StatusEffectToApply == spell) ? cast : spell;
            int potency = Mathf.Clamp(Mathf.RoundToInt(WorldrootGameplay.RankedBuffPercent(source, player)), 0, 999);
            int duration = Mathf.Clamp(Mathf.RoundToInt(WorldrootGameplay.BuffDuration(player)), 0, 999);
            return potency == 0 && duration == 0 ? 0 : BuffLinkCode + potency * 1000 + duration;
        }

        // A buff that arrived from a co-op player with their bonuses attached (never one you cast yourself).
        internal static bool LinkedBuff(StatusEffect status, out bool auraItem, out int stats, out int extra)
        {
            auraItem = false; stats = extra = 0;
            if (status == null || status.bonusDmg < BuffLinkCode || status.bonusDmg >= AuraItemLinkCode + 1000000) return false;
            var me = GameData.PlayerStats?.Myself;
            if (me != null && status.Owner == me) return false;
            int code = Mathf.RoundToInt(status.bonusDmg);
            auraItem = code >= AuraItemLinkCode;
            code -= auraItem ? AuraItemLinkCode : BuffLinkCode;
            stats = code / 1000;
            extra = code % 1000;
            return true;
        }

        private static void ExtendLinkedBuff(Stats __instance, Spell __0)
        {
            var effects = __instance?.StatusEffects;
            if (effects == null || __0 == null) return;
            foreach (var status in effects)
            {
                if (status?.Effect != __0 || !LinkedBuff(status, out bool auraItem, out _, out int extra) || auraItem || extra <= 0) continue;
                float baseTicks = Mathf.Max(1f, __0.SpellDurationInTicks);
                // Extend once from the spell's own length; a refresh resets the timer to the same extended length.
                if (status.Duration <= baseTicks + .01f) status.Duration = Mathf.Round(status.Duration * (1f + extra / 100f));
            }
        }
    }

    internal sealed partial class WorldrootGameplay
    {
        // The stat potency your own buffs get from mastery, rank, Atlas and enchantments, as a percentage.
        internal static float RankedBuffPercent(Spell spell, Stats caster)
        {
            int rank = FusionGameplay.CastingRank(spell, caster);
            return BuffPotency(caster) + FusionGameplay.BuffStatMasteryPercent(spell) + 2 * rank
                + SpellLineProgression.BuffPotency(spell, rank);
        }

        private static int ApplyLinkedStat(int amount, StatusEffect status) =>
            amount > 0 && FusionGameplay.LinkedBuff(status, out _, out int stats, out _) && stats > 0
                ? amount + Mathf.RoundToInt(amount * stats / 100f) : amount;

        private static float ApplyLinkedRate(float amount, StatusEffect status) =>
            amount > 0f && FusionGameplay.LinkedBuff(status, out bool auraItem, out _, out int rates) && auraItem && rates > 0
                ? (float)Math.Round(amount * (1f + rates / 100f), 1) : amount;
    }
}
