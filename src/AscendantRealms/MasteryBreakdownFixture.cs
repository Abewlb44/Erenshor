#if PALADIN_FIXTURE
using System;
using System.IO;
using System.Linq;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifyMasteryRebirthBreakdown(Stats player)
        {
            GetLedger(player);
            var original = currentMastery;
            var known = player.Myself.MySpells.KnownSpells;
            var catalog = SpellConstellations.CatalogForClass(player.CharacterClass);
            var cases = new[]
            {
                (Name: "Magic Bolt", Amount: 3, Label: "direct damage"),
                (Name: "Weak Poison", Amount: 1, Label: "damage/tick"),
                (Name: "Minor Healing", Amount: 2, Label: "direct healing"),
                (Name: "Minor Regeneration", Amount: 1, Label: "healing/tick"),
                (Name: "Summon Cursed Fawn", Amount: 1, Label: "direct damage")
            }.Select(entry => (Spell: catalog.First(spell => spell.SpellName == entry.Name), entry.Amount, entry.Label)).ToArray();
            var temporary = cases.Select(entry => entry.Spell).Where(spell => !known.Any(existing => MasteryKey(existing) == MasteryKey(spell))).ToArray();
            string path = PaladinFixtureOutput + ".mastery-breakdown-" + Guid.NewGuid().ToString("N");
            try
            {
                known.AddRange(temporary);
                currentMastery = new SpellMasteryBook(path);
                string bolt = MasteryKey(cases[0].Spell);
                currentMastery.AwardPrecise(bolt, currentMastery.ExperienceToNextLevel(bolt, 8));
                int levelNine = currentMastery.RunPower(bolt);
                currentMastery.AwardPrecise(bolt, currentMastery.ExperienceToNextLevel(bolt, 9));
                RequirePaladinTest(currentMastery.Progress(bolt).Level == 10 && currentMastery.RunPower(bolt) == levelNine + 2,
                    "The level-ten power milestone still grants double gains");
                RequirePaladinTest(MasterySection(cases[0].Spell, player).Lines.All(line => !line.StartsWith("Lv ", StringComparison.Ordinal))
                    && MasteryHoverLines(cases[0].Spell, player).All(line => !line.Contains("×")),
                    "The spellbook and hotbar no longer list mastery milestone levels");

                int scrolls = RebirthScrollCount(GameData.PlayerInv);
                foreach (var (spell, amount, label) in cases)
                {
                    string key = MasteryKey(spell);
                    bool pet = IsNativeSummon(spell);
                    float retention = pet ? 1f : .5f;
                    string Value(float points) => $"+{points * amount:0.###} {label}";
                    float banked = 0f;
                    foreach (int target in new[] { 50, 50, 13 })
                    {
                        currentMastery.AwardPrecise(key, currentMastery.ExperienceToNextLevel(key, target - 1));
                        int run = currentMastery.RunPower(key);
                        var split = MasteryBreakdown(spell, player);
                        RequirePaladinTest(split.Current.Contains(Value(run)) && split.Banked.Contains(Value(banked))
                            && SkillRebirthGains(spell, player).Contains(Value(run * retention)),
                            $"{spell.SpellName} level {target} displays {Value(run)} current, {Value(banked)} banked, and previews {Value(run * retention)}");
                        if (target == 50)
                            RequirePaladinTest(RebirthSkill(player, key, currentMastery.SkillRebirths(key), out string message), message);
                        else
                            RequirePaladinTest(currentMastery.RebirthSkill(key, useScroll: true), $"{spell.SpellName} accepted a partial-run bank");
                        banked += run * retention;
                        currentMastery = new SpellMasteryBook(path);
                        split = MasteryBreakdown(spell, player);
                        RequirePaladinTest(split.Current.Contains(Value(0)) && split.Banked.Contains(Value(banked))
                            && currentMastery.BankedPower(key) == banked && currentMastery.Progress(key).Level == 1,
                            $"{spell.SpellName} reloaded with {Value(0)} current and {Value(banked)} permanent");
                    }
                    var hover = MasteryHoverLines(spell, player).ToArray();
                    var book = MasterySection(spell, player).Lines;
                    RequirePaladinTest(hover.Any(line => line.StartsWith("Current mastery · " + Value(0), StringComparison.Ordinal))
                        && hover.Any(line => line.StartsWith("Permanent rebirths · " + Value(banked), StringComparison.Ordinal))
                        && book.Any(line => line.StartsWith("Permanent rebirths · " + Value(banked), StringComparison.Ordinal)),
                        $"{spell.SpellName} uses the split on the hotbar and in the spellbook");
                    if (pet)
                        RequirePaladinTest(currentMastery.SummonStatBonuses(key).Permanent == 30f
                            && MasteryBreakdown(spell, player).Banked.Contains("+30% of original pet stats"),
                            "Three summon rebirths kept 100% of each run's flat damage and +30% of original pet stats");
                }
                RequirePaladinTest(RebirthScrollCount(GameData.PlayerInv) == scrolls,
                    "The level-50 rebirths spent no scrolls; partial banking used the isolated ledger");
            }
            finally
            {
                currentMastery = original;
                foreach (var spell in temporary) known.Remove(spell);
                masteryCreditWindows.Clear();
                File.Delete(path);
                File.Delete(path + ".lock");
            }
        }
    }
}
#endif
