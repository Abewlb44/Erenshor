using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AscendantRealms
{
    internal sealed class FusionLedger
    {
        internal const int MaxRank = 10;
        internal const int MaxCopies = 120;
        internal const int MaxAbilityCopies = 60;
        private const int LegacyMaxCopies = 478;
        private const int LegacyMaxAbilityCopies = 239;
        private const string Header = "AscendantRealms fusion v1";
        private static readonly int[] Power = { 0, 2, 4, 7, 10, 15, 17, 19, 21, 23, 25 };
        private static readonly int[] HealingPower = { 0, 3, 6, 9, 13, 18, 21, 24, 27, 29, 32 };
        private static readonly int[] AbilityCost = { 1, 2, 3, 4, 6, 7, 8, 9, 10, 10 };
        private readonly string path;
        private Dictionary<string, (int Rank, int Copies)> entries;

        internal FusionLedger(string path)
        {
            this.path = path;
            entries = Read();
        }

        internal static int CopyCost(int rank) => rank >= 0 && rank < MaxRank ? AbilityCost[rank] : 0;
        internal static int SpellCopyCost(int rank) => 2 * CopyCost(rank);
        private static bool IsSpell(string id) => id.StartsWith("spell_", StringComparison.Ordinal);
        internal static int CopyLimit(string id) => IsSpell(id) ? MaxCopies : MaxAbilityCopies;
        internal static int PowerPercent(int rank) => Power[rank];
        internal static int HealingPercent(int rank) => HealingPower[rank];

        internal static (int Health, int Armor, int Attack, int Resistance) NativeSummonGrowth(int rank, bool nodeOwned)
        {
            int milestoneRank = nodeOwned ? rank : 0;
            return (2 * rank + SummonMilestoneHealth(milestoneRank), rank,
                2 * rank + SummonMilestoneAttack(milestoneRank), rank + SummonMilestoneResistance(milestoneRank));
        }

        private static int SummonMilestoneHealth(int rank) => (rank >= 2 ? 10 : 0) + (rank >= 10 ? 6 : 0);
        internal static int SummonMilestoneArmor(int rank) => rank >= 4 ? 10 : 0;
        private static int SummonMilestoneAttack(int rank) => (rank >= 6 ? 10 : 0) + (rank >= 10 ? 6 : 0);
        private static int SummonMilestoneResistance(int rank) => rank >= 8 ? 8 : 0;

        internal int Rank(string id) => id != null && entries.TryGetValue(id, out var entry) ? entry.Rank : 0;
        internal int Copies(string id) => id != null && entries.TryGetValue(id, out var entry) ? entry.Copies : 0;

        internal bool AddCopies(string id, int count) => count > 0 && Change(id, old =>
        {
            int limit = CopyLimit(id);
            return old.Rank == MaxRank || old.Copies >= limit ? old
                : (old.Rank, old.Copies + Math.Min(limit - old.Copies, count));
        });

        internal bool BuyPaladinNode(string id, Func<Func<string, int>, bool> canBuy) =>
            Change(id, old => old.Copies > 0 ? old : (0, 1),
                validate: latest => canBuy(key => latest.TryGetValue(key, out var entry) ? entry.Copies : 0));

        internal bool Upgrade(string id) => UpgradeRanks(id, all: false);
        internal bool UpgradeAll(string id) => UpgradeRanks(id, all: true);

        internal static (int Rank, int Copies, int ScrollsUsed) PlanScrollUpgrade(int rank, int copies, int scrolls, bool all) =>
            PlanRankUpgrade(rank, copies, scrolls, all, spell: true);

        private static (int Rank, int Copies, int ScrollsUsed) PlanRankUpgrade(int rank, int copies, int scrolls, bool all, bool spell)
        {
            int remaining = scrolls;
            while (rank < MaxRank)
            {
                int cost = spell ? SpellCopyCost(rank) : CopyCost(rank);
                int fromScrolls = Math.Min(remaining, cost);
                if (copies < cost - fromScrolls) break;
                remaining -= fromScrolls;
                copies -= cost - fromScrolls;
                rank++;
                if (!all) break;
            }
            return (rank, copies, scrolls - remaining);
        }

        internal bool UpgradeWithScrolls(string id, int scrolls, bool all, Action<int> debit, Action rollback)
        {
            int scrollsUsed = 0;
            return Change(id, old =>
            {
                var plan = PlanRankUpgrade(old.Rank, old.Copies, scrolls, all, IsSpell(id));
                scrollsUsed = plan.ScrollsUsed;
                return (plan.Rank, plan.Copies);
            }, () =>
            {
                if (scrollsUsed > 0) debit(scrollsUsed);
            }, () =>
            {
                if (scrollsUsed > 0) rollback();
            });
        }

        private bool UpgradeRanks(string id, bool all) => Change(id, old =>
        {
            int rank = old.Rank;
            int copies = old.Copies;
            bool spell = IsSpell(id);
            while (rank < MaxRank)
            {
                int cost = spell ? SpellCopyCost(rank) : CopyCost(rank);
                if (copies < cost) break;
                copies -= cost;
                rank++;
                if (!all) break;
            }
            return (rank, copies);
        });

        private bool Change(string id, Func<(int Rank, int Copies), (int Rank, int Copies)> update,
            Action apply = null, Action rollback = null,
            Func<Dictionary<string, (int Rank, int Copies)>, bool> validate = null)
        {
            if (!ValidId(id)) throw new ArgumentException("Invalid fusion identifier.", nameof(id));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // Serialize mutations across game processes and commit to the sidecar before publishing in memory.
            using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var latest = Read();
                if (validate != null && !validate(latest)) { entries = latest; return false; }
                latest.TryGetValue(id, out var old);
                var next = update(old);
                if (old.Equals(next)) { entries = latest; return false; }
                latest[id] = next;
                string pending = path + ".pending";
                bool applied = false;
                try
                {
                    using (var file = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(file))
                    {
                        writer.WriteLine(Header);
                        foreach (var e in latest.OrderBy(e => e.Key, StringComparer.Ordinal))
                            writer.WriteLine(FormattableString.Invariant($"{e.Key}\t{e.Value.Rank}\t{e.Value.Copies}"));
                        writer.Flush();
                        file.Flush(true);
                    }
                    applied = apply != null;
                    apply?.Invoke();
                    AtomicSidecar.Replace(pending, path);
                    entries = latest;
                    return true;
                }
                catch
                {
                    if (applied) rollback();
                    throw;
                }
                finally
                {
                    if (File.Exists(pending)) File.Delete(pending);
                }
            }
        }

        private Dictionary<string, (int Rank, int Copies)> Read()
        {
            var result = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            if (!File.Exists(path)) return result;
            string[] contents = File.ReadAllLines(path);
            if (contents.Length == 0 || contents[0] != Header) throw new InvalidDataException("Invalid fusion save header.");
            foreach (string line in contents.Skip(1))
            {
                var f = line.Split('\t');
                if (f.Length != 3 || !ValidId(f[0]) || result.ContainsKey(f[0])
                    || !int.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out int rank) || rank > MaxRank
                    || !int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out int copies)
                    // Existing saves may have banked copies under the old, higher limits.
                    || copies > (IsSpell(f[0]) ? LegacyMaxCopies : LegacyMaxAbilityCopies))
                    throw new InvalidDataException("Invalid fusion save entry.");
                result.Add(f[0], (rank, copies));
            }
            return result;
        }

        private static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 40
            && id.All(ch => (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || ch == '_');
    }
}
