using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const float TotemRadius = 7f;
        private const int TotemPulses = 8;
        private const string TotemMasteryKey = "ability_0_18";
        private int ancientTotemGeneration;
        private GameObject[] ancientTotems = Array.Empty<GameObject>();
        private const float SeedDelay = 1f;
        private const float SeedStagger = .65f;
        private const int SeedRescueThreshold = 45;
        private static readonly string SeedMasteryKey = AbilityKey(11, 18);

        private static bool IsAncientTotem(int branch, int node) => (branch, node) == (0, 18);
        private static bool IsSeedRescue(int branch, int node) => (branch, node) == (11, 18);
        private static int TotemWardPercent(int rank) => Scale(24, FusionLedger.PowerPercent(rank));
        private static float TotemWardDuration(int rank) => 10f + BuffDurationBonus(rank);
        private static int TotemArmor() => DefensiveRankArmor(5, 24);
        private static int TotemCount(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : 1;
        private static int TotemRecipients(int rank) => rank >= 2 ? 2 : 1;
        private const int TotemOverhealRank = 6;
        private static float TotemHealingPercent(int rank, bool final = false)
        {
            float percent = 4f + (TotemCount(rank) - 1) + (rank >= TotemOverhealRank ? .8f : 0f);
            return final && rank >= 10 ? percent * 1.5f : percent;
        }

        private static int TotemPulseHealing(int maxHP, int rank, bool final = false) =>
            Math.Max(1, Mathf.RoundToInt(maxHP * TotemHealingPercent(rank, final) / 100f));

        private int TotemHealValue(int amount, Stats caster)
        {
            var (current, permanent) = LinearSpellMastery(TotemMasteryKey);
            return WorldrootGameplay.ScaleSpellHealing(amount, current + permanent, caster, fusionBonus: 0);
        }

        private static int SeedCount(int rank) => rank >= 8 ? 3 : rank >= 4 ? 2 : 1;
        private static float SeedRadius(int rank) => rank >= 2 ? 10f : 8f;
        private static int SeedWardPercent(int rank) => 26 + rank / 2;
        private static int SeedHealPercent(int rank) => rank >= 10 ? 50 : rank >= 6 ? 42 : 34;
        private static int SeedBaseHealing(int level, int maxHP, int rank) =>
            Pct(maxHP, SeedHealPercent(rank)) + 60 + 6 * Math.Max(1, level);
        private static float SeedWardDuration(int rank) => 10f + BuffDurationBonus(rank);

        private static string DescribeGroveProtection(int branch, int node, int rank)
        {
            if (IsAncientTotem(branch, node))
            {
                return $"Immediately ward the selected ally for {StrengthenBuff(TotemWardPercent(rank))}% of maximum health and grant +{ArmorBuffPreview(TotemArmor(), AbilityKey(0, 18))} AC for {ExtendBuff(TotemWardDuration(rank)):0.#}s."
                    + $" Spawn {TotemCount(rank)} healing {(TotemCount(rank) == 1 ? "totem" : "totems")} beside you for {TotemPulses}s."
                    + $" They share one healing stream per target, healing up to {TotemRecipients(rank)} {(TotemRecipients(rank) == 1 ? "ally" : "allies")}, including your pet, within {TotemRadius:0}m of a totem. The caster takes priority while injured."
                    + $" Each second restores {TotemHealingPercent(rank):0.##}% of each recipient’s maximum health plus 1 flat HP per earned mastery level, before healing modifiers."
                    + (rank >= TotemOverhealRank ? " Excess healing can ward an ally for up to another full health bar. Injured allies get priority." : "")
                    + (rank >= 10 ? $" The final pulse restores {TotemHealingPercent(rank, final: true):0.##}% plus the same flat mastery bonus." : "");
            }

            int count = SeedCount(rank);
            return $"Plant {count} {(count == 1 ? "seed" : "seeds")} at the selected ally's position. The first blooms after {SeedDelay:0}s and rescues the lowest-health ally below {SeedRescueThreshold}% within {SeedRadius(rank):0}m, including your companion."
                + $" The rescue heals for {SeedHealPercent(rank)}% of maximum health plus flat healing from caster level and spell mastery. It grants a {StrengthenBuff(SeedWardPercent(rank))}% maximum-health ward for {ExtendBuff(SeedWardDuration(rank)):0.#}s."
                + (count > 1 ? " Each later seed can rescue a different ally who meets the same threshold." : "");
        }

        private void CastAncientTotem(Stats player, Character ally, int rank)
        {
            var caster = player.Myself;
            Ward(ally, Pct(ally.MyStats.CurrentMaxHP, TotemWardPercent(rank)), TotemWardDuration(rank));
            FortifyRank(ally, 0, TotemWardDuration(rank), TotemArmor());
            ClearAncientTotems();
            int generation = ancientTotemGeneration;
            int count = TotemCount(rank);
            ReportSpellResult("Totem of the Ancient", $"raises {count} healing {(count == 1 ? "totem" : "totems")}.");
            var posts = new Vector3[count];
            ancientTotems = new GameObject[count];
            for (int i = 0; i < count; i++)
            {
                var radial = Quaternion.Euler(0f, i * 360f / count, 0f) * caster.transform.forward;
                posts[i] = caster.transform.position + radial * 1.35f;
                ancientTotems[i] = KeystoneVisuals.AncientHealingTotem(posts[i],
                    Quaternion.LookRotation(Vector3.ProjectOnPlane(-radial, Vector3.up)), TotemPulses + .15f);
            }
            for (int pulse = 0; pulse < TotemPulses; pulse++)
            {
                bool final = pulse == TotemPulses - 1;
                Schedule(player, pulse, () =>
                {
                    if (generation != ancientTotemGeneration || !caster.Alive) return;
                    var targets = Allies(caster).Distinct().Where(target => Friendly(target, caster) && TotemPulseEligible(target, rank))
                        .Select(target => (Target: target, Post: posts.OrderBy(post => (post - target.transform.position).sqrMagnitude).First()))
                        .Where(entry => (entry.Target.transform.position - entry.Post).sqrMagnitude <= TotemRadius * TotemRadius)
                        .OrderByDescending(entry => entry.Target == caster && InjuredForKeystone(entry.Target))
                        .ThenBy(entry => HealthFraction(entry.Target))
                        .Take(TotemRecipients(rank));
                    foreach (var target in targets.ToArray())
                    {
                        int amount = TotemPulseHealing(target.Target.MyStats.CurrentMaxHP, rank, final);
                        if (!RestoreTotemPulse(target.Target, amount, rank)) continue;
                        KeystoneVisuals.AncientTotemStream(target.Post + Vector3.up * 1.67f, target.Target.transform);
                    }
                });
            }
        }

        private int CurrentTotemWard(Character ally) =>
            barriers.TryGetValue(ally, out var ward) && ward.Expires > Time.time && ward.DefenseKey == TotemMasteryKey
                ? ward.Amount : 0;

        private bool TotemPulseEligible(Character ally, int rank) => InjuredForKeystone(ally)
            || rank >= TotemOverhealRank && ally != null && ally.Alive && ally.MyStats != null
                && ally.MyStats.CurrentMaxHP > CurrentTotemWard(ally);

        private bool RestoreTotemPulse(Character ally, int amount, int rank)
        {
            bool warded = false;
            void WardOverheal(int overflow)
            {
                int cap = ally.MyStats.CurrentMaxHP;
                int existing = Math.Min(cap, CurrentTotemWard(ally));
                int total = existing + Math.Min(cap - existing, overflow);
                if (total > existing)
                    warded = Ward(ally, total, ExtendBuff(TotemWardDuration(rank)), scaleBuff: false,
                        defenseKey: TotemMasteryKey);
            }
            bool healed = Heal(ally, amount, periodic: true, masteryKey: TotemMasteryKey,
                onOverheal: rank >= TotemOverhealRank ? (Action<int>)WardOverheal : null);
            return healed || warded;
        }

        private void ClearAncientTotems()
        {
            ancientTotemGeneration++;
            foreach (var post in ancientTotems)
                if (post != null)
                {
                    post.SetActive(false);
                    UnityEngine.Object.Destroy(post);
                }
            ancientTotems = Array.Empty<GameObject>();
        }

        private void PlantRescueSeed(Stats player, Character ally, int rank)
        {
            var caster = player.Myself;
            var center = ally.transform.position;
            var tint = KeystoneVisuals.ColorFor("Seed");
            int count = SeedCount(rank);
            float radius = SeedRadius(rank);
            var bloomed = new HashSet<Character>();
            for (int i = 0; i < count; i++)
            {
                float delay = SeedDelay + i * SeedStagger;
                var radial = Quaternion.Euler(0f, i * 360f / count, 0f) * caster.transform.forward;
                var site = count == 1 ? center : center + radial * 1.3f;
                KeystoneVisuals.SeedSprout(site, tint, delay);
                Schedule(player, delay, () =>
                {
                    if (!NearField(caster, center)) return;
                    KeystoneAreaEffect.Spawn(center, radius, 1.5f, KeystoneAreaEffect.Form.Seed, tint);
                    PlayKeystoneAccent(Technique.Seed, site);
                    var recipient = Allies(caster).Distinct().Where(target => Friendly(target, caster)
                        && !bloomed.Contains(target) && (target.transform.position - center).sqrMagnitude <= radius * radius
                        && target.MyStats.CurrentHP * 100L < target.MyStats.CurrentMaxHP * (long)SeedRescueThreshold)
                        .OrderBy(HealthFraction).FirstOrDefault();
                    if (recipient == null) return;
                    bloomed.Add(recipient);
                    var stats = recipient.MyStats;
                    int ward = Pct(stats.CurrentMaxHP, SeedWardPercent(rank));
                    Ward(recipient, ward, SeedWardDuration(rank));
                    if (Heal(recipient, SeedBaseHealing(player.Level, stats.CurrentMaxHP, rank), masteryKey: SeedMasteryKey))
                        KeystoneParticles.Emit(recipient.transform.position + Vector3.up * .35f, tint,
                            KeystoneParticles.Motion.Spores, 8, .75f, .8f);
                    KeystoneVisuals.RecipientBloom(recipient.transform);
                });
            }
        }
    }
}
