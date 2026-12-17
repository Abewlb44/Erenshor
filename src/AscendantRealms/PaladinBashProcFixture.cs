#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static Action<Spell, Character, bool> observeSlashAndBashProc;

        private IEnumerable<object> VerifySlashAndBashProc(Stats player, Character enemy, ItemIcon offhand,
            Func<PaladinArt, Character, IEnumerable<object>> cast, Action<bool, string> check)
        {
            const PaladinArt art = PaladinArt.SlashAndBash;
            var original = offhand.MyItem;
            var shield = UnityEngine.Object.Instantiate(original);
            var proc = GameData.SpellDatabase.GetSpellByID("27767124");
            try
            {
                offhand.MyItem = shield;
                shield.WeaponProcChance = 0f;
                foreach (int rank in new[] { 0, 10 })
                {
                    if (rank == 10) PrepareManaTrialFusion(PaladinKey(art), PaladinArtName(art));
                    foreach (bool hasProc in new[] { false, true })
                    {
                        shield.WeaponProcOnHit = hasProc ? proc : null;
                        int activations = 0, hits = 0;
                        observeExpansionHit = (source, target) => { if (source == art && target == enemy) hits++; };
                        observeSlashAndBashProc = (spell, target, started) =>
                        {
                            check(spell == proc && target == enemy && started, "The shield’s exact proc entered native spell resolution.");
                            activations++;
                        };
                        bool bothLanded = false;
                        for (int attempt = 0; attempt < 12 && !bothLanded; attempt++)
                        {
                            activations = hits = 0;
                            enemy.MyStats.CurrentMaxHP = enemy.MyStats.CurrentHP = 100000;
                            foreach (var step in cast(art, enemy)) yield return step;
                            yield return new WaitForSecondsRealtime(.8f);
                            check(activations <= (hasProc ? 1 : 0), "The slash never added an extra shield proc.");
                            bothLanded = hits == 2;
                        }
                        check(bothLanded && activations == (hasProc ? 1 : 0),
                            $"Slash and Bash +{rank} landed both hits and {(hasProc ? "triggered a 0% shield proc once" : "added no proc with a plain shield")}.");
                    }
                }
                int fatalProcs = 0;
                observeSlashAndBashProc = (spell, target, started) =>
                { if (spell == proc && target == enemy && started) fatalProcs++; };
                int hitsBeforeBash = 0;
                observeExpansionHit = (source, target) =>
                { if (source == art && target == enemy && ++hitsBeforeBash == 1) enemy.MyStats.CurrentHP = 1; };
                for (int attempt = 0; attempt < 8 && enemy.Alive; attempt++)
                {
                    hitsBeforeBash = fatalProcs = 0;
                    enemy.MyStats.CurrentMaxHP = enemy.MyStats.CurrentHP = 100000;
                    foreach (var step in cast(art, enemy)) yield return step;
                    yield return new WaitForSecondsRealtime(.8f);
                }
                check(hitsBeforeBash > 0 && !enemy.Alive && fatalProcs == 1,
                    $"A killing bash still starts the equipped shield proc. Hits {hitsBeforeBash}, alive {enemy.Alive}, HP {enemy.MyStats.CurrentHP}, procs {fatalProcs}.");
            }
            finally
            {
                observeExpansionHit = null;
                observeSlashAndBashProc = null;
                offhand.MyItem = original;
                UnityEngine.Object.Destroy(shield);
            }
        }
    }
}
#endif
