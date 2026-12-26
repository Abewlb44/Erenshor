using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AscendantRealms
{
    internal sealed class AtlasStore
    {
        private const string Header = "AscendantRealms atlas v4";
        private const string LegacyXpHeader = "AscendantRealms atlas v3";
        private const int LegacyXpPerPoint = 5_000;
        // Earlier versions awarded one point per character level, leaving more room for stored Atlas XP.
        private const int PreviousMaxXpPoints = GrandAtlas.Cap - (GrandAtlas.MaxEarnedLevel - 1);
        private const string StageHeader = "AscendantRealms atlas v2";
        private const string NodeHeader = "AscendantRealms atlas v1";
        private readonly string path;
        private readonly bool paladin, reaver;
        private string saved;
        private (int Branch, int Node)[] allocations;
        private GrandAtlas active;

        internal int Experience { get; private set; }

        internal AtlasStore(string path, bool paladin = false, bool reaver = false)
        {
            this.path = path;
            this.paladin = paladin;
            this.reaver = reaver;
            Reload();
        }

        internal void ImportIfNew(GrandAtlas atlas, int experience)
        {
            if (saved != null) return;
            int xp = Math.Max(0, Math.Min(GrandAtlas.MaxAtlasXp, experience));
            Commit(atlas.OrderedAllocations.ToArray(), xp, null);
        }

        internal GrandAtlas AtLevel(int level)
        {
            int earned = GrandAtlas.PointsWithExperience(level, Experience);
            if (active == null || active.Earned != earned)
                active = Replay(allocations, earned, suspendUnearned: true);
            return active;
        }

        internal bool Change(int level, Func<GrandAtlas, bool> change)
        {
            var before = AtLevel(level);
            var candidate = Replay(before.OrderedAllocations, before.Earned);
            if (!change(candidate)) return false;
            Commit(candidate.OrderedAllocations.ToArray(), Experience, candidate);
            return true;
        }

        // A new life earns its points anew. The chosen nodes come back as it does.
        internal void ForgetExperience() { if (Experience > 0) Commit(allocations, 0, null); }

        internal void GainExperience(int amount)
        {
            if (amount <= 0 || Experience >= GrandAtlas.MaxAtlasXp) return;
            int next = Experience + Math.Min(amount, GrandAtlas.MaxAtlasXp - Experience);
            var current = next / GrandAtlas.XpPerPoint == Experience / GrandAtlas.XpPerPoint ? active : null;
            Commit(allocations, next, current);
        }

        private void Commit((int Branch, int Node)[] next, int experience, GrandAtlas candidate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                if (Read() != saved)
                {
                    Reload();
                    throw new IOException("Atlas progress changed in another session. Try again with the refreshed Atlas.");
                }
                string text = Header + FormattableString.Invariant($"\nxp:{experience}\n")
                    + string.Concat(next.Select(p => FormattableString.Invariant($"{p.Branch}:{p.Node}\n")));
                string pending = path + ".pending";
                try
                {
                    using (var file = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(file))
                    {
                        writer.Write(text);
                        writer.Flush();
                        file.Flush(true);
                    }
                    AtomicSidecar.Replace(pending, path);
                }
                finally
                {
                    if (File.Exists(pending)) File.Delete(pending);
                }
                saved = text;
                allocations = next;
                Experience = experience;
                active = candidate;
            }
        }

        private string Read() => File.Exists(path) ? File.ReadAllText(path) : null;

        private void Reload()
        {
            string text = Read();
            var parsed = Parse(text, out int experience);
            Replay(parsed, GrandAtlas.Cap);
            saved = text;
            allocations = parsed;
            Experience = experience;
            active = null;
        }

        private static (int Branch, int Node)[] Parse(string text, out int experience)
        {
            experience = 0;
            if (text == null) return Array.Empty<(int, int)>();
            using (var reader = new StringReader(text))
            {
                string header = reader.ReadLine();
                bool stages = header == StageHeader;
                bool oldExperience = header == LegacyXpHeader;
                if (!stages && header != NodeHeader && header != Header && !oldExperience)
                    throw new InvalidDataException("Invalid Atlas save header.");
                if (header == Header || oldExperience)
                {
                    int limit = PreviousMaxXpPoints * (oldExperience ? LegacyXpPerPoint : GrandAtlas.XpPerPoint);
                    string xp = reader.ReadLine();
                    if (xp == null || !xp.StartsWith("xp:", StringComparison.Ordinal)
                        || !Index(xp.Substring(3), limit + 1, out experience))
                        throw new InvalidDataException("Invalid Atlas experience.");
                    if (oldExperience) experience = (int)((long)experience * GrandAtlas.XpPerPoint / LegacyXpPerPoint);
                }
                var values = new List<(int Branch, int Node)>();
                var topology = new GrandAtlas();
                topology.SetBudget(GrandAtlas.Cap);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] parts = line.Split(':');
                    if (parts.Length != 2 || !Index(parts[0], GrandAtlas.Specs.Length, out int branch)
                        || !Index(parts[1], stages ? 6 : GrandAtlas.NodeCount, out int value) || stages && value == 0)
                        throw new InvalidDataException("Invalid Atlas allocation.");
                    if (stages)
                    {
                        var nodes = Enumerable.Range(0, GrandAtlas.NodeCount)
                            .Where(node => LegacyStage(node) == value).OrderBy(Depth);
                        foreach (int node in nodes)
                        {
                            if (!topology.RestoreNode(branch, node)) throw new InvalidDataException("Invalid legacy Atlas stage.");
                            values.Add((branch, node));
                        }
                    }
                    else values.Add((branch, value));
                }
                return values.ToArray();
            }
        }

        private static int LegacyStage(int node)
        {
            int step = GrandAtlas.Step(node);
            if (step == 1) return 1;
            if (step <= 4) return 2;
            if (step <= 7) return 3;
            if (step <= 9) return 4;
            return 5;
        }

        private static int Depth(int node)
        {
            int depth = 0;
            while (node != 0)
            {
                node = GrandAtlas.Parent(node);
                depth++;
            }
            return depth;
        }

        private static bool Index(string value, int limit, out int index) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index >= 0 && index < limit;

        private GrandAtlas Replay(IEnumerable<(int Branch, int Node)> data, int earned, bool suspendUnearned = false)
        {
            var atlas = new GrandAtlas(paladin, reaver);
            atlas.SetBudget(earned);
            foreach (var item in data)
            {
                if (suspendUnearned && atlas.Spent == atlas.Earned) break;
                if (!atlas.RestoreNode(item.Branch, item.Node)) throw new InvalidDataException("Atlas allocation violates a branch or point limit.");
            }
            return atlas;
        }
    }
}
