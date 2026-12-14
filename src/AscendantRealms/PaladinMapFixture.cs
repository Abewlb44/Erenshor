#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static readonly FieldInfo PaladinFixtureAtlasStore = AccessTools.Field(typeof(WorldrootGameplay), "store");
        private static bool SkipPaladinMapFixtureSave() => false;

        private AtlasStore UsePaladinFixtureAtlas(string path)
        {
            _ = worldroot.CurrentAtlas;
            var old = (AtlasStore)PaladinFixtureAtlasStore.GetValue(worldroot);
            PaladinFixtureAtlasStore.SetValue(worldroot, new AtlasStore(path, paladin: true));
            return old;
        }

        private IEnumerable<object> CapturePaladinMap(Stats player)
        {
            var readOnly = new Harmony("ascendant.fixture.paladin-map");
            readOnly.Patch(AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(SkipPaladinMapFixtureSave))));
            var original = GetLedger(player);
            string scratch = PaladinReadyOutput + ".map-preview";
            var originalAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            var instance = AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var selection = AccessTools.DeclaredMethod(typeof(AscendantRealmsPlugin), "SelectPaladinMapNode");
            try
            {
                ledger = new FusionLedger(scratch);
                int points = PaladinPointsAvailable();
                RequirePaladinTest(UnlockPaladinStar(PaladinArt.Rampart) && PaladinPointsAvailable() == points - 1
                    && PaladinArtPointsRequired(PaladinArt.Rampart) == 9, "The map’s starter allocation still costs one point");
                RequirePaladinTest(UnlockPaladinArt(PaladinArt.Rampart) && PaladinPointsAvailable() == points - 10
                    && OwnPaladinArt(PaladinArt.Rampart) && OwnPaladinStar(PaladinArt.Rampart),
                    "The full branch still costs ten points and unlocks Last Rampart");
                RequirePaladinTest(UnlockPaladinStar(PaladinArt.Syzygy) && !OwnPaladinArt(PaladinArt.Syzygy),
                    "Twin Lights can be started independently");
                AscendantRealmsPlugin.OpenInventoryWorkspace(-1);
                yield return new WaitForSecondsRealtime(.8f);
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-constellation-overview.png");
                selection.Invoke(instance, new object[] { PaladinArt.Syzygy, false });
                yield return new WaitForSecondsRealtime(1.2f);
                yield return new WaitForEndOfFrame();
                SavePaladinAtlasFrame("paladin-constellation-draft.png");
            }
            finally
            {
                ledger = original;
                PaladinFixtureAtlasStore.SetValue(worldroot, originalAtlas);
                RefreshKeystoneBook();
                foreach (string suffix in new[] { "", ".lock", ".pending", ".atlas", ".atlas.lock", ".atlas.pending" }) File.Delete(scratch + suffix);
            }
        }

        private void SavePaladinAtlasFrame(string file)
        {
            var frame = ScreenCapture.CaptureScreenshotAsTexture();
            Texture2D crop = null;
            try
            {
                float scale = Mathf.Min(1f, (frame.width - 32f) / AtlasLayout.Width, (frame.height - 32f) / AtlasLayout.Height);
                int width = Mathf.FloorToInt(AtlasLayout.Width * scale), height = Mathf.FloorToInt(AtlasLayout.Height * scale);
                crop = new Texture2D(width, height, TextureFormat.RGBA32, false);
                crop.SetPixels(frame.GetPixels((frame.width - width) / 2, (frame.height - height) / 2, width, height));
                crop.Apply();
                File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(PaladinReadyOutput), file), crop.EncodeToPNG());
            }
            finally
            {
                if (crop != null) UnityEngine.Object.Destroy(crop);
                UnityEngine.Object.Destroy(frame);
            }
        }
    }
}
#endif
