using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ErenshorCoop80Runtime
{
    internal static class SimPlayerInitialization
    {
        internal static void Install(Harmony harmony)
        {
            var start = AccessTools.DeclaredMethod(typeof(SimPlayerMngr), "CreateGenericSimPlayers");
            if (start == null) return;
            var iterator = (Attribute.GetCustomAttribute(start, typeof(IteratorStateMachineAttribute))
                as IteratorStateMachineAttribute)?.StateMachineType
                ?? typeof(SimPlayerMngr).GetNestedTypes(System.Reflection.BindingFlags.NonPublic)
                    .FirstOrDefault(type => type.Name.StartsWith("<CreateGenericSimPlayers>", StringComparison.Ordinal));
            if (iterator == null) return;
            var advance = AccessTools.DeclaredMethod(iterator, "MoveNext");
            if (advance != null)
                harmony.Patch(advance, transpiler: new HarmonyMethod(typeof(SimPlayerInitialization), nameof(GuardNotices)));
        }

        private static IEnumerable<CodeInstruction> GuardNotices(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var notices = new[] { "GuildMsg", "AuctionHouseMsg", "FinalizingMsg" }
                .Select(name => AccessTools.Field(typeof(SimPlayerMngr), name)).Where(field => field != null).ToArray();
            var setActive = AccessTools.DeclaredMethod(typeof(GameObject), nameof(GameObject.SetActive), new[] { typeof(bool) });
            var showIfPresent = AccessTools.DeclaredMethod(typeof(SimPlayerInitialization), nameof(ShowIfPresent));
            for (int i = 2; i < body.Count; i++)
            {
                if (!body[i].Calls(setActive) || !notices.Any(field => body[i - 2].LoadsField(field))) continue;
                body[i].opcode = OpCodes.Call;
                body[i].operand = showIfPresent;
            }
            return body;
        }

        private static void ShowIfPresent(GameObject notice, bool shown)
        {
            if (notice != null) notice.SetActive(shown);
        }
    }
}
