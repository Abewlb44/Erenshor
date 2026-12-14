#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class BenchmarkScope : IDisposable
        {
            private readonly Action restore;
            internal BenchmarkScope(Action restore) { this.restore = restore; }
            public void Dispose() => restore();
        }

        internal static IDisposable KrakengardBenchmarkProfile(Stats player, HeroicProgression progression, int tier,
            string path, Action<string> log)
        {
            var game = active ?? throw new InvalidOperationException("The live spell mastery system is unavailable.");
            game.GetLedger(player);
            var originalMastery = game.currentMastery;
            var originalLedger = game.ledger;
            var storeField = AccessTools.Field(typeof(WorldrootGameplay), "store");
            var originalStore = storeField.GetValue(game.worldroot);
            var ranks = (Dictionary<string, int>)AccessTools.Field(progression.Provider, "PurchasedAARanks").GetValue(null);
            var previousRanks = ranks.ToArray();
            var known = player.Myself.MySpells.KnownSpells;
            var originalSpells = known.ToArray();
            var restore = new BenchmarkScope(() =>
            {
                game.currentMastery = originalMastery;
                game.ledger = originalLedger;
                storeField.SetValue(game.worldroot, originalStore);
                ranks.Clear();
                foreach (var rank in previousRanks) ranks.Add(rank.Key, rank.Value);
                known.Clear();
                known.AddRange(originalSpells);
                player.CalcStats();
            });
            try
            {
                int[] atlasPoints = { 68, 80, 96, 116, 138, 158, 184, 208, 232, 256 };
                int[] bankedRuns = { 0, 0, 0, 1, 2, 4, 7, 12, 20, 30 };
                int[] masteryLevels = { 20, 24, 28, 31, 35, 38, 40, 42, 44, 46 };
                float[] aaShare = { 0f, .05f, .1f, .2f, .32f, .46f, .60f, .74f, .87f, 1f };
                int points = atlasPoints[tier - 1], rebirths = bankedRuns[tier - 1], masteryLevel = masteryLevels[tier - 1];
                var atlas = new GrandAtlas();
                atlas.SetBudget(points);
                foreach (int branch in new[] { 19, 8, 4, 0, 6, 16, 5, 7 })
                    for (int node = 0; node < GrandAtlas.NodeCount; node++) atlas.BuyPath(branch, node);
                string scratch = path + ".matched." + tier;
                File.WriteAllText(scratch + ".atlas", "AscendantRealms atlas v4\nxp:" + (points - 68) * GrandAtlas.XpPerPoint + "\n"
                    + string.Concat(atlas.OrderedAllocations.Select(node => $"{node.Branch}:{node.Node}\n")));
                storeField.SetValue(game.worldroot, new AtlasStore(scratch + ".atlas"));

                var curve = (int[])AccessTools.Field(typeof(SpellMasteryBook), "Thresholds").GetValue(null);
                var probe = new SpellMasteryBook(scratch + ".probe");
                probe.AwardPrecise("benchmark", int.MaxValue);
                long bank = 10L * SpellMasteryBook.RebirthRetention * probe.RunPower("benchmark") * rebirths;
                int masteryXp = (curve[masteryLevel] - (rebirths > 0 ? curve[1] : 0)) * SpellMasteryBook.ExperiencePrecision;
                foreach (var spell in SpellConstellations.CatalogForClass(player.CharacterClass).Where(spell => spell != null
                    && spell.RequiredLevel <= player.Level
                    && spell.SpellName is "Theft of Life" or "Minor Protection" or "Minor Regeneration" or "Minor Healing"
                        or "Major Healing" or "Healing Light" or "Biting Vines" or "Summon Cursed Fawn"))
                    if (!known.Contains(spell)) known.Add(spell);
                var spellEntries = known.Where(spell => spell != null && !string.IsNullOrEmpty(MasteryKey(spell)))
                    .GroupBy(MasteryKey, StringComparer.Ordinal).Select(group =>
                    {
                        bool pet = IsNativeSummon(group.First());
                        long power = pet ? 1000L * probe.RunPower("benchmark") * rebirths : bank;
                        int originalRank = pet && rebirths > 0 ? 1 : 0;
                        int permanentStats = pet ? 5000 * rebirths : 0;
                        return FormattableString.Invariant($"{group.Key}\t{masteryXp}\t{power}\t{originalRank}\t0\t{rebirths}\t0\t{permanentStats}");
                    });
                var artNodes = new[] { (19, 18), (8, 18), (8, 19), (6, 19), (4, 18), (19, 19) };
                var artEntries = artNodes.Select(node => AbilityKey(node.Item1, node.Item2)).Select(key =>
                    FormattableString.Invariant($"{key}\t{masteryXp}\t{bank}\t0\t0\t{rebirths}\t0\t0"));
                File.WriteAllLines(scratch + ".spellxp", new[] { "AscendantRealms spell mastery v15", "0\t1\t0" }
                    .Concat(spellEntries).Concat(artEntries));
                game.currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                string rankPath = scratch + ".trial-fusion";
                if (File.Exists(rankPath)) File.Delete(rankPath);
                game.ledger = new FusionLedger(rankPath);
                int fusionRank = tier == 10 ? 10 : tier - 1;
                foreach (string key in known.Where(spell => spell != null).Select(SpellKey).Where(key => key != null)
                    .Concat(artNodes.Select(node => AbilityKey(node.Item1, node.Item2))).Distinct())
                {
                    if (fusionRank == 0) continue;
                    game.ledger.AddCopies(key, FusionLedger.CopyLimit(key));
                    for (int rank = 0; rank < fusionRank; rank++) game.ledger.Upgrade(key);
                }
                game.ClearPendingKeystoneCast();
                game.abilityCooldown.Clear();
                game.nextAbility = 0;

                var abilities = progression.Abilities(player, false).ToArray();
                ranks.Clear();
                foreach (var ability in abilities)
                {
                    var definition = ability.Definition.GetType();
                    var requirements = (AccessTools.Field(definition, "TierRequiredPerRank")?.GetValue(ability.Definition)
                        ?? AccessTools.Property(definition, "TierRequiredPerRank")?.GetValue(ability.Definition, null)) as int[];
                    int available = requirements == null ? 0 : requirements.TakeWhile(required => required <= tier).Count();
                    int planned = Math.Min(available, (int)Math.Round(ability.MaxRank * aaShare[tier - 1]));
                    if (planned > 0) ranks[ability.Name] = planned;
                }
                foreach (var ability in progression.Abilities(player, false))
                    if (!string.IsNullOrEmpty(ability.Prerequisite) && !ability.Qualified) ranks.Remove(ability.Name);
                player.CalcStats();
                log($"PROFILE entering T{tier} · Lv {player.Level} · {game.worldroot.CurrentAtlas.Spent}/{points} Atlas points · {ranks.Values.Sum()} passive AA ranks · mastery Lv {masteryLevel} · {rebirths} full skill rebirths · fusion +{fusionRank}");
                return restore;
            }
            catch
            {
                restore.Dispose();
                throw;
            }
        }

        internal static bool KrakengardCast(int branch, int node) => active != null && active.CastAbility(branch, node);
    }
}
#endif
