#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> ProbeNativeMeter()
        {
            yield return new WaitForSecondsRealtime(3f);
            foreach (var graphic in Resources.FindObjectsOfTypeAll<TMP_Text>().Where(item => item && item.gameObject.scene.IsValid()
                && new[] { "Player DPS", "Target DPS", "Max Hit", "Avg Hit", "Min Hit" }
                    .Any(label => (item.text ?? "").IndexOf(label, StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                string path = graphic.name;
                for (Transform parent = graphic.transform.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
                PaladinLog($"DPS_UI enabled={graphic.enabled} active={graphic.gameObject.activeInHierarchy} id={graphic.GetInstanceID()} {path} | {graphic.text.Replace('\n',' ')}");
            }
            foreach (var type in new[] { typeof(PlayerCombat), typeof(PlayerControl), typeof(ShowTargetEffects) })
            foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(field => field.Name.Contains("DPS")))
                foreach (var owner in UnityEngine.Object.FindObjectsOfType(type))
                    PaladinLog($"DPS_FIELD {type.Name}.{field.Name} {field.FieldType} | {owner.name} | {field.GetValue(owner)}");
            var beam = GameData.GM.SpecialLootBeam;
            PaladinLog($"NATIVE_BEAM {beam?.name} particles={beam?.GetComponentsInChildren<ParticleSystem>(true).Length} renderers={beam?.GetComponentsInChildren<Renderer>(true).Length}");
            foreach (var renderer in beam.GetComponentsInChildren<Renderer>(true))
                PaladinLog($"BEAM_RENDERER {renderer.name} {renderer.sharedMaterial?.name} {renderer.sharedMaterial?.shader?.name}");
        }
    }
}
#endif
