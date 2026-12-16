using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    internal static class DungeonRespawn
    {
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Respawn), nameof(Respawn.RespawnPlayer)),
                transpiler: new HarmonyMethod(typeof(DungeonRespawn), nameof(RouteRespawn)));

        private static IEnumerable<CodeInstruction> RouteRespawn(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var changeScene = AccessTools.DeclaredMethod(typeof(SceneChange), nameof(SceneChange.ChangeScene));
            int call = code.FindIndex(instruction => instruction.Calls(changeScene));
            if (call < 3 || code[call - 3].opcode != OpCodes.Ldloc_2
                || code.FindIndex(call + 1, instruction => instruction.Calls(changeScene)) >= 0)
                throw new InvalidOperationException("Could not locate Erenshor's respawn destination.");

            code[call].opcode = OpCodes.Call;
            code[call].operand = AccessTools.DeclaredMethod(typeof(DungeonRespawn), nameof(ChangeRespawnScene));
            // Vanilla positions the revived actor again after zoning starts. Use the same landing for both moves.
            code.Insert(call + 1, new CodeInstruction(OpCodes.Stloc_2));
            return code;
        }

        private static Vector3 ChangeRespawnScene(SceneChange changer, string zone, Vector3 landing, bool sun, float heading)
        {
            var scene = SceneManager.GetActiveScene();
            var player = GameData.PlayerStats?.Myself;
            if (player != null && !GameData.InCharSelect && IsDungeon(scene.name))
            {
                var exit = UnityEngine.Object.FindObjectsOfType<Zoneline>()
                    .Where(line => line.gameObject.scene == scene && line.isActiveAndEnabled && IsExterior(line.DestinationZone))
                    .OrderBy(line => (line.transform.position - player.transform.position).sqrMagnitude)
                    .FirstOrDefault();
                if (exit != null)
                {
                    zone = exit.DestinationZone;
                    landing = exit.LandingPosition;
                    sun = exit.UseSunInNewZone;
                    heading = exit.yRot;
                }
                else if (IsExterior(GameData.BindZone))
                {
                    zone = GameData.BindZone;
                    landing = GameData.BindLoc;
                    sun = GameData.SunInBindZone;
                }
                else
                {
                    zone = "Stowaway";
                    // This is the base game's initial safe bind for a new character.
                    landing = new Vector3(831.25f, 16.46f, 472.7f);
                    sun = true;
                }
            }
            changer.ChangeScene(zone, landing, sun, heading);
            return landing;
        }

        private static bool IsDungeon(string zone) => DungeonClear.IsDungeon(zone)
            || zone == "PlaneOfFernalla" || zone == "PlaneOfSoluna" || zone == "PlaneOfBrax" || zone == "PlaneOfVitheo";

        private static bool IsExterior(string zone) => (DungeonClear.IsOutdoor(zone) || zone == "Reliquary")
            && Application.CanStreamedLevelBeLoaded(zone);
    }
}
