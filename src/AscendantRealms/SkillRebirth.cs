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
        internal const string RebirthScrollId = "ar_skill_rebirth_scroll";
        private Item rebirthScroll;
        private float nextSkillRebirthRecovery;

        internal static (Spell Spell, string Key, int Level, long Rebirths)[] RebirthSkills(Stats player)
        {
            var game = active;
            if (game?.GetLedger(player) == null || game.currentMastery == null)
                return Array.Empty<(Spell, string, int, long)>();
            return WithKeystones(player.Myself.MySpells).Concat(EquippedProcMasterySpells(player))
                .Concat(game.RebirthableSkillEntries(player))
                .Where(spell => spell != null && !spell.WornEffect && MasteryKey(spell) != null)
                .GroupBy(MasteryKey, StringComparer.Ordinal).Select(group => (Spell: group.First(), Key: group.Key,
                    Level: game.MasteryLevel(group.Key), Rebirths: game.currentMastery.SkillRebirths(group.Key)))
                .OrderByDescending(entry => entry.Level).ThenBy(entry => entry.Spell.SpellName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        internal static IEnumerable<string> SkillRebirthGains(Spell spell, Stats player)
        {
            var game = active;
            if (game?.GetLedger(player) == null || game.currentMastery == null) yield break;
            string key = MasteryKey(spell);
            if (IsPaladinSkillKey(key))
            {
                float run = game.currentMastery.RunPower(key) * (SpellMasteryBook.RebirthRetention / 100f);
                if (run > 0) yield return $"+{MasteryBonus(run, false, false):0.###} direct damage";
                yield break;
            }
            if (TryReaverMasteryKey(key, out var reaverArt))
            {
                float run = game.currentMastery.RunPower(key) * (SpellMasteryBook.RebirthRetention / 100f);
                if (run > 0)
                    foreach (string line in ReaverMasteryLines(reaverArt, run)) yield return line;
                yield break;
            }
            bool keystone = Decode(spell.Id, KeystonePrefix, out int branch, out int node);
            bool summon = IsMasterySummon(spell, keystone, branch, node);
            bool utility = keystone ? IsUtilityKeystone(branch, node) : IsUtilitySpell(spell);
            var (hit, dots, healing, hots) = MasteryEffects(spell, keystone, branch, node);
            bool bond = key == PackBondMasteryKey;
            bool mountain = keystone && IsMountainHeart(branch, node);
            bool fortress = keystone && IsLivingFortress(branch, node);
            bool rescue = keystone && IsRebirthRescue(branch, node);
            bool pact = key == BloodPactKey;
            bool spiritReturn = key == SpiritReturnMasteryKey;
            bool totem = key == TotemMasteryKey;
            const float retention = SpellMasteryBook.RebirthRetention / 100f;
            int power = bond || mountain || fortress || rescue || pact || spiritReturn || totem ? game.LinearSpellMastery(key).Current
                : utility ? game.currentMastery.UtilityRunPower(key) : game.currentMastery.RunPower(key);
            if (key == CosmicBalanceMasteryKey)
            {
                int mana = game.CosmicManaMastery().Current;
                if (mana > 0) yield return $"+{mana * retention:0.###} flat mana per cast, split across pulses";
            }
            if (!keystone && RestoresMana(spell) && power > 0) yield return $"+{MasteryBonus(power * retention, true, false):0.###} mana restored";
            if (rescue && power > 0) yield return $"+{power * retention:0.###} flat healing per rescue";
            if (pact && power > 0)
                yield return $"+{power * PactDamagePerMastery * retention:0.###} burst damage · +{power * PactHealPerMastery * retention:0.###} burst healing";
            if (spiritReturn && power > 0) yield return $"+{power * retention:0.###} flat healing on Spirit Return";
            if (totem && power > 0) yield return $"+{power * retention:0.###} flat healing per pulse";
            if (!rescue && !pact && !spiritReturn && !totem && power > 0)
                foreach (string line in MasteryGainLines(summon ? power : power * retention, hit, dots, healing, hots, utility, summon)) yield return line;
            if (summon)
                yield return $"+{SpellMasteryBook.CompanionStatRetention}% of original pet HP, armor, resistances, and mana if used";
            if (GainsMasteryWard(key) && (keystone ? IsDefensiveKeystone(branch, node) : IsDefensiveSpell(spell))
                && game.currentMastery.DefensiveRunShield(key) > 0)
                yield return $"+{game.currentMastery.DefensiveRunShield(key) * retention:0.##} HP overshield";
            int armor = game.currentMastery.ArmorRunBonus(key);
            if (armor > 0 && HasFlatArmorEffect(spell, keystone, branch, node))
                yield return $"+{armor * retention:0.##} AC per flat armor effect";
        }

        // Every native skill that deals damage (attack or ranged: Kick, Shield Bash, Stunning Strike, ...) can be rebirthed
        // like a spell. They show up in the Skill Rebirth list as stand-in spells whose Id is the skill's mastery key, so
        // the rest of the rebirth flow treats them the same way.
        private static bool RebirthableSkill(Skill skill) => skill != null && (string.Equals(skill.SkillName, "Kick", StringComparison.OrdinalIgnoreCase)
            || (skill.TypeOfSkill == Skill.SkillType.Attack || skill.TypeOfSkill == Skill.SkillType.Ranged)
                && (skill.SkillPower > 0 || skill.PercentDmg > 0f || skill.ScaleOffWeapon));
        private readonly Dictionary<string, Spell> skillRebirthEntries = new Dictionary<string, Spell>(StringComparer.Ordinal);

        private IEnumerable<Spell> RebirthableSkillEntries(Stats player)
        {
            foreach (var skill in KnownDamagingSkills(player))
            {
                string key = PaladinNativeSkillKey(skill);
                if (!skillRebirthEntries.TryGetValue(key, out var entry) || entry == null)
                {
                    entry = ScriptableObject.CreateInstance<Spell>();
                    entry.hideFlags = HideFlags.HideAndDontSave;
                    entry.Id = key;
                    entry.name = entry.SpellName = skill.SkillName;
                    entry.SpellIcon = skill.SkillIcon;
                    skillRebirthEntries[key] = entry;
                }
                yield return entry;
            }
        }

        internal static int RebirthScrollCount(Inventory inventory) =>
            RebirthScrollStacks(inventory).Sum(slot => slot.Quantity);

        private static IEnumerable<ItemIcon> RebirthScrollStacks(Inventory inventory) =>
            inventory?.StoredSlots.Where(slot => slot != null && slot.MyItem?.Id == RebirthScrollId && slot.Quantity > 0)
            ?? Enumerable.Empty<ItemIcon>();

        internal static string SkillRebirthPath(Stats player)
        {
            string path = FusionTestSession.StoragePath(player);
            return path == null ? null : path + ".skill-rebirth";
        }

        private static bool HasPendingSkillRebirth(Stats player) => File.Exists(SkillRebirthPath(player));

        internal static bool ReadyForSkillRebirth(Stats player) =>
            FusionTestSession.IsActive(player) && player.Myself.Alive && !GameData.InCombat && !GameData.Zoning
            && GameData.PlayerInv != null && GameData.GM != null
            && (GameData.ItemOnCursor?.MyItem == null || GameData.ItemOnCursor.MyItem == GameData.PlayerInv.Empty);

        internal bool RebirthSkill(Stats player, string key, long generation, out string message)
        {
            message = "Close combat and put down any item on your cursor.";
            if (!ReadyForSkillRebirth(player) || GetLedger(player) == null || currentMastery == null
                || currentMastery.CharacterResetPending || spellExperienceScrollPending) return false;
            if (!RebirthSkills(player).Any(entry => entry.Key == key && entry.Rebirths == generation))
            {
                message = "Select the skill again before rebirthing it.";
                return false;
            }
            try
            {
                string path = SkillRebirthPath(player);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    if (File.Exists(path))
                    {
                        message = "A scroll rebirth is already being completed.";
                        return false;
                    }
                    currentMastery.Flush();
                    if (currentMastery.SkillRebirths(key) != generation)
                    {
                        message = "This skill changed. Check its current mastery level.";
                        return false;
                    }
                    if (MasteryLevel(key) == SpellMasteryBook.MaxLevel)
                    {
                        if (!currentMastery.RebirthSkill(key, useScroll: false))
                        {
                            message = "This skill changed. Check its current mastery level.";
                            return false;
                        }
                        message = FinishSkillRebirth(player, key);
                        return true;
                    }
                    int count = RebirthScrollCount(GameData.PlayerInv);
                    if (count < 1)
                    {
                        message = "This skill needs a Rebirth Scroll before level 50.";
                        return false;
                    }
                    WriteSkillRebirthReceipt(path, key, generation, currentMastery.Resets, count);
                    message = CompleteSkillRebirthReceipt(player, path);
                    return !File.Exists(path);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException
                || exception is UnauthorizedAccessException || exception is OverflowException)
            {
                ReportMasteryFailure(exception);
                message = "The skill rebirth could not finish. A staged scroll rebirth will retry automatically.";
                return false;
            }
        }

        internal static void WriteSkillRebirthReceipt(string path, string key, long generation, long characterResets, int count) =>
            WriteProgressReceipt(path, FormattableString.Invariant($"{key}\t{generation}\t{characterResets}\t{count}"));

        private static void WriteProgressReceipt(string path, string receipt)
        {
            string temporary = path + ".pending";
            try
            {
                using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file))
                {
                    writer.WriteLine(receipt);
                    writer.Flush();
                    file.Flush(true);
                }
                AtomicSidecar.Replace(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private string CompleteSkillRebirthReceipt(Stats player, string path)
        {
            string[] fields = File.ReadAllText(path).TrimEnd('\r', '\n').Split('\t');
            if (fields.Length != 4 || !SpellMasteryBook.ValidId(fields[0])
                || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long generation)
                || !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long resets)
                || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int originalCount) || originalCount < 1)
                throw new InvalidDataException("Invalid skill rebirth receipt.");
            string key = fields[0];
            currentMastery.Flush();
            if (currentMastery.SkillRebirths(key) > generation)
            {
                File.Delete(path);
                return FinishSkillRebirth(player, key);
            }
            if (currentMastery.Resets != resets || currentMastery.SkillRebirths(key) != generation)
                throw new InvalidDataException("The saved character no longer matches the staged skill rebirth.");
            var inventory = GameData.PlayerInv;
            int count = RebirthScrollCount(inventory);
            if (count == originalCount)
            {
                var slot = RebirthScrollStacks(inventory).First();
                var item = slot.MyItem;
                int quantity = slot.Quantity;
                try
                {
                    if (quantity == 1) slot.MyItem = inventory.Empty;
                    slot.Quantity = Math.Max(1, quantity - 1);
                    slot.UpdateSlotImage();
                    GameData.GM.SaveGameData(false);
                }
                catch
                {
                    slot.MyItem = item;
                    slot.Quantity = quantity;
                    slot.UpdateSlotImage();
                    throw;
                }
            }
            else if (count != originalCount - 1)
                throw new InvalidDataException("The saved Rebirth Scroll quantity does not match the staged skill rebirth.");
            if (!currentMastery.RebirthSkill(key, useScroll: true))
                throw new IOException("The staged mastery change could not be saved.");
            File.Delete(path);
            return FinishSkillRebirth(player, key);
        }

        internal void ResumePendingSkillRebirth(Stats player)
        {
            if (Time.unscaledTime < nextSkillRebirthRecovery || currentMastery == null || currentMastery.CharacterResetPending) return;
            nextSkillRebirthRecovery = Time.unscaledTime + 2f;
            if (!ReadyForSkillRebirth(player)) return;
            string path = SkillRebirthPath(player);
            if (!File.Exists(path)) return;
            try
            {
                using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    if (File.Exists(path)) CompleteSkillRebirthReceipt(player, path);
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException
                || exception is UnauthorizedAccessException || exception is OverflowException)
            {
                ReportMasteryFailure(exception);
            }
        }

        private string FinishSkillRebirth(Stats player, string key)
        {
            RefreshSummonMastery(player);
            RefreshSpellbookMastery();
            string message = $"{MasterySpellName(key) ?? "Skill"} rebirthed to mastery level 1. Gains banked at this spell’s retention rates.";
            LogSpellProgress(message);
            return message;
        }

        // For the seal shop.
        internal static Item ShopRebirthScroll() => active?.SkillRebirthScroll();

        private Item SkillRebirthScroll()
        {
            if (rebirthScroll != null) return rebirthScroll;
            var item = ScriptableObject.CreateInstance<Item>();
            item.hideFlags = HideFlags.HideAndDontSave;
            item.name = item.ItemName = "Rebirth Scroll";
            item.Id = RebirthScrollId;
            item.ItemIcon = NativeScrollIcon();
            item.Classes = new List<Class>();
            item.Stackable = true;
            item.PlayerCannotSell = true;
            item.Lore = "Reset one learned skill below mastery level 50. Summons keep all flat mastery damage and gain 10% of their original defensive stats.";
            rebirthScroll = item;
            return item;
        }

        internal static int RebirthScrollDropDenominator(bool boss) => boss ? 180 : 360;

        internal static bool RebirthScrollDrops(bool boss, int tier, float roll) =>
            roll < HeroicRewards.BoostDropChance(1f / RebirthScrollDropDenominator(boss), tier);

        internal static void DropSkillRebirthScroll(Character defeated, LootTable loot, float roll)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game == null || !FusionTestSession.IsActive(player) || defeated.Master != null
                || !RebirthScrollDrops(defeated.BossXp > 1f, HeroicRewards.ActiveTier, roll)) return;
            if (loot.ActualDrops == null || loot.ActualDropsQual == null || loot.ActualDrops.Count != loot.ActualDropsQual.Count) return;
            var item = game.SkillRebirthScroll();
            if (GameData.LootWindow != null && loot.ActualDrops.Count >= GameData.LootWindow.LootSlots.Count)
            {
                if (GameData.PlayerInv?.AddItemToInv(item, 1) == true)
                {
                    LogSpellProgress("You found a Rebirth Scroll. It was added to your Spells bag.");
                    return;
                }
                loot.ActualDrops.Insert(0, item);
                loot.ActualDropsQual.Insert(0, 1);
                return;
            }
            AddLoot(loot, item);
        }
    }
}
