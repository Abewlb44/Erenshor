using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // No two abilities of a class look the same. Icons are compared by their picture: the game holds some of them twice.
    internal static class AbilityIcons
    {
        private const int Size = 16;
        private const float Alike = 5f;
        private static readonly Dictionary<Sprite, Color32[]> seen = new Dictionary<Sprite, Color32[]>();

        private static Color32[] Look(Sprite icon)
        {
            if (seen.TryGetValue(icon, out var known)) return known;
            return seen[icon] = Read(icon, Size);
        }

        private static Color32[] Read(Sprite icon, int size)
        {
            var texture = icon.texture;
            var part = icon.textureRect;
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var before = RenderTexture.active;
            var copy = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(texture, target, new Vector2(part.width / texture.width, part.height / texture.height), new Vector2(part.x / texture.width, part.y / texture.height));
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(copy);
            }
        }

        internal static bool Same(Sprite one, Sprite other)
        {
            if (one == null || other == null) return false;
            if (one == other) return true;
            Color32[] a = Look(one), b = Look(other);
            long apart = 0;
            for (int i = 0; i < a.Length; i++) apart += Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
            return apart / (3f * a.Length) < Alike;
        }

        // The game gives some different spells of a class one picture. The ranks of a spell may share theirs; of the others the
        // first keeps it, and the rest take one that only other classes' spells have. Put back for a character of another class.
        private static readonly Dictionary<Class, Dictionary<Spell, Sprite>> plans = new Dictionary<Class, Dictionary<Spell, Sprite>>();
        private static readonly Dictionary<Spell, Sprite> own = new Dictionary<Spell, Sprite>();
        private static Class applied;

        private static Sprite Own(Spell spell) => own.TryGetValue(spell, out var icon) ? icon : spell.SpellIcon;
        private static IEnumerable<Spell> Spells(Class owner) => (GameData.SpellDatabase?.SpellDatabase ?? Array.Empty<Spell>())
            .Where(spell => spell && !spell.WornEffect && spell.UsedBy?.Contains(owner) == true && spell.SpellIcon != null);
        private static IEnumerable<Skill> Skills(Class owner) => (GameData.SkillDatabase?.SkillDatabase ?? Array.Empty<Skill>())
            .Where(skill => skill && skill.SkillIcon != null && skill.TypeOfSkill != Skill.SkillType.Innate && Level(skill, owner) > 0);

        // "Major Healing" and "Moon Bolt II" are ranks of a spell.
        internal static string Line(string name)
        {
            var words = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (words.Count > 1 && words[words.Count - 1].All(letter => "IVX0123456789".IndexOf(letter) >= 0)) words.RemoveAt(words.Count - 1);
            if (words.Count > 1 && words[0] is "Minor" or "Lesser" or "Light" or "Vibrant" or "Major" or "Greater" or "Supreme") words.RemoveAt(0);
            return string.Join(" ", words);
        }

        private static Dictionary<Spell, Sprite> Plan(Class owner)
        {
            if (plans.TryGetValue(owner, out var plan)) return plan;
            var spells = Spells(owner).OrderBy(spell => spell.RequiredLevel).ThenBy(spell => spell.SpellName, StringComparer.Ordinal).ToArray();
            if (spells.Length == 0) return new Dictionary<Spell, Sprite>();
            plan = new Dictionary<Spell, Sprite>();
            var kept = Skills(owner).Select(skill => (Line: Line(skill.SkillName), Icon: skill.SkillIcon)).ToList();
            var twice = new List<Spell>();
            foreach (var spell in spells)
            {
                string line = Line(spell.SpellName);
                if (kept.Any(one => one.Line != line && Same(one.Icon, Own(spell)))) twice.Add(spell);
                else kept.Add((line, Own(spell)));
            }
            var others = GameData.SpellDatabase.SpellDatabase.Where(spell => spell && !spell.WornEffect && spell.SpellIcon != null && spell.UsedBy?.Contains(owner) != true)
                .OrderBy(spell => spell.SpellName, StringComparer.Ordinal).ToArray();
            foreach (var group in twice.GroupBy(spell => Line(spell.SpellName)))
            {
                var first = group.First();
                var icon = others.OrderBy(other => FusionGameplay.UnlikeFor(first, other)).Select(Own).FirstOrDefault(candidate => !kept.Any(one => Same(one.Icon, candidate)));
                if (icon == null) continue;
                foreach (var spell in group) plan[spell] = icon;
                kept.Add((group.Key, icon));
            }
            return plans[owner] = plan;
        }

        internal static void Tick()
        {
            var player = GameData.PlayerStats;
            var owner = player == null || GameData.InCharSelect || !FusionTestSession.IsActive(player) || ClassCombos.Mine == ClassCombos.Folk.None ? null : player.CharacterClass;
            if (owner == applied) return;
            foreach (var one in own) if (one.Key) one.Key.SpellIcon = one.Value;
            own.Clear();
            applied = owner;
            if (owner == null) return;
            foreach (var one in Plan(owner)) { own[one.Key] = one.Key.SpellIcon; one.Key.SpellIcon = one.Value; }
            // What already stands on a hotbar was drawn before.
            foreach (var slot in UnityEngine.Object.FindObjectsOfType<Hotkeys>(true)) if (slot.AssignedSpell != null && own.ContainsKey(slot.AssignedSpell)) slot.UpdateImg();
        }

        // What a class brings along by itself: its spells and its skills, as they look for it.
        internal static IEnumerable<(string Name, Sprite Icon)> Native(Class owner)
        {
            if (owner == null) yield break;
            var plan = Plan(owner);
            foreach (var spell in Spells(owner)) yield return (spell.SpellName, plan.TryGetValue(spell, out var icon) ? icon : Own(spell));
            foreach (var skill in Skills(owner)) yield return (skill.SkillName, skill.SkillIcon);
        }

        private static int Level(Skill skill, Class owner) => owner == GameData.ClassDB?.Paladin ? skill.PaladinRequiredLevel
            : owner == GameData.ClassDB?.Reaver ? skill.ReaverRequiredLevel : owner == GameData.ClassDB?.Druid ? skill.DruidRequiredLevel : 0;

        // icons=1 in the live test: every ability of the class, side by side, and those that look the same.
        internal static void CheckForTest(string home, Action<string> log, Action<bool, string> check)
        {
            var folk = ClassCombos.Mine;
            var owner = GameData.PlayerStats.CharacterClass;
            var keystones = FusionGameplay.KeystoneIconsForTest(folk).ToArray();
            var all = keystones.Concat(Native(owner)).GroupBy(one => one.Name).Select(group => group.First()).ToArray();
            log($"  {folk}: {keystones.Length} keystones and {all.Length - keystones.Length} spells and skills of its own");
            var left = all.ToList();
            int twice = 0;
            while (left.Count > 0)
            {
                var first = left[0];
                var same = left.Where(one => Same(one.Icon, first.Icon)).ToArray();
                if (same.Select(one => Line(one.Name)).Distinct().Count() > 1)
                {
                    bool mod = same.Any(one => keystones.Any(key => key.Name == one.Name));
                    twice++;
                    log($"  {(mod ? "SAME" : "same in the game")}: {string.Join(", ", same.Select(one => $"{one.Name}{(keystones.Any(key => key.Name == one.Name) ? " (keystone)" : "")}"))}");
                }
                left.RemoveAll(one => one.Name == first.Name || same.Any(other => other.Name == one.Name));
            }
            check(keystones.Length >= 39 && twice == 0, $"no two abilities of the {folk} have the same icon ({twice} groups do)");
            var worn = Spells(owner).Where(spell => Plan(owner).ContainsKey(spell)).ToArray();
            log("  new icons: " + string.Join(", ", worn.Select(spell => spell.SpellName)));
            check(worn.All(spell => spell.SpellIcon == Plan(owner)[spell]), "the new icons are in use");
            const int cell = 48, across = 16;
            int rows = (all.Length + across - 1) / across;
            var sheet = new Texture2D(across * cell, rows * cell, TextureFormat.RGBA32, false);
            for (int i = 0; i < all.Length; i++) sheet.SetPixels32(i % across * cell, (rows - 1 - i / across) * cell, cell, cell, Read(all[i].Icon, cell));
            sheet.Apply();
            File.WriteAllBytes(Path.Combine(home, $"ascendant-icons-{folk}.png"), ImageConversion.EncodeToPNG(sheet));
            UnityEngine.Object.Destroy(sheet);
            for (int row = 0; row < rows; row++) log($"  row {row + 1}: " + string.Join(", ", all.Skip(row * across).Take(across).Select(one => one.Name)));
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<(string Name, Sprite Icon)> KeystoneIconsForTest(ClassCombos.Folk folk)
        {
            var game = active;
            if (folk == ClassCombos.Folk.Paladin) return PaladinAvailableArts.Select(art => (PaladinArtName(art), game.PaladinSpell(art).SpellIcon));
            if (folk == ClassCombos.Folk.Reaver) return Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().Select(art => (ReaverArtName(art), game.ReaverSpell(art).SpellIcon));
            return Enumerable.Range(0, EndStars.GetLength(0)).SelectMany(branch => new[] { 18, 19 }.Select(node => (GrandAtlas.Name(branch, node), game.KeystoneIcon(branch, node))));
        }
    }
}
