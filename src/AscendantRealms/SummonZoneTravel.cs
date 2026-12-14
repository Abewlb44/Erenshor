using System.Collections;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly AccessTools.FieldRef<NPC, IEnumerator> SummonNavigationRoutine =
            AccessTools.FieldRefAccess<NPC, IEnumerator>("navDo");
        private static readonly AccessTools.FieldRef<NPC, IEnumerator> SummonBehaviorRoutine =
            AccessTools.FieldRefAccess<NPC, IEnumerator>("behDo");
        private static readonly System.Func<NPC, float, IEnumerator> CreateSummonNavigation =
            AccessTools.MethodDelegate<System.Func<NPC, float, IEnumerator>>(AccessTools.DeclaredMethod(typeof(NPC), "NavUpdate"));
        private static readonly System.Func<NPC, float, IEnumerator> CreateSummonBehavior =
            AccessTools.MethodDelegate<System.Func<NPC, float, IEnumerator>>(AccessTools.DeclaredMethod(typeof(NPC), "BehaviorUpdate"));

        private GameObject summonTravelRoot;
        private Character summonTraveler;
        private Character travelingPrimary;
        private Character travelingBonus;
        private int summonTravelOrigin;
        private float summonTravelDeadline;

        private void InstallSummonZoneTravel()
        {
            foreach (string method in new[] { "ChangeScene", "ChangeSceneSafe" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(SceneChange), method),
                    prefix: PatchMethod(nameof(BeforeSummonZoneLoad)));
        }

        private static void BeforeSummonZoneLoad(string __0)
        {
            var game = active;
            var player = GameData.PlayerStats;
            var owner = player?.Myself;
            if (game == null || game.summonTravelRoot != null || owner == null || !owner.Alive
                || !FusionTestSession.IsActive(player) || string.IsNullOrEmpty(__0)
                || !Application.CanStreamedLevelBeLoaded(__0)) return;

            var primary = ActiveCompanion(owner);
            if (primary?.MyNPC.SummonedByPlayer != true) primary = null;
            var bonus = game.ActiveBonusSummon(owner);
            if (primary == null && bonus == null) return;

            game.summonTraveler = owner;
            game.travelingPrimary = primary;
            game.travelingBonus = bonus;
            game.summonTravelOrigin = SceneManager.GetActiveScene().handle;
            game.summonTravelDeadline = Time.unscaledTime + 15f;
            // Hold the existing actors so their ranks, health and active effects survive the scene unload.
            game.summonTravelRoot = new GameObject("Traveling Ascendant Realms summons");
            game.summonTravelRoot.SetActive(false);
            Object.DontDestroyOnLoad(game.summonTravelRoot);
            // Zone initialization clears the primary charm slot and detaches its current occupant.
            if (primary != null) owner.MyCharmedNPC = null;
            game.HoldTravelingSummon(primary);
            game.HoldTravelingSummon(bonus);
        }

        private void HoldTravelingSummon(Character pet)
        {
            if (pet == null) return;
            pet.MyNPC.CurrentAggroTarget = null;
            pet.MyNPC.AggroTable?.Clear();
            if (pet.MySpells?.isCasting() == true) pet.MySpells.InterruptCast();
            var agent = pet.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh) agent.ResetPath();
            pet.transform.SetParent(summonTravelRoot.transform, true);
        }

        private bool UpdateSummonZoneTravel(Stats player)
        {
            if (summonTravelRoot == null) return false;
            if (summonTraveler == null || !summonTraveler.Alive || GameData.InCharSelect
                || player != null && player.Myself != summonTraveler)
            {
                EndSummonZoneTravel();
                return false;
            }

            var scene = SceneManager.GetActiveScene();
            bool timedOut = Time.unscaledTime >= summonTravelDeadline;
            bool stillAtOrigin = scene.handle == summonTravelOrigin;
            if (player == null || !scene.isLoaded || (stillAtOrigin ? !timedOut : GameData.Zoning))
                return true;

            var owner = summonTraveler;
            var primarySpot = owner.transform.position - owner.transform.right * 1.25f;
            var bonusSpot = owner.transform.position + owner.transform.right * 1.25f;
            bool primaryGround = NavMesh.SamplePosition(primarySpot, out var first, 5f, NavMesh.AllAreas);
            bool bonusGround = NavMesh.SamplePosition(bonusSpot, out var second, 5f, NavMesh.AllAreas);
            if (!timedOut && (travelingPrimary != null && !primaryGround || travelingBonus != null && !bonusGround))
                return true;

            var primary = travelingPrimary;
            var bonus = travelingBonus;
            ReturnTravelingSummon(primary, owner, scene, primaryGround ? first.position : primarySpot);
            ReturnTravelingSummon(bonus, owner, scene, bonusGround ? second.position : bonusSpot);
            if (primary != null) owner.MyCharmedNPC = primary.MyNPC;
            if (bonus != null) SetBonusSummon(owner, bonus);
            EndSummonZoneTravel();
            return false;
        }

        private static void ReturnTravelingSummon(Character pet, Character owner, Scene scene, Vector3 position)
        {
            if (pet == null) return;
            pet.gameObject.SetActive(false);
            pet.transform.SetParent(null, true);
            SceneManager.MoveGameObjectToScene(pet.gameObject, scene);
            pet.transform.position = position;
            pet.Master = owner;
            pet.gameObject.SetActive(true);
            var agent = pet.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isActiveAndEnabled) agent.Warp(position);
            // Deactivating the travel container stops the routines normally started once by NPC.Start.
            var npc = pet.MyNPC;
            if (SummonNavigationRoutine(npc) != null)
                npc.StartCoroutine(SummonNavigationRoutine(npc) = CreateSummonNavigation(npc, .3f));
            if (SummonBehaviorRoutine(npc) != null)
                npc.StartCoroutine(SummonBehaviorRoutine(npc) = CreateSummonBehavior(npc, .1f));
        }

        private void EndSummonZoneTravel()
        {
            if (summonTravelRoot != null) Object.Destroy(summonTravelRoot);
            summonTravelRoot = null;
            summonTraveler = travelingPrimary = travelingBonus = null;
        }
    }
}
