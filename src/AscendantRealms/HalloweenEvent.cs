using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The Halloween dungeon of the starting area: the crypt in the graveyard of Stowaway's Step leads to Shivering Step and the
    // tomb under it. The game only opens it with a key it no longer hands out, so the crypt stands open here all year round, and
    // the pumpkins that show the way are lit.
    internal static class HalloweenEvent
    {
        internal const string Home = "Stowaway", Dungeon = "ShiveringStep";
        private static int told;

        internal static void Install() => SceneManager.sceneLoaded += (scene, _) => Open(scene);

        internal static Zoneline Portal(Scene scene) => Object.FindObjectsOfType<Zoneline>(true).FirstOrDefault(line => line.gameObject.scene == scene && line.DestinationZone == Dungeon);

        internal static Door Crypt(Scene scene)
        {
            var portal = Portal(scene);
            return portal == null ? null : Object.FindObjectsOfType<Door>(true).Where(door => door.gameObject.scene == scene && Vector3.Distance(door.transform.position, portal.transform.position) < 8f)
                .OrderBy(door => Vector3.Distance(door.transform.position, portal.transform.position)).FirstOrDefault();
        }

        private static void Open(Scene scene)
        {
            if (scene.name != Home) return;
            var portal = Portal(scene);
            var crypt = Crypt(scene);
            if (portal == null || crypt == null) { Debug.LogWarning("[AscendantRealms] The Halloween crypt was not found."); return; }
            crypt.RequiredKey = null;
            portal.gameObject.SetActive(true);
            if (portal.transform.parent == null) return;
            foreach (Transform decoration in portal.transform.parent)
                if (decoration.name.StartsWith("pumpkin", System.StringComparison.Ordinal)) decoration.gameObject.SetActive(true);
        }

        // Once a session, for whoever comes near it.
        internal static void Tick()
        {
            if (told == 2 || GameData.Zoning || GameData.InCharSelect || Time.frameCount % 60 != 0 || GameData.PlayerControl == null) return;
            var scene = SceneManager.GetActiveScene();
            if (scene.name != Home) { told = 0; return; }
            if (told == 0) { told = 1; return; }
            told = 2;
            UpdateSocialLog.LogAdd("Pumpkins burn along the road to the graveyard: its crypt stands open. Beyond it lies Shivering Step (enemies of level 19 to 24).", "orange");
        }
    }
}
