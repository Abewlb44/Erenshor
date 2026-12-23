using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace AscendantRealms
{
    // Colours the bonuses in item descriptions by what they do: fire in orange, frost in pale blue, healing in green and so on.
    internal static class TooltipColors
    {
        internal const string Gold = "FFCF6B", Muted = "9FA6BC", Story = "CDBF9E", Plain = "E9E4D6";

        // The first match wins, so narrower words come before the general ones.
        private static readonly (string Words, string Color)[] Hues =
        {
            ("lifesteal|life steal|leech|blood|bleed|sanguine|rend", "FF5F6B"),
            ("holy|sacred|radiant|divine|smite", "FFE58A"),
            ("fire|flame|burn|blaz|ember|magma", "FF8A3D"),
            ("frost|ice|cold|freez|chill", "8FDCFF"),
            ("storm|lightning|thunder|shock", "7FA8FF"),
            ("water|tidal|tide|sea", "4FC3F7"),
            ("poison|venom|toxic|plague", "9BE04A"),
            ("nature|earth|thorn|root|primal", "6FD36B"),
            ("void|shadow|abyss|eldritch|corrupt|soul|dread|dark", "C084FF"),
            ("arcane|astral|cosmic|resonance|magic", "E28BFF"),
            ("mana|intelligence|wisdom| int| wis", "5FA8FF"),
            ("heal|regenerat|restore|health|vitality| hp|endurance|merciful", "62E58A"),
            ("pet|companion|summon|minion|pack", "F2B35E"),
            ("haste|speed|cooldown|quick|swift|slow|proc|chance to trigger", "5FF0D8"),
            ("critical|crit", "FFB13D"),
            ("armor|armour| ac|block|guard|ward|absorb|shield|resist|dodge|reduc|stun|defen", "9EC4E8"),
            ("strength|dexterity|agility| str| dex| agi|attack|atk|weapon|physical|damage", "FF9A76"),
            ("charisma| cha|experience| xp|gold|threat", "FFD98A")
        };
        private static readonly Regex Number = new Regex(@"[+\u2212-]?\d[\d,.]*(?:%|s\b)?", RegexOptions.CultureInvariant);

        internal static string Hue(string text)
        {
            string lower = " " + text.ToLowerInvariant();
            foreach (var (words, color) in Hues)
                if (words.Split('|').Any(word => lower.IndexOf(word, StringComparison.Ordinal) >= 0)) return color;
            return Plain;
        }

        internal static string Tag(string text, string color) => $"<color=#{color}>{text}</color>";

        // An affix value: the whole text in the colour of its effect.
        internal static string Affix(string text) => Tag(text, Hue(text));

        internal static string Paint(string description)
        {
            if (string.IsNullOrEmpty(description)) return description;
            return string.Join("\n", description.Split('\n').Select(Line));
        }

        private static string Line(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.IndexOf('<') >= 0) return line;
            var parts = line.Split(new[] { " · " }, StringSplitOptions.None);
            string head = parts[0].Trim();
            if (parts.Length > 1 && (parts[1].StartsWith("Dungeon Tier", StringComparison.Ordinal) || parts[1] == "Levelling gear"))
                return Join(parts.Select((part, i) => Tag(part, i == 0 ? Plain : i == 1 ? Gold : Muted)));
            if (head == "Boss drop" || line.StartsWith("Drops from ", StringComparison.Ordinal) || line.StartsWith("Carried only by ", StringComparison.Ordinal))
                return Tag(line, Muted);
            if (parts.Length > 1 && (head == "On hit" || head == "On use" || head == "Use while equipped" || head == "Worn"))
                return Join(parts.Select((part, i) => i == 0 ? $"<b>{Tag(part, Gold)}</b>" : i == 1 ? $"<b>{Tag(part, Named(part))}</b>" : Tag(part, Muted)));
            // Story text has no numbers and no list of bonuses.
            if (parts.Length == 1 && !Number.IsMatch(line)) return $"<i>{Tag(line, Story)}</i>";
            return Join(parts.Select((part, i) => Bonus(part, i == 0)));
        }

        private static string Bonus(string part, bool first)
        {
            if (part.StartsWith("Mastery", StringComparison.Ordinal) || part.EndsWith(" XP", StringComparison.Ordinal) && part.IndexOf('/') > 0) return Tag(part, Muted);
            string text = part.TrimStart();
            if (!Number.IsMatch(part) && part.Length > 45) return Tag(part, Plain);
            if (!Number.IsMatch(part)) return first ? $"<b>{Tag(part, Gold)}</b>" : Tag(part, Muted);
            // "+12% fire damage" is coloured whole; in a sentence only its numbers are.
            if (text.Length > 0 && (text[0] == '+' || text[0] == '\u2212' || text[0] == '-') && text.Length <= 60) return Affix(part);
            string hue = Hue(part);
            return Number.Replace(part, match => Tag(match.Value, hue));
        }

        private static string Named(string part)
        {
            string hue = Hue(part);
            return hue == Plain ? "FFE3A6" : hue;
        }

        private static string Join(System.Collections.Generic.IEnumerable<string> parts) => string.Join(Tag(" · ", Muted), parts);
    }
}
