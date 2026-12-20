using System;
using System.Reflection;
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
        private static FieldInfo vesselSpell, vesselSource;
        private static readonly FieldInfo sunField = AccessTools.Field(typeof(AtmosphereColors), "Sun");
        private static readonly FieldInfo colorWeightField = AccessTools.Field(typeof(AtmosphereColors), "ColorWeight");
        private static float holdUntil;

        internal static void Install(Harmony harmony)
        {
            vesselSpell = AccessTools.Field(typeof(SpellVessel), "spell");
            vesselSource = AccessTools.Field(typeof(SpellVessel), "SpellSource");
            var misc = AccessTools.DeclaredMethod(typeof(SpellVessel), "DoMiscSpells");
            if (misc == null || vesselSpell == null || vesselSource == null)
                throw new MissingMemberException("SpellVessel storm spell members were not found.");
            harmony.Patch(misc, postfix: new HarmonyMethod(typeof(StormSpells), nameof(AfterMiscSpell)));
        }

        private static void AfterMiscSpell(SpellVessel __instance)
        {
            try
            {
                var spell = vesselSpell.GetValue(__instance) as Spell;
                bool invoke = spell?.SpellName == InvokeName;
                if (!invoke && spell?.SpellName != DissipateName) return;
                var player = GameData.PlayerStats;
                if (player == null || !(vesselSource.GetValue(__instance) is CastSpell source) || source.MyChar != player.Myself) return;
                Apply(invoke, announce: true);
                if (invoke) FusionGameplay.BeginInvokedStorm(player, spell);
                if (!CoopInvites.Running || CoopDifficulty.CheckZoneOwner()) return;
                string scene = SceneManager.GetActiveScene().name;
                foreach (var friend in CoopInvites.Friends())
                    if (friend.Zone == scene && !string.IsNullOrEmpty(friend.Name))
                        CoopTrade.SendZone(friend.Name, "STORM", scene, invoke ? 1 : 0);
            }
            catch (Exception exception) { Debug.LogWarning("[AscendantRealms] Storm spell: " + exception.Message); }
        }

        // A co-op joiner cast a storm spell here; only the zone owner's weather counts.
        internal static void Receive(string from, string[] parts)
        {
            if (parts.Length < 3 || parts[1] != SceneManager.GetActiveScene().name || !CoopDifficulty.CheckZoneOwner()) return;
            bool invoke = parts[2] == "1";
            UpdateSocialLog.LogAdd(new ChatLogLine($"{from} {(invoke ? "calls down a storm" : "clears the skies")}.",
                ChatLogLine.LogType.SystemMessages, "lightblue"));
            Apply(invoke, announce: false);
        }

        // Vanilla only starts rain once the sky colour has drifted past a threshold toward WeightGoal, which takes
        // minutes; the storm now starts at once by moving the colour too and switching the rain on, as vanilla does.
        private static void Apply(bool invoke, bool announce)
        {
            var atmos = GameData.Atmos;
            if (atmos == null) return;
            if (invoke)
            {
                atmos.SinceRain = -1f;
                atmos.WeightGoal = Mathf.Max(atmos.WeightGoal, StormWeight);
                atmos.CloudAmt = Mathf.Max(atmos.CloudAmt, .4f);
                holdUntil = Time.time + StormHold;
                bool openSky = sunField?.GetValue(atmos) is Light sun && sun && sun.enabled
                    && !(GameData.ZoneAnnounceData != null && GameData.ZoneAnnounceData.NeverRain);
                if (!openSky)
                {
                    if (announce) UpdateSocialLog.LogAdd(new ChatLogLine("There is no open sky here for rain, but the storm's lightning still strikes.",
                        ChatLogLine.LogType.SystemMessages, "lightblue"));
                    return;
                }
                if (colorWeightField?.GetValue(atmos) is float weight && weight < StormWeight) colorWeightField.SetValue(atmos, StormWeight);
                if (!atmos.isRaining)
                {
                    atmos.isRaining = true;
                    UpdateSocialLog.LogAdd(new ChatLogLine("It begins to rain.", ChatLogLine.LogType.SystemMessages, ""));
                }
                return;
            }
            holdUntil = 0f;
            atmos.WeightGoal = 0f;
            atmos.CloudAmt = .1f;
            if (colorWeightField?.GetValue(atmos) is float current && current > .2f) colorWeightField.SetValue(atmos, .2f);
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
            if (CoopInvites.Running && !CoopDifficulty.CheckZoneOwner()) { holdUntil = 0f; return; }
            if (atmos.WeightGoal < StormWeight) atmos.WeightGoal = StormWeight;
        }
    }
}
