using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace ErenshorCoop80Runtime
{
    public static class Compatibility
    {
        private static Type remotePlayer;

        public static void Install()
        {
            if (remotePlayer != null) return;
            remotePlayer = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ErenshorCoop.NetworkedPlayer"))
                .First(type => type != null);
            var harmony = new Harmony("mizuki.coop.erenshor08-compatibility");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(SimPlayer), "LoadAllSimData"),
                prefix: new HarmonyMethod(typeof(Compatibility), nameof(LoadLocalSimData)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPCAggroArea), "OnTriggerEnter"),
                prefix: new HarmonyMethod(typeof(Compatibility), nameof(CheckLocalAggroTrigger)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ModularParts), "UpdateSimPlayerVisuals"),
                transpiler: new HarmonyMethod(typeof(Compatibility), nameof(RemoveUnusedSimRosterRead)));
            SteamLobbyCommands.Install(harmony, remotePlayer.Assembly);
            TitleCoopMenu.Install(harmony, remotePlayer.Assembly);
            SimPlayerInitialization.Install(harmony);
        }

        public static GameObject InstantiateRemote(GameObject template, Vector3 position, Quaternion rotation)
        {
            bool originalState = template.activeSelf;
            try
            {
                template.SetActive(false);
                var proxy = UnityEngine.Object.Instantiate(template, position, rotation);
                var nav = proxy.GetComponent<NavMeshAgent>();
                if (nav != null) nav.enabled = false;
                var npc = proxy.GetComponent<NPC>();
                if (npc != null) npc.enabled = false;
                return proxy;
            }
            finally { template.SetActive(originalState); }
        }

        public static void CloseAscension(GameManager manager)
        {
            var window = (GameObject)AccessTools.Field(typeof(GameManager), "AscensionWindow").GetValue(manager);
            if (window != null && window.activeSelf) manager.OpenCloseAscensionWindow();
        }

        private static bool IsRemote(Component actor) => actor != null
            && actor.GetComponentInParent(remotePlayer) != null;

        private static bool LoadLocalSimData(SimPlayer __instance) => !IsRemote(__instance);

        private static bool CheckLocalAggroTrigger(NPCAggroArea __instance) =>
            !IsRemote(__instance.GetComponentInParent<Character>());

        private static IEnumerable<CodeInstruction> RemoveUnusedSimRosterRead(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int start = code.FindIndex(ins => ins.LoadsField(AccessTools.Field(typeof(GameData), "SimMngr")));
            var read = AccessTools.PropertyGetter(typeof(List<SimPlayerTracking>), "Item");
            if (start < 0 || start + 5 >= code.Count
                || !code[start + 3].LoadsField(AccessTools.Field(typeof(SimPlayer), "myIndex"))
                || !code[start + 4].Calls(read) || code[start + 5].opcode != OpCodes.Pop)
                throw new InvalidOperationException("The Erenshor 0.8 unused Sim visual lookup changed.");
            for (int index = start; index <= start + 5; index++)
            {
                code[index].opcode = OpCodes.Nop;
                code[index].operand = null;
            }
            return code;
        }
    }
}
