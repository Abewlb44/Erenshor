using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The game builds its raids for a dozen players: a boss has the health of a hundred dungeon bosses, and its hits kill anyone
    // but a raid's own tank. Here a raid is the step after the Heroic dungeons for one well-equipped character. Its enemies keep
    // a share of their health and of their damage; companions raise both again. Other players are counted by CoopDifficulty.
    internal static class RaidScaling
    {
        internal enum Rank { Common, Boss, Last }
        private const float PerCompanion = .35f;

        // What is left of the game's own numbers for one player.
        internal static (float Health, float Damage) Shares(Rank rank) => rank switch
        {
            Rank.Last => (.02f, .015f),
            Rank.Boss => (.05f, .02f),
            _ => (.05f, .015f)
        };

        internal static float HealthShare(Rank rank, int companions) => Raised(Shares(rank).Health, companions);
        // Gear outgrows the lower tiers' hits less than those of the higher ones, so there they keep more.
        internal static float LowTier(int tier) => Mathf.Lerp(2.5f, 1f, (tier - 1) / 4f);
        internal static float DamageShare(Rank rank, int tier, int companions) => Raised(Shares(rank).Damage * LowTier(tier), companions);
        private static float Raised(float share, int companions) => Mathf.Min(1f, share * (1f + PerCompanion * Mathf.Max(0, companions)));

        internal static Rank RankOf(NPC npc)
        {
            string zone = npc.gameObject.scene.name;
            return !DungeonClear.Boss(npc, zone) ? Rank.Common : DungeonClear.BossName(npc) == RaidVows.LastBoss(zone) ? Rank.Last : Rank.Boss;
        }

        private sealed class Applied { internal float Share; }
        private static readonly ConditionalWeakTable<Stats, Applied> Known = new ConditionalWeakTable<Stats, Applied>();
        private static float nextCheck;

        // Everything that fights the player in a raid, what its scripts bring in included.
        internal static bool Enemy(Character character)
        {
            if (character == null || !DungeonClear.IsRaid(character.gameObject.scene.name)) return false;
            var npc = character.MyNPC != null ? character.MyNPC : character.GetComponent<NPC>();
            return npc != null && !npc.SimPlayer && !npc.SummonedByPlayer && !npc.MiningNode && !npc.TreasureChest && character.Master == null
                && character.MyFaction != Character.Faction.Player && character.MyFaction != Character.Faction.PC;
        }

        internal static int Companions()
        {
            int group = GameData.GroupMembers?.Count(member => member != null) ?? 0;
            if (!GameData.RaidActive) return group;
            return Math.Max(group, GameData.RaidManager?.Raiders?.Count(slot => slot != null && slot.AssignedAvatar != null && !(slot.AssignedAvatar == GameData.PlayerStats?.Myself)) ?? 0);
        }

        internal static float DamageFactor(Character attacker) => Enemy(attacker) ? DamageShare(RankOf(attacker.MyNPC != null ? attacker.MyNPC : attacker.GetComponent<NPC>()), HeroicRewards.ActiveTier, Companions()) : 1f;

        internal static void Install(Harmony harmony, Type provider)
        {
            var levels = provider?.Assembly.GetTypes().FirstOrDefault(type => type.Name == "Patch_Stats_LifecycleTuner");
            var update = levels == null ? null : AccessTools.DeclaredMethod(levels, "UpdateStatsDirectly");
            if (update == null) throw new InvalidOperationException("The Heroic engine's enemy health was not found.");
            harmony.Patch(update, postfix: new HarmonyMethod(typeof(RaidScaling), nameof(AfterTier)) { priority = Priority.Last });
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.BleedDamageMe)), prefix: new HarmonyMethod(typeof(RaidScaling), nameof(BeforeBleed)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ZenithNadirScript), "BalanceLife"), transpiler: new HarmonyMethod(typeof(RaidScaling), nameof(WidenBalance)));
        }

        private static void AfterTier(Stats __0) => Apply(__0, fresh: true);

        // The engine has just written the health of the tier, or the number of companions has changed.
        private static void Apply(Stats stats, bool fresh)
        {
            var character = stats == null ? null : stats.GetComponent<Character>();
            if (stats == null || stats.BaseHP <= 0 || !Enemy(character)) return;
            float share = HealthShare(RankOf(character.GetComponent<NPC>()), Companions());
            var known = Known.GetOrCreateValue(stats);
            if (known.Share > 0f && !fresh)
            {
                // Only the difference is made up, so that what a champion or a vow added stays.
                if (Mathf.Approximately(share, known.Share)) return;
                stats.BaseHP = Math.Max(1, (int)Math.Round(stats.BaseHP * (double)share / known.Share));
            }
            else stats.BaseHP = Math.Max(1, (int)Math.Round(stats.BaseHP * (double)share));
            known.Share = share;
            if (fresh) stats.CurrentMaxHP = stats.BaseHP; else stats.CalcStats();
            stats.CurrentHP = stats.CurrentMaxHP;
        }

        internal static void Tick()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 2f;
            var active = SceneManager.GetActiveScene();
            if (GameData.PlayerStats == null || GameData.Zoning || GameData.InCharSelect || !DungeonClear.IsRaid(active.name) || CoopInvites.Running && !CoopDifficulty.CheckZoneOwner()) return;
            foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>())
            {
                if (npc.gameObject.scene != active || npc.CurrentAggroTarget != null) continue;
                var character = npc.GetComponent<Character>();
                // A fight that has begun keeps the health it began with.
                if (character == null || !character.Alive || character.MyStats == null || character.MyStats.CurrentHP < character.MyStats.CurrentMaxHP) continue;
                Apply(character.MyStats, fresh: false);
            }
        }

        private static void BeforeBleed(ref int __0, Character __2)
        {
            if (__0 > 0 && DamageFactor(__2) is float factor && factor < 1f) __0 = Math.Max(1, Mathf.RoundToInt(__0 * factor));
        }

        // Zenith and Nadir share their life: once one has 100,000 less than the other, both return to the higher. A Heroic hit does
        // more than that, so alone they could never be beaten. The gap grows with their health: a quarter of it.
        internal static int BalanceGap(ZenithNadirScript fight) => Math.Max(100000, (fight.Zenith?.MyStats?.CurrentMaxHP ?? 0) / 4);

        private static IEnumerable<CodeInstruction> WidenBalance(IEnumerable<CodeInstruction> instructions)
        {
            int found = 0;
            foreach (var code in instructions)
            {
                if (!code.LoadsConstant(100000)) { yield return code; continue; }
                found++;
                yield return new CodeInstruction(OpCodes.Ldarg_0) { labels = code.labels, blocks = code.blocks };
                yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RaidScaling), nameof(BalanceGap)));
            }
            if (found != 1) throw new InvalidOperationException("Zenith and Nadir's shared life was not found.");
        }
    }
}
