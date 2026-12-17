#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyPaladinSealReleases(Stats player, Character primary, Character nearby, Character ally,
            Func<PaladinArt, Character, IEnumerable<object>> cast, Action<bool, string> check)
        {
            var caster = player.Myself;
            var previousPet = caster.MyCharmedNPC;
            var nearbyPosition = nearby.transform.position;
            var agent = nearby.GetComponent<NavMeshAgent>();
            bool followsAgent = agent != null && agent.updatePosition;
            if (agent != null) agent.updatePosition = false;
            var nearbyHealth = (nearby.MyStats.CurrentMaxHP, nearby.MyStats.CurrentHP, nearby.MyStats.BaseMR);
            try
            {
                caster.MyCharmedNPC = ally.MyNPC;
                ally.transform.position = caster.transform.position + caster.transform.right;
                nearby.transform.position = primary.transform.position + caster.transform.right * 1.5f;
                Physics.SyncTransforms();
                nearby.MyNPC.ForceAggroOn(caster);
                nearby.MyStats.BaseMR = 0;
                check(EnemiesNear(caster, primary.transform.position, 5f).Take(3).Contains(nearby) && ActiveCompanion(caster) == ally,
                    "A second hostile target and the Paladin’s nearby companion are available.");
                var spells = new[] { PaladinArt.SealOfDawn, PaladinArt.SealOfTheWellspring, PaladinArt.HallowedChalice };
                foreach (int rank in new[] { 0, 10 })
                foreach (var seal in spells)
                {
                    if (rank == 10) PrepareManaTrialFusion(PaladinKey(seal), PaladinArtName(seal));
                    var hits = new HashSet<Character>();
                    observeExpansionHit = (art, enemy) => { if (art == seal) hits.Add(enemy); };
                    bool releaseWorked = false;
                    int selfHP = 0, allyHP = 0;
                    for (int attempt = 0; attempt < 10 && !releaseWorked; attempt++)
                    {
                        nearby.transform.position = primary.transform.position + caster.transform.right * 1.5f;
                        Physics.SyncTransforms();
                        hits.Clear();
                        ResetPaladinSeals();
                        ClearPaladinJudgment();
                        primary.MyStats.CurrentMaxHP = primary.MyStats.CurrentHP = 100000;
                        nearby.MyStats.CurrentMaxHP = nearby.MyStats.CurrentHP = 100000;
                        selfHP = player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                        allyHP = ally.MyStats.CurrentHP = Math.Max(1, ally.MyStats.CurrentMaxHP / 4);
                        foreach (var step in cast(seal, caster)) yield return step;
                        if (seal == PaladinArt.HallowedChalice)
                        {
                            selfHP = player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                            allyHP = ally.MyStats.CurrentHP = Math.Max(1, ally.MyStats.CurrentMaxHP / 4);
                        }
                        foreach (var step in cast(PaladinArt.MeasuredMercy, primary)) yield return step;
                        releaseWorked = !PaladinSealActive(caster) && (seal switch
                        {
                            PaladinArt.SealOfDawn => hits.Contains(primary),
                            PaladinArt.SealOfTheWellspring => hits.Contains(primary) && hits.Contains(nearby),
                            _ => player.CurrentHP > selfHP && ally.MyStats.CurrentHP > allyHP
                        });
                    }
                    check(releaseWorked, $"{PaladinArtName(seal)} +{rank} released. Still active {PaladinSealActive(caster)}, primary hit {hits.Contains(primary)}, nearby hit {hits.Contains(nearby)}, secondary eligible {EnemiesNear(caster, primary.transform.position, 5f).Contains(nearby)}.");
                    if (seal == PaladinArt.SealOfDawn)
                        check(hits.Count == 1, $"Dawn +{rank} damaged only the primary enemy.");
                    else if (seal == PaladinArt.SealOfTheWellspring)
                        check(hits.Count <= WellspringJudgmentTargets(rank), $"Wellspring +{rank} damaged both nearby enemies and respected its target cap.");
                    else
                        check(hits.Count == 0 && ChaliceJudgmentPercent(rank) == (rank == 0 ? 10 : 14),
                            $"Chalice +{rank} used {ChaliceJudgmentPercent(rank)}% recipient max HP and healed the Paladin and companion without damage.");
                }
            }
            finally
            {
                caster.MyCharmedNPC = previousPet;
                nearby.transform.position = nearbyPosition;
                if (agent != null) agent.updatePosition = followsAgent;
                (nearby.MyStats.CurrentMaxHP, nearby.MyStats.CurrentHP, nearby.MyStats.BaseMR) = nearbyHealth;
                observeExpansionHit = null;
            }
        }
    }
}
#endif
