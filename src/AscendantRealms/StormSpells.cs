using System;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Vanilla Invoke Storm / Dissipate Storm only nudge the weather targets, which the zone's weather trend
    // and random drift soon undo, and in co-op the zone owner's weather overwrites a joiner's cast entirely.
    // Here the local cast takes hold at once, Invoke Storm holds for a while, and a joiner's cast is
    // forwarded to the zone owner, whose weather ErenshorCoop then syncs to everyone.
    internal static class StormSpells
    {
        private const string InvokeName = "Invoke Storm";
        private const string DissipateName = "Dissipate Storm";
        private const float StormHold = 90f;
        private const float StormWeight = .9f;
        private static FieldInfo vesselSpell, vesselSource, atmosphereSun;
        private static float holdUntil;
        private static AtmosphereColors heldAtmosphere;

        internal static void Install(Harmony harmony)
        {
            vesselSpell = AccessTools.Field(typeof(SpellVessel), "spell");
            vesselSource = AccessTools.Field(typeof(SpellVessel), "SpellSource");
            atmosphereSun = AccessTools.Field(typeof(AtmosphereColors), "Sun");
            var misc = AccessTools.DeclaredMethod(typeof(SpellVessel), "DoMiscSpells");
            if (misc == null || vesselSpell == null || vesselSource == null)
                throw new MissingMemberException("SpellVessel storm spell members were not found.");
            harmony.Patch(misc, prefix: new HarmonyMethod(typeof(StormSpells), nameof(ResolveWeatherSpell)));
            foreach (var cast in AccessTools.GetDeclaredMethods(typeof(CastSpell)).Where(method =>
                (method.Name == "StartSpell" || method.Name == "StartSpellNoAnim")
                && method.GetParameters().Length >= 2
                && method.GetParameters()[0].ParameterType == typeof(Spell)
                && method.GetParameters()[1].ParameterType == typeof(Stats)))
                harmony.Patch(cast, prefix: new HarmonyMethod(typeof(StormSpells), nameof(UseCasterForWeatherRange))
                { priority = Priority.First });
        }

        private static void UseCasterForWeatherRange(CastSpell __instance, Spell __0, ref Stats __1)
        {
            var player = GameData.PlayerStats;
            // Native weather spells have zero range. Preserve the selected enemy for the separate perk targeting.
            if (player != null && __instance.MyChar == player.Myself && FusionGameplay.IsWeatherTierSpell(__0))
            {
                __1 = player;
                // The native check is strict: even zero distance fails against zero range.
                float selfDistance = Vector3.Distance(__instance.transform.position, player.transform.position);
                __0.SpellRange = Mathf.Max(__0.SpellRange, selfDistance + 1f);
            }
        }

        private static bool ResolveWeatherSpell(SpellVessel __instance)
        {
            var spell = vesselSpell.GetValue(__instance) as Spell;
            bool invoke = spell?.SpellName == InvokeName;
            if (!invoke && spell?.SpellName != DissipateName) return true;
            if (GameData.PlayerStats == null || !(vesselSource.GetValue(__instance) is CastSpell source)
                || source.MyChar != GameData.PlayerStats.Myself) return GameData.Atmos != null;

            // Unlike the native misc spell, this can resolve in a scene with no atmosphere component.
            try
            {
                UpdateSocialLog.LogAdd(new ChatLogLine("You " + spell.StatusEffectMessageOnPlayer,
                    ChatLogLine.LogType.SystemMessages, "lightblue"));
                Apply(invoke);
                if (invoke) FusionGameplay.BeginInvokedStorm(GameData.PlayerStats, spell);
                if (CoopInvites.Running && !CoopDifficulty.CheckZoneOwner())
                {
                    string scene = SceneManager.GetActiveScene().name;
                    foreach (var friend in CoopInvites.Friends())
                        if (friend.Zone == scene && !string.IsNullOrEmpty(friend.Name))
                            CoopTrade.SendZone(friend.Name, "STORM", scene, invoke ? 1 : 0);
                }
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Storm spell: " + exception.Message); }
            return false;
        }

        // A co-op joiner cast a storm spell here; only the zone owner's weather counts.
        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 3 || parts[1] != SceneManager.GetActiveScene().name || !CoopDifficulty.CheckZoneOwner()) return;
            bool invoke = parts[2] == "1";
            UpdateSocialLog.LogAdd(new ChatLogLine($"{from} {(invoke ? "calls down a storm" : "clears the skies")}.",
                ChatLogLine.LogType.SystemMessages, "lightblue"));
            Apply(invoke);
        }

        private static void Apply(bool invoke)
        {
            var atmos = GameData.Atmos;
            if (atmos == null) return;
            if (invoke)
            {
                atmos.SinceRain = -1f;
                atmos.WeightGoal = Mathf.Max(atmos.WeightGoal, StormWeight);
                atmos.CloudAmt = Mathf.Max(atmos.CloudAmt, .4f);
                var sun = atmosphereSun?.GetValue(atmos) as Light;
                if (sun && sun.enabled && atmos.Rain && GameData.ZoneAnnounceData
                    && !GameData.ZoneAnnounceData.NeverRain)
                {
                    atmos.ColorWeight = Mathf.Max(atmos.ColorWeight, .56f);
                    atmos.isRaining = true;
                    atmos.Rain.SetActive(true);
                }
                heldAtmosphere = atmos;
                holdUntil = Time.time + StormHold;
                return;
            }
            holdUntil = 0f;
            heldAtmosphere = null;
            atmos.WeightGoal = 0f;
            atmos.CloudAmt = .1f;
            if (!atmos.isRaining) return;
            atmos.isRaining = false;
            atmos.SinceRain = UnityEngine.Random.Range(5000, 12800);
            if (atmos.Rain) atmos.Rain.SetActive(false);
            if (atmos.Lightning) atmos.Lightning.SetActive(false);
            UpdateSocialLog.LogAdd(new ChatLogLine("The rain stops.", ChatLogLine.LogType.SystemMessages, ""));
        }

        // Keep an invoked storm from being trended away straight after the cast.
        internal static void Tick()
        {
            if (holdUntil <= Time.time) return;
            var atmos = GameData.Atmos;
            if (atmos == null || GameData.Zoning) return;
            if (atmos != heldAtmosphere) { holdUntil = 0f; heldAtmosphere = null; return; }
            if (CoopInvites.Running && !CoopDifficulty.CheckZoneOwner()) { holdUntil = 0f; return; }
            if (atmos.WeightGoal < StormWeight) atmos.WeightGoal = StormWeight;
        }
    }
}
