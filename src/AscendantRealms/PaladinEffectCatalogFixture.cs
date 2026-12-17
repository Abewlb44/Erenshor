#if PALADIN_FIXTURE
using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void WritePaladinEffectCatalog()
        {
            var effects = GameData.EffectDB.SpellEffects;
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "vanilla-effects.tsv");
            string Clip(AudioClip clip) => clip ? $"{clip.name} ({clip.length:0.00}s)" : "";
            string Effect(int index) => index >= 0 && index < effects.Count && effects[index]
                ? $"{index}:{effects[index].name}" : "";
            using (var output = new StreamWriter(path))
            {
                output.WriteLine("Index\tPrefab\tParticleEmitters\tRenderers\tAudio\tAnimation\tBehaviours");
                for (int i = 0; i < effects.Count; i++)
                {
                    var effect = effects[i];
                    if (!effect) continue;
                    output.WriteLine($"{i}\t{effect.name}\t{effect.GetComponentsInChildren<ParticleSystem>(true).Length}"
                        + $"\t{effect.GetComponentsInChildren<Renderer>(true).Length}\t"
                        + string.Join(", ", effect.GetComponentsInChildren<AudioSource>(true).Select(audio => Clip(audio.clip))) + "\t"
                        + string.Join(", ", effect.GetComponentsInChildren<Animator>(true).Where(anim => anim.runtimeAnimatorController)
                            .Select(anim => anim.runtimeAnimatorController.name)) + "\t"
                        + string.Join(", ", effect.GetComponentsInChildren<MonoBehaviour>(true).Where(behaviour => behaviour)
                            .Select(behaviour => behaviour.GetType().Name).Distinct()));
                }
                output.WriteLine("Spell\tID\tType\tCharge\tImpact\tCharge audio\tImpact audio");
                foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(spell => spell && !string.IsNullOrEmpty(spell.Id)
                    && char.IsDigit(spell.Id[0])).OrderBy(spell => spell.SpellName, StringComparer.Ordinal))
                    output.WriteLine($"{spell.SpellName}\t{spell.Id}\t{spell.Type}\t{Effect(spell.SpellChargeFXIndex)}"
                        + $"\t{Effect(spell.SpellResolveFXIndex)}\t{Clip(spell.ChargeSound)}\t{Clip(spell.CompleteSound)}");
                output.WriteLine("Enemy\tBoss XP\tAttacks");
                foreach (var actor in Resources.FindObjectsOfTypeAll<NPC>().Where(actor => actor && !actor.SimPlayer)
                    .GroupBy(actor => actor.NPCName).Select(group => group.First()).OrderBy(actor => actor.NPCName, StringComparer.Ordinal))
                    output.WriteLine($"{actor.NPCName}\t{actor.GetComponent<Character>()?.BossXp}\t"
                        + string.Join(", ", (actor.MyAttackSpells ?? new System.Collections.Generic.List<Spell>()).Where(spell => spell).Select(spell => spell.SpellName)));
            }
            File.AppendAllText(PaladinReadyOutput, $"Catalogued {effects.Count} vanilla effect slots in {path}." + Environment.NewLine);
        }
    }
}
#endif
