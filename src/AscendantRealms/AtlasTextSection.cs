using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AscendantRealms
{
    internal sealed class AtlasTextSection
    {
        private static readonly Regex SentenceBreak = new Regex(@"(?<=[.!?])\s+(?=[A-Z+−])", RegexOptions.CultureInvariant);

        internal string Title { get; }
        internal string[] Lines { get; }

        internal AtlasTextSection(string title, params string[] lines)
        {
            Title = title;
            Lines = lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()).ToArray();
        }

        internal static string[] Sentences(string text) => SentenceBreak.Split(text.Trim());
        internal static string[] LinesOf(string text) => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        internal static string Rich(IEnumerable<AtlasTextSection> sections)
        {
            var text = new StringBuilder();
            foreach (var section in sections)
            {
                if (section.Lines.Length == 0) continue;
                if (text.Length != 0) text.Append("\n\n");
                if (!string.IsNullOrEmpty(section.Title))
                {
                    text.Append("<color=#FFD389><b>");
                    text.Append(section.Title);
                    text.Append("</b></color>");
                    text.Append('\n');
                }
                if (section.Lines.Length > 1) text.Append("• ");
                text.Append(string.Join("\n• ", section.Lines));
            }
            return text.ToString();
        }
    }
}
