using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AscendantRealms
{
    internal sealed class SpellMasteryBook
    {
        internal const int MaxLevel = 50;
        internal const int ExperiencePerEvent = 5;
        internal const int ExperiencePrecision = 1000;
        private const int LegacyPrecision = 100;
        private const int BankPrecision = 1000;
        internal const int RebirthRetention = 50;
        internal const int CompanionStatRetention = 10;
        private const string Header = "AscendantRealms spell mastery v15";
        private const string LinearBankHeader = "AscendantRealms spell mastery v14";
        private const string ArmorBankHeader = "AscendantRealms spell mastery v13";
        private const string SkillRebirthHeader = "AscendantRealms spell mastery v12";
        private const string SummonBankHeader = "AscendantRealms spell mastery v11";
        private const string CharacterResetHeader = "AscendantRealms spell mastery v10";
        private const string SpellResetHeader = "AscendantRealms spell mastery v9";
        private const string PreciseExperienceHeader = "AscendantRealms spell mastery v8";
        private const string WholeExperienceHeader = "AscendantRealms spell mastery v7";
        private const string UnrankedHeader = "AscendantRealms spell mastery v6";
        private const string LateExponentialHeader = "AscendantRealms spell mastery v5";
        private const string PreviousHeader = "AscendantRealms spell mastery v4";
        private const string EarlyExponentialHeader = "AscendantRealms spell mastery v3";
        private const string CharacterCurveHeader = "AscendantRealms spell mastery v2";
        private const string OriginalHeader = "AscendantRealms spell mastery v1";
        private static readonly int[] LateExponentialThresholds = BuildExponentialThresholds(1.16, 3, 2, 1.24);
        private static readonly int[] PreviousEndgameThresholds = BuildPreviousEndgameThresholds();
        private static readonly int[] Thresholds = BuildCurrentThresholds();
        private static readonly int[] PreviousThresholds = BuildExponentialThresholds(1.16, 2, 1, 1.16);
        private static readonly int[] EarlyExponentialThresholds = BuildExponentialThresholds(1.14, 2, 0, 1.14);
        private static readonly int[] CharacterCurveThresholds = BuildCharacterThresholds(3);
        private static readonly int[] OriginalThresholds = BuildCharacterThresholds(2);

        private readonly string path;
        private static readonly (int Level, int Multiplier)[] milestones =
            { (10, 2), (15, 2), (20, 3), (25, 3), (30, 4), (35, 4), (40, 5), (45, 5), (50, 6) };
        private static readonly (int Level, int Multiplier)[] utilityMilestones =
            { (20, 3), (25, 3), (30, 4), (40, 5), (45, 5), (50, 5) };
        internal static IReadOnlyList<(int Level, int Multiplier)> Milestones => milestones;
        internal static IReadOnlyList<(int Level, int Multiplier)> UtilityMilestones => utilityMilestones;
        private Dictionary<string, (int Experience, long Banked, long OriginalSummonRankCode, long Utility, long SkillRebirths, long Armor, long Linear)> earned;
        private readonly Dictionary<string, int> pending = new Dictionary<string, int>(StringComparer.Ordinal);
        internal long Resets { get; private set; }
        internal bool ReachedResetLevel { get; private set; }
        internal bool CharacterResetPending { get; private set; }
        private enum Operation { Save, Unlock, StartReset, FinishReset, ResetSkill }

        internal SpellMasteryBook(string path)
        {
            this.path = path;
            (earned, Resets, ReachedResetLevel, CharacterResetPending) = Read();
        }

        private static int[] BuildCurrentThresholds()
        {
            const int endgameStart = 40;
            var thresholds = (int[])PreviousEndgameThresholds.Clone();
            int cost = thresholds[endgameStart] - thresholds[endgameStart - 1];
            for (int level = endgameStart; level < MaxLevel; level++)
            {
                cost = (int)Math.Ceiling(cost * 1.05d / ExperiencePerEvent) * ExperiencePerEvent;
                thresholds[level + 1] = thresholds[level] + cost;
            }
            return thresholds;
        }

        private static int[] BuildPreviousEndgameThresholds()
        {
            var thresholds = new int[MaxLevel + 1];
            thresholds[1] = 4 * ExperiencePerEvent;
            for (int level = 1; level < MaxLevel; level++)
            {
                int previousHits = (LateExponentialThresholds[level] - LateExponentialThresholds[level - 1]) / ExperiencePerEvent;
                double taper = Math.Min(1d, Math.Max(0d, (level - 34) / 7d));
                double multiplier = 1.55d - .47d * taper;
                thresholds[level + 1] = thresholds[level] + (int)Math.Ceiling(previousHits * multiplier) * ExperiencePerEvent;
            }
            return thresholds;
        }

        private static int[] BuildExponentialThresholds(double growth, int startingHits, int minimumStep, double lateGrowth)
        {
            const int lateLevel = 35;
            var thresholds = new int[MaxLevel];
            int previous = 0;
            for (int level = 1; level < MaxLevel; level++)
            {
                int earlySteps = Math.Min(level - 1, lateLevel - 2);
                int lateSteps = level - 1 - earlySteps;
                int events = (int)Math.Ceiling(startingHits * Math.Pow(growth, earlySteps) * Math.Pow(lateGrowth, lateSteps));
                events = Math.Max(previous + minimumStep, events);
                thresholds[level] = thresholds[level - 1] + events * ExperiencePerEvent;
                previous = events;
            }
            return thresholds;
        }

        private static int[] BuildCharacterThresholds(int fifthsOfCharacterXp)
        {
            var thresholds = new int[MaxLevel];
            for (int level = 1; level < MaxLevel; level++)
            {
                int baseXp = 20 * level * level;
                int factor = level < 10 ? 10 : level < 20 ? 13 : level < 30 ? 16 : 20;
                thresholds[level] = thresholds[level - 1] + baseXp * factor * fifthsOfCharacterXp / 50;
            }
            return thresholds;
        }

        internal static (int Level, int Progress, int Next) ProgressAt(int xp) => ProgressAt(xp, Thresholds, 0);

        private static (int Level, int Progress, int Next) ProgressAt(int xp, int[] thresholds, int firstLevel)
        {
            int last = thresholds.Length - 1;
            xp = Math.Max(0, Math.Min(xp, thresholds[last]));
            int index = Array.BinarySearch(thresholds, xp);
            if (index < 0) index = ~index - 1;
            return index == last ? (MaxLevel, 0, 0)
                : (index + firstLevel, xp - thresholds[index], thresholds[index + 1] - thresholds[index]);
        }

        private static int StartExperience(long resets, long skillRebirths = 0) =>
            resets == 0 && skillRebirths == 0 ? 0 : Thresholds[1] * ExperiencePrecision;

        internal long SkillRebirths(string key) => key != null && earned.TryGetValue(key, out var saved) ? saved.SkillRebirths : 0;

        private bool StartsAtLevelOne(string key) => Resets != 0 || SkillRebirths(key) != 0;

        internal (int Level, int Progress, int Next) Progress(string key) =>
            ProgressAt((StartExperience(Resets, SkillRebirths(key)) + Experience(key)) / ExperiencePrecision);

        internal int ExperienceToNextLevel(string key, int level) =>
            Thresholds[level + 1] * ExperiencePrecision - StartExperience(Resets, SkillRebirths(key)) - Experience(key);

        private int Experience(string key) => key == null ? 0
            : (earned.TryGetValue(key, out var saved) ? saved.Experience : 0)
                + (pending.TryGetValue(key, out var sum) ? sum : 0);

        internal float BankedPower(string key) => key != null && earned.TryGetValue(key, out var saved)
            ? saved.Banked / (float)BankPrecision : 0f;

        internal float BankedUtilityPower(string key) => key != null && earned.TryGetValue(key, out var saved)
            ? saved.Utility / (float)BankPrecision : 0f;

        internal (float Current, float Permanent) SummonStatBonuses(string key) =>
            (2f * EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key)), 2f * BankedLinearPower(key));

        internal (int Rank, bool NodeOwned)? OriginalSummonRank(string key)
        {
            if (key == null || !earned.TryGetValue(key, out var saved) || saved.OriginalSummonRankCode == 0) return null;
            int encoded = (int)saved.OriginalSummonRankCode - 1;
            return (encoded % 11, encoded >= 11);
        }

        private float BankedLinearPower(string key) => key != null && earned.TryGetValue(key, out var saved)
            ? saved.Linear / (float)BankPrecision : 0f;

        internal float EquipmentEffectPower(string key) =>
            EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key)) + BankedLinearPower(key);

        internal int RunPower(string key) => LevelPower(EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key)), milestones);
        internal int UtilityRunPower(string key) => LevelPower(EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key)), utilityMilestones);
        internal int DefensiveRunShield(string key) => 5 * EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key));
        internal float DefensiveBankedShield(string key) => 5f * BankedLinearPower(key);

        internal (int Current, float Permanent) CosmicManaBonuses()
        {
            const string key = FusionGameplay.CosmicBalanceMasteryKey;
            int current = CosmicManaLevels(Progress(key).Level, StartsAtLevelOne(key));
            return (current, BankedLinearPower(key));
        }

        private static int CosmicManaLevels(int level, bool startsAtLevelOne) => Math.Max(0, level - (startsAtLevelOne ? 1 : 0));

        internal int ArmorRunBonus(string key) => ArmorAtLevel(key, EarnedRunLevel(Progress(key).Level, StartsAtLevelOne(key)));
        internal float ArmorBankedBonus(string key) => key != null && earned.TryGetValue(key, out var saved)
            ? saved.Armor / (float)BankPrecision : 0f;
        private static int ArmorAtLevel(string key, int level) => key == FusionGameplay.VeilMasteryKey ? level : level / 10 * 10;

        private static int EarnedRunLevel(int level, bool startsAtLevelOne) => level == 1 && startsAtLevelOne ? 0 : level;

        private static int LevelPower(int level, (int Level, int Multiplier)[] milestonesForSpell)
        {
            int power = level;
            foreach (var milestone in milestonesForSpell)
            {
                if (level < milestone.Level) break;
                power += milestone.Multiplier - 1;
            }
            return power;
        }

        internal bool Award(string key, int amount) =>
            AwardPrecise(key, (int)Math.Min(int.MaxValue, Math.Max(0L, (long)amount * ExperiencePrecision)));

        internal bool AwardPrecise(string key, int amount)
        {
            if (key == null || amount <= 0 || !ValidId(key)) return false;
            int before = StartExperience(Resets, SkillRebirths(key)) + Experience(key);
            int gained = Math.Min(Thresholds[MaxLevel] * ExperiencePrecision - before, amount);
            if (gained <= 0) return false;
            pending.TryGetValue(key, out var previous);
            pending[key] = previous + gained;
            return before + gained >= Thresholds[ProgressAt(before / ExperiencePrecision).Level + 1] * ExperiencePrecision;
        }

        internal void Flush()
        {
            if (pending.Count > 0) Commit(Operation.Save);
        }

        internal void MarkReachedResetLevel()
        {
            if (!ReachedResetLevel) Commit(Operation.Unlock);
        }

        internal bool BeginCharacterReset() => Commit(Operation.StartReset);
        internal void FinishCharacterReset() => Commit(Operation.FinishReset);

        internal bool RebirthSkill(string key, bool useScroll) => key != null && ValidId(key) && Commit(Operation.ResetSkill, key, useScroll);

        private bool Commit(Operation operation, string skill = null, bool useScroll = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var (latest, resets, eligible, unfinished) = Read();
                if (resets != Resets)
                {
                    // Pending XP belongs to the previous run. A second window cannot replay its reset.
                    earned = latest;
                    Resets = resets;
                    ReachedResetLevel = eligible;
                    CharacterResetPending = unfinished;
                    pending.Clear();
                    return false;
                }

                bool staleSkill = skill != null && latest.TryGetValue(skill, out var previousSkill)
                    && previousSkill.SkillRebirths != SkillRebirths(skill);
                var staleExperience = pending.Keys.Where(key => latest.TryGetValue(key, out var saved)
                    && saved.SkillRebirths != SkillRebirths(key)).ToArray();
                foreach (string key in staleExperience) pending.Remove(key);
                if (operation == Operation.ResetSkill && (unfinished || staleSkill))
                {
                    earned = latest;
                    return false;
                }
                foreach (var progress in pending)
                {
                    latest.TryGetValue(progress.Key, out var saved);
                    int start = StartExperience(resets, saved.SkillRebirths);
                    latest[progress.Key] = (Math.Min(Thresholds[MaxLevel] * ExperiencePrecision - start,
                        saved.Experience + progress.Value), saved.Banked, saved.OriginalSummonRankCode, saved.Utility, saved.SkillRebirths, saved.Armor, saved.Linear);
                }

                if (operation == Operation.StartReset)
                {
                    if (unfinished) return false;
                    foreach (string key in latest.Keys.ToArray())
                    {
                        var spell = latest[key];
                        var reborn = BankRun(key, spell, resets, skillRebirth: false);
                        if (reborn.Banked == 0 && reborn.OriginalSummonRankCode == 0 && reborn.Utility == 0 && reborn.SkillRebirths == 0 && reborn.Armor == 0 && reborn.Linear == 0)
                            latest.Remove(key);
                        else latest[key] = reborn;
                    }
                    resets = checked(resets + 1);
                    eligible = unfinished = true;
                }
                else if (operation == Operation.ResetSkill)
                {
                    latest.TryGetValue(skill, out var spell);
                    int level = ProgressAt((StartExperience(resets, spell.SkillRebirths) + spell.Experience) / ExperiencePrecision).Level;
                    if (level != MaxLevel && !useScroll) return false;
                    latest[skill] = BankRun(skill, spell, resets, skillRebirth: true);
                }
                else if (operation == Operation.Unlock) eligible = true;
                else if (operation == Operation.FinishReset) unfinished = false;

                string staged = path + ".pending";
                try
                {
                    using (var file = new FileStream(staged, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(file))
                    {
                        writer.WriteLine(Header);
                        writer.WriteLine(FormattableString.Invariant($"{resets}\t{(eligible ? 1 : 0)}\t{(unfinished ? 1 : 0)}"));
                        foreach (var progress in latest.OrderBy(p => p.Key, StringComparer.Ordinal))
                            writer.WriteLine(progress.Key + "\t" + progress.Value.Experience.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.Banked.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.OriginalSummonRankCode.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.Utility.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.SkillRebirths.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.Armor.ToString(CultureInfo.InvariantCulture)
                                + "\t" + progress.Value.Linear.ToString(CultureInfo.InvariantCulture));
                        writer.Flush();
                        file.Flush(true);
                    }
                    AtomicSidecar.Replace(staged, path);
                }
                finally
                {
                    if (File.Exists(staged)) File.Delete(staged);
                }

                earned = latest;
                Resets = resets;
                ReachedResetLevel = eligible;
                CharacterResetPending = unfinished;
                pending.Clear();
                return true;
            }
        }

        private static (int Experience, long Banked, long OriginalSummonRankCode, long Utility, long SkillRebirths, long Armor, long Linear) BankRun(
            string key, (int Experience, long Banked, long OriginalSummonRankCode, long Utility, long SkillRebirths, long Armor, long Linear) spell,
            long resets, bool skillRebirth)
        {
            int start = StartExperience(resets, spell.SkillRebirths);
            int masteryLevel = ProgressAt((start + spell.Experience) / ExperiencePrecision).Level;
            int level = EarnedRunLevel(masteryLevel, start > 0);
            int bankableLevels = key == FusionGameplay.CosmicBalanceMasteryKey ? CosmicManaLevels(masteryLevel, start > 0) : level;
            const int bankPerPoint = BankPrecision * RebirthRetention / 100;
            var summon = FusionGameplay.SummonRebirthBaseline(key);
            long originalRank = spell.OriginalSummonRankCode;
            long linear = checked(spell.Linear + bankableLevels * bankPerPoint);
            if (summon.HasValue)
            {
                bool banksStats = skillRebirth || level > 0;
                if (banksStats && originalRank == 0)
                    originalRank = 1 + summon.Value.Rank + (summon.Value.NodeOwned ? 11 : 0);
                linear = checked(spell.Linear + (banksStats ? BankPrecision * CompanionStatRetention / 2 : 0));
            }
            return (0, checked(spell.Banked + LevelPower(level, milestones) * (summon.HasValue ? BankPrecision : bankPerPoint)),
                originalRank,
                checked(spell.Utility + LevelPower(level, utilityMilestones) * bankPerPoint),
                checked(spell.SkillRebirths + (skillRebirth ? 1 : 0)),
                checked(spell.Armor + ArmorAtLevel(key, level) * bankPerPoint),
                linear);
        }

        private (Dictionary<string, (int Experience, long Banked, long OriginalSummonRankCode, long Utility, long SkillRebirths, long Armor, long Linear)> Entries,
            long Resets, bool Eligible, bool Unfinished) Read()
        {
            var result = new Dictionary<string, (int Experience, long Banked, long OriginalSummonRankCode, long Utility, long SkillRebirths, long Armor, long Linear)>(StringComparer.Ordinal);
            if (!File.Exists(path)) return (result, 0, false, false);
            long resets = 0;
            bool eligible = false, unfinished = false;
            using (var reader = new StreamReader(path))
            {
                string header = reader.ReadLine();
                int[] storedThresholds;
                switch (header)
                {
                    case Header:
                    case LinearBankHeader:
                    case ArmorBankHeader:
                    case SkillRebirthHeader:
                    case SummonBankHeader:
                    case CharacterResetHeader:
                    case SpellResetHeader:
                    case PreciseExperienceHeader:
                    case WholeExperienceHeader:
                    case UnrankedHeader: storedThresholds = PreviousEndgameThresholds; break;
                    case LateExponentialHeader: storedThresholds = LateExponentialThresholds; break;
                    case PreviousHeader: storedThresholds = PreviousThresholds; break;
                    case EarlyExponentialHeader: storedThresholds = EarlyExponentialThresholds; break;
                    case CharacterCurveHeader: storedThresholds = CharacterCurveThresholds; break;
                    case OriginalHeader: storedThresholds = OriginalThresholds; break;
                    default: throw new InvalidDataException("Unrecognized spell mastery file.");
                }
                bool hasOriginalSummonRank = header == Header;
                bool hasLinearBank = hasOriginalSummonRank || header == LinearBankHeader;
                bool hasArmorBank = hasLinearBank || header == ArmorBankHeader;
                bool hasSkillRebirths = hasArmorBank || header == SkillRebirthHeader;
                bool hasSummonBank = hasSkillRebirths || header == SummonBankHeader;
                bool characterReset = hasSummonBank || header == CharacterResetHeader;
                bool current = characterReset || header == SpellResetHeader;
                bool hasRebirths = header == PreciseExperienceHeader || header == WholeExperienceHeader;
                int precision = characterReset ? ExperiencePrecision
                    : current || header == PreciseExperienceHeader ? LegacyPrecision : 1;
                if (current)
                {
                    var state = reader.ReadLine()?.Split('\t');
                    if (state == null || state.Length != (characterReset ? 3 : 1)
                        || !long.TryParse(state[0], NumberStyles.None, CultureInfo.InvariantCulture, out resets)
                        || (characterReset && (state[1] != "0" && state[1] != "1" || state[2] != "0" && state[2] != "1")))
                        throw new InvalidDataException("Invalid spell reset state.");
                    eligible = characterReset && state[1] == "1";
                    unfinished = characterReset && state[2] == "1";
                    if (unfinished && (!eligible || resets == 0)) throw new InvalidDataException("Invalid pending character reset.");
                }
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var fields = line.Split('\t');
                    int rebirths = 0;
                    long bank = 0;
                    long summonLevels = 0;
                    long utility = 0;
                    long skillRebirths = 0;
                    long armor = 0;
                    long linear = 0;
                    if (fields.Length != (hasLinearBank ? 8 : hasArmorBank ? 7 : hasSkillRebirths ? 6 : hasSummonBank ? 5 : current || hasRebirths ? 3 : 2) || !ValidId(fields[0])
                        || (hasLinearBank && !long.TryParse(fields[7], NumberStyles.None, CultureInfo.InvariantCulture, out linear))
                        || (hasArmorBank && !long.TryParse(fields[6], NumberStyles.None, CultureInfo.InvariantCulture, out armor))
                        || (hasSkillRebirths && !long.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out skillRebirths))
                        || (hasSummonBank && (!long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out summonLevels)
                            || (hasOriginalSummonRank && summonLevels > 22)
                            || !long.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out utility)))
                        || (current && !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out bank))
                        || (hasRebirths && (!int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out rebirths)
                            || rebirths > 3))
                        || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int xp)
                        || (xp == 0 && rebirths == 0 && bank == 0 && summonLevels == 0 && utility == 0 && skillRebirths == 0 && armor == 0 && linear == 0)
                        || xp > (storedThresholds[storedThresholds.Length - 1] - (resets > 0 || skillRebirths > 0 ? Thresholds[1] : 0)) * precision
                        || result.ContainsKey(fields[0]))
                        throw new InvalidDataException("Invalid spell mastery entry.");
                    int startingXp = resets > 0 || skillRebirths > 0 ? Thresholds[1] : 0;
                    int experience = storedThresholds == PreviousEndgameThresholds
                        ? Math.Min(xp, (Thresholds[MaxLevel] - startingXp) * precision)
                        : TranslateExperience(xp, storedThresholds);
                    for (int i = 0; i < rebirths; i++)
                        bank += (LevelPower(MaxLevel, utilityMilestones) * BankPrecision + bank) / 10;
                    if (!hasLinearBank)
                    {
                        if (armor > long.MaxValue / BankPrecision || summonLevels > long.MaxValue / (BankPrecision / 10))
                            throw new InvalidDataException("A legacy spell mastery value exceeds storage limits.");
                        armor *= BankPrecision;
                        linear = summonLevels * (BankPrecision / 10);
                    }
                    result.Add(fields[0], (experience * (ExperiencePrecision / precision), bank, hasOriginalSummonRank ? summonLevels : 0,
                        hasSummonBank ? utility : bank, skillRebirths, armor, linear));
                }
            }
            return (result, resets, eligible, unfinished);
        }

        private static int TranslateExperience(int experience, int[] fromThresholds)
        {
            var (level, progress, next) = ProgressAt(experience, fromThresholds, 1);
            int floor = Thresholds[level];
            if (level == MaxLevel) return floor;
            int width = Thresholds[level + 1] - floor;
            return floor + (int)((long)progress * width / next);
        }

        internal static bool ValidId(string id) =>
            id != null && (id.StartsWith("spell_", StringComparison.Ordinal) || id.StartsWith("ability_", StringComparison.Ordinal)
                || FusionGameplay.IsPaladinMasteryKey(id) || FusionGameplay.IsPaladinSkillKey(id))
            && id.Length <= 128 && id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.');
    }
}
