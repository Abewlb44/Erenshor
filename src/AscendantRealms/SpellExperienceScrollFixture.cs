#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifySpellExperienceScrolls(Stats player)
        {
            foreach (int tier in new[] { 0, 10 })
            {
                int[] expectedCounts = { 4000, 2000, 800, 300, 50, 10 };
                int[] counts = new int[expectedCounts.Length];
                int statCount = 0;
                for (int i = 0; i < 100_000; i++)
                {
                    float roll = (i + .5f) / 100_000f;
                    int xpScroll = RollSpellExperienceScroll(tier, roll);
                    if (xpScroll >= 0) counts[xpScroll]++;
                    if (StatScrollDrops(tier, roll)) statCount++;
                }
                int scale = tier == 10 ? 2 : 1;
                RequirePaladinTest(counts.SequenceEqual(expectedCounts.Select(count => count * scale)),
                    $"All six scroll drop rates matched on Heroic Tier {tier}");
                RequirePaladinTest(statCount == 2240 * scale, $"Permanent stat scrolls matched {statCount / 1000f:0.00}% on Heroic Tier {tier}");
            }

            var previousBook = currentMastery;
            string scratch = PaladinFixtureOutput + ".xp-scroll-" + Guid.NewGuid().ToString("N");
            currentMastery = new SpellMasteryBook(scratch);
            try
            {
                var spell = RebirthSkills(player).First();
                var testObject = new GameObject("Spell XP Scroll corpse fixture");
                testObject.SetActive(false);
                var loot = testObject.AddComponent<LootTable>();
                loot.ActualDrops = new List<Item>();
                loot.ActualDropsQual = new List<int>();
                foreach (int tier in new[] { 0, 10 })
                {
                    // This roll used to produce a stat scroll and now sits above the halved cutoff.
                    float previouslySuccessfulRoll = tier == 10 ? .06f : .03f;
                    float safeRoll = tier == 10 ? .04f : .02f;
                    RequirePaladinTest(!TryDropStatScroll(loot, player.MyInv, 10, tier, previouslySuccessfulRoll)
                        && loot.ActualDrops.Count == 0 && TryDropStatScroll(loot, player.MyInv, 10, tier, safeRoll)
                        && loot.ActualDrops.Count == 1 && loot.ActualDropsQual.Count == 1
                        && TryStatScroll(loot.ActualDrops[0].Id, out _),
                        $"A corpse roll obeyed the halved stat scroll cutoff on Heroic Tier {tier}");
                    loot.ActualDrops.Clear();
                    loot.ActualDropsQual.Clear();
                }
                DropSpellExperienceScroll(loot, player.MyInv, 10, 0, .00005f);
                RequirePaladinTest(loot.ActualDrops.Count == 1 && loot.ActualDropsQual.Count == 1
                    && TrySpellExperienceScroll(loot.ActualDrops[0].Id, out int rareIndex) && rareIndex == 5,
                    "The lowest drop roll put a 10,000-XP scroll on the corpse");
                UnityEngine.Object.Destroy(testObject);
                const int precision = SpellMasteryBook.ExperiencePrecision;
                for (int i = 0; i < SpellExperienceScrollAwards.Length; i++)
                {
                    var item = SpellExperienceScroll(i);
                    RequirePaladinTest(GameData.ItemDB.GetItemByID(item.Id) == item, $"{item.ItemName} resolves from its saved item ID");
                    int scrolls = SpellExperienceScrollCount(i);
                    RequirePaladinTest(player.MyInv.AddItemToInv(item, 1) && SpellExperienceScrollCount(i) == scrolls + 1,
                        $"{item.ItemName} can be stored in inventory");
                    int before = currentMastery.ExperienceToNextLevel(spell.Key, 49);
                    bool used = UseSpellExperienceScroll(player, spell.Key, i, out string message);
                    RequirePaladinTest(used && SpellExperienceScrollCount(i) == scrolls
                        && currentMastery.ExperienceToNextLevel(spell.Key, 49) == before - SpellExperienceScrollAwards[i] * precision
                        && new SpellMasteryBook(scratch).ExperienceToNextLevel(spell.Key, 49)
                            == currentMastery.ExperienceToNextLevel(spell.Key, 49), message);
                }

                currentMastery.AwardPrecise(spell.Key, currentMastery.ExperienceToNextLevel(spell.Key, 49) - 25 * precision);
                currentMastery.Flush();
                RequirePaladinTest(player.MyInv.AddItemToInv(SpellExperienceScroll(0), 2), "Prepared progress-cap and interrupted-use checks");
                int count = SpellExperienceScrollCount(0);
                string path = currentPath + ".spell-xp-scroll";
                WriteProgressReceipt(path, FormattableString.Invariant($"{spell.Key}\t0\t{count}\t{25 * precision}"));
                spellExperienceScrollPending = true;
                SaveStatScrollDebit(player.MyInv, SpellExperienceScrollStacks(0).First());
                ResumePendingSpellExperienceScroll(player);
                RequirePaladinTest(!File.Exists(path) && currentMastery.Progress(spell.Key).Level == 50
                    && SpellExperienceScrollCount(0) == count - 1, "An interrupted scroll debit resumed once and capped the award at level 50");
                RequirePaladinTest(!UseSpellExperienceScroll(player, spell.Key, 0, out _)
                    && SpellExperienceScrollCount(0) == count - 1, "A max-level spell could not spend another scroll");
                SaveStatScrollDebit(player.MyInv, SpellExperienceScrollStacks(0).First());
            }
            finally { currentMastery = previousBook; }
        }
    }
}
#endif
