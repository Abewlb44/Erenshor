using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const string SpellExperienceScrollPrefix = "ar_spell_xp_scroll_";
        internal static readonly int[] SpellExperienceScrollAwards = { 50, 250, 500, 1000, 5000, 10000 };
        private static readonly float[] SpellExperienceScrollChances = { .04f, .02f, .008f, .003f, .0005f, .0001f };
        private readonly Item[] spellExperienceScrolls = new Item[SpellExperienceScrollAwards.Length];
        private bool spellExperienceScrollPending;
        private float nextSpellExperienceScrollRetry;

        internal static bool TrySpellExperienceScroll(string id, out int index)
        {
            index = id != null && id.Length == SpellExperienceScrollPrefix.Length + 1
                && id.StartsWith(SpellExperienceScrollPrefix, StringComparison.Ordinal) ? id[id.Length - 1] - '0' : -1;
            return index >= 0 && index < SpellExperienceScrollAwards.Length;
        }

        private Item SpellExperienceScroll(int index)
        {
            if (spellExperienceScrolls[index] != null) return spellExperienceScrolls[index];
            var scroll = ScriptableObject.CreateInstance<Item>();
            scroll.hideFlags = HideFlags.HideAndDontSave;
            int xp = SpellExperienceScrollAwards[index];
            scroll.name = scroll.ItemName = $"Spell XP Scroll: {xp:N0} XP";
            scroll.Id = SpellExperienceScrollPrefix + index;
            scroll.ItemIcon = NativeScrollIcon();
            scroll.Classes = new List<Class>();
            scroll.Stackable = true;
            scroll.PlayerCannotSell = true;
            scroll.Lore = $"In the Skill Rebirth tab, choose a learned spell and use this scroll to grant it {xp:N0} mastery XP, up to mastery level 50.";
            return spellExperienceScrolls[index] = scroll;
        }

        internal static int RollSpellExperienceScroll(int tier, float roll)
        {
            float cutoff = 0f;
            for (int i = SpellExperienceScrollChances.Length - 1; i >= 0; i--)
            {
                cutoff += HeroicRewards.BoostDropChance(SpellExperienceScrollChances[i], tier);
                if (roll < cutoff) return i;
            }
            return -1;
        }

        private void DropSpellExperienceScroll(LootTable loot, Inventory inventory, int slots, int tier, float roll)
        {
            int index = RollSpellExperienceScroll(tier, roll);
            if (index < 0 || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var scroll = SpellExperienceScroll(index);
            if (loot.ActualDrops.Count < slots) AddLoot(loot, scroll);
            else if (inventory?.AddItemToInv(scroll, 1) == true)
                LogSpellProgress($"{scroll.ItemName} was added to your Spells bag.");
        }

        private static IEnumerable<ItemIcon> SpellExperienceScrollStacks(int index) =>
            GameData.PlayerInv?.StoredSlots.Where(slot => slot != null && slot.Quantity > 0
                && TrySpellExperienceScroll(slot.MyItem?.Id, out int found) && index == found)
            ?? Enumerable.Empty<ItemIcon>();

        internal static int SpellExperienceScrollCount(int index) => SpellExperienceScrollStacks(index).Sum(slot => slot.Quantity);

        internal bool CanUseSpellExperienceScroll(Stats player, int level) =>
            level < SpellMasteryBook.MaxLevel && ReadyForSkillRebirth(player) && GetLedger(player) != null
            && currentMastery != null && !currentMastery.CharacterResetPending && !spellExperienceScrollPending;

        internal bool UseSpellExperienceScroll(Stats player, string key, int index, out string message)
        {
            message = "Choose a learned spell below mastery level 50 while out of combat.";
            if (index < 0 || index >= SpellExperienceScrollAwards.Length || !CanUseSpellExperienceScroll(player, MasteryLevel(key))
                || !RebirthSkills(player).Any(entry => entry.Key == key)) return false;
            try
            {
                var path = currentPath + ".spell-xp-scroll";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    if (File.Exists(path) || HasPendingSkillRebirth(player)) return false;
                    int count = SpellExperienceScrollCount(index);
                    if (count == 0) { message = "You do not have that scroll."; return false; }
                    currentMastery.Flush();
                    int before = currentMastery.ExperienceToNextLevel(key, SpellMasteryBook.MaxLevel - 1);
                    if (before <= 0) return false;
                    WriteProgressReceipt(path, FormattableString.Invariant($"{key}\t{index}\t{count}\t{before}"));
                    spellExperienceScrollPending = true;
                    message = CompleteSpellExperienceScroll(path);
                    return true;
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportMasteryFailure(exception);
                message = "The scroll could not finish. An interrupted use will retry automatically.";
                return false;
            }
        }

        private string CompleteSpellExperienceScroll(string path)
        {
            var fields = File.ReadAllText(path).TrimEnd('\r', '\n').Split('\t');
            if (fields.Length != 4 || !SpellMasteryBook.ValidId(fields[0])
                || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                || index < 0 || index >= SpellExperienceScrollAwards.Length
                || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1
                || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int before) || before < 1)
                throw new InvalidDataException("Invalid spell XP scroll receipt.");
            string key = fields[0];
            int award = Math.Min(before, SpellExperienceScrollAwards[index] * SpellMasteryBook.ExperiencePrecision);
            currentMastery.Flush();
            int remaining = currentMastery.ExperienceToNextLevel(key, SpellMasteryBook.MaxLevel - 1);
            if (remaining == before)
            {
                var stacks = SpellExperienceScrollStacks(index).ToArray();
                int currentCount = stacks.Sum(slot => slot.Quantity);
                if (currentCount == count) SaveStatScrollDebit(GameData.PlayerInv, stacks[0]);
                else if (currentCount != count - 1)
                    throw new InvalidDataException("The saved scroll count does not match the spell XP receipt.");
                if (currentMastery.AwardPrecise(key, award))
                {
                    masteryChimePending = true;
                    LogSpellProgress($"{MasterySpellName(key) ?? "Spell"} reached mastery level {MasteryLevel(key)}.");
                }
                currentMastery.Flush();
            }
            else if (remaining != before - award)
                throw new InvalidDataException("The saved spell XP does not match the scroll receipt.");
            File.Delete(path);
            spellExperienceScrollPending = false;
            changedSpellbookExperience.Add(key);
            string message = $"{MasterySpellName(key) ?? "Spell"} gained {award / (double)SpellMasteryBook.ExperiencePrecision:#,0.##} spell XP.";
            LogSpellProgress(message);
            return message;
        }

        private void ResumePendingSpellExperienceScroll(Stats player)
        {
            if (!spellExperienceScrollPending || Time.unscaledTime < nextSpellExperienceScrollRetry
                || currentMastery == null || !ReadyForSkillRebirth(player)) return;
            nextSpellExperienceScrollRetry = Time.unscaledTime + 2f;
            string path = currentPath + ".spell-xp-scroll";
            try
            {
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    if (File.Exists(path)) CompleteSpellExperienceScroll(path);
                    else spellExperienceScrollPending = false;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportMasteryFailure(exception);
            }
        }
    }
}
