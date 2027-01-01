using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // Two choices for each spell, keystone and damaging skill, at level 10 and at level 30. Each of them gives something and takes
    // something, so that they change how an ability is used and not how strong it is. Without a choice it works as it always did.
    internal static class SpellForms
    {
        internal enum Kind { None, Strike, Lasting, Mend }
        internal static readonly int[] Levels = { 10, 30 };

        internal const float SplitMain = .75f, SplitEach = .2f, SplitReach = 5f, WoundNow = .65f, WoundLater = .45f, WoundFor = 8f,
            PatientFrom = .75f, PatientStep = .08f, PatientMost = 1.25f, PatientMemory = 8f,
            HighAbove = .8f, HighDeals = 1.16f, LowBelow = .3f, LowDeals = 1.1f, ElseDeals = .96f,
            UrgentBelow = .5f, UrgentGives = 1.2f, CalmGives = .8f, ShelterHeals = .7f, ShelterWard = .4f, ShelterMost = .15f,
            CrowdGives = 1.15f, DuelGives = 1.1f, ElseGives = .9f;
        internal const int SplitOthers = 2, CrowdFrom = 3;

        private static readonly (string Name, string Does)[,] Strikes =
        {
            { ("Sweeping", "Deals 25% less to the enemy it hits. Two others within 5 yards of it each take 20% of the full hit."),
              ("Wounding", "Deals 35% less at once, but leaves a wound worth 45% of the full hit over 8 seconds. What is left of it is lost if the enemy dies.") },
            { ("Opening", "Deals 16% more while the enemy is above 80% health, and 4% less below that."),
              ("Finishing", "Deals 10% more while the enemy is below 30% health, and 4% less above that.") }
        };
        private static readonly (string Name, string Does)[,] Lastings =
        {
            { ("Spreading", "Each tick deals 25% less. Two other enemies within 5 yards each take 20% of the full tick."),
              ("Patient", "Ticks begin 25% weaker and grow by 8% each time, up to 25% stronger. They start over after 8 seconds without one.") },
            { Strikes[1, 0], Strikes[1, 1] }
        };
        private static readonly (string Name, string Does)[,] Mends =
        {
            { ("Urgent", "Heals 20% more when its target is below half health, and 20% less above that."),
              ("Sheltering", "Heals 30% less, but also shields its target for 40% of the full heal, up to 15% of its health.") },
            { ("Hard-pressed", "Heals 15% more while three or more enemies fight you, and 10% less otherwise."),
              ("Duelling", "Heals 10% more while exactly one enemy fights you, and 10% less otherwise.") }
        };
        internal static (string Name, string Does) Of(Kind kind, int step, int which) =>
            (kind == Kind.Lasting ? Lastings : kind == Kind.Mend ? Mends : Strikes)[step, which - 1];

        // --- What was chosen ------------------------------------------------------------------------------------------------------

        // 0: as it was. An ability that is in here keeps its choices after a rebirth, for as many steps as it once reached.
        private sealed class Choice { internal readonly int[] Which = new int[2]; internal int Steps; }
        private static readonly Dictionary<string, Choice> chosen = new Dictionary<string, Choice>(StringComparer.Ordinal);
        private static string path;

        private static bool Load()
        {
            string profile = GameData.PlayerStats == null ? null : FusionTestSession.StoragePath(GameData.PlayerStats), file = profile == null ? null : profile + ".spell-forms-v1";
            if (file == null) return false;
            if (file == path) return true;
            chosen.Clear(); path = null; Forget();
            try
            {
                if (File.Exists(file))
                    foreach (string line in File.ReadAllLines(file))
                    {
                        var parts = line.Split('|');
                        if (parts.Length != 4 || parts[0].Length == 0 || !Small(parts[1], out int steps) || !Small(parts[2], out int first) || !Small(parts[3], out int second)) continue;
                        var choice = new Choice { Steps = steps };
                        choice.Which[0] = steps >= 1 ? first : 0; choice.Which[1] = steps >= 2 ? second : 0;
                        chosen[parts[0]] = choice;
                    }
                path = file;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Spell choices. " + exception.Message); return false; }
        }
        private static bool Small(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= 2;

        private static bool Save()
        {
            try { SaveFile.Write(path, string.Concat(chosen.Select(pair => FormattableString.Invariant($"{pair.Key}|{pair.Value.Steps}|{pair.Value.Which[0]}|{pair.Value.Which[1]}\n")))); return true; }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException) { Debug.LogWarning("[AscendantRealms] Spell choices. " + exception.Message); return false; }
        }

        internal static int Chosen(string key, int step) => key != null && Load() && chosen.TryGetValue(key, out var choice) ? choice.Which[step] : 0;
        internal static bool Open(string key, int step, int level) => level >= Levels[step] || key != null && Load() && chosen.TryGetValue(key, out var choice) && choice.Steps > step;
        internal static bool Waiting(string key, int level) => FusionGameplay.FormKind(key) != Kind.None && Enumerable.Range(0, 2).Any(step => Open(key, step, level) && Chosen(key, step) == 0);

        // Null when it was done, or why not.
        internal static string Choose(string key, int step, int which, int level)
        {
            if (!Load()) return "Your choices could not be read, so nothing was changed.";
            if (GameData.InCombat) return "Not while you are fighting.";
            if (!Open(key, step, level) || FusionGameplay.FormKind(key) == Kind.None) return $"This opens at level {Levels[step]}.";
            bool had = chosen.TryGetValue(key, out var choice);
            if (!had) chosen[key] = choice = new Choice();
            int before = choice.Which[step], steps = choice.Steps;
            choice.Which[step] = which;
            choice.Steps = Math.Max(steps, step + 1);
            if (Save()) return null;
            choice.Which[step] = before; choice.Steps = steps;
            if (!had) chosen.Remove(key);
            return "The choice could not be saved.";
        }

        // Told once, when an ability reaches a level that brings a choice.
        internal static void Levelled(string key, string name, int from, int to)
        {
            if (!Levels.Any(level => from < level && level <= to) || !Load()) return;
            var kind = FusionGameplay.FormKind(key);
            if (kind == Kind.None) return;
            // A single award can bring more than one level.
            for (int step = 0; step < 2; step++)
                if (from < Levels[step] && Levels[step] <= to && Chosen(key, step) == 0)
                    UpdateSocialLog.LogAdd($"{name} has a new choice: {Of(kind, step, 1).Name} or {Of(kind, step, 2).Name}. See Skill Rebirth in the Atlas.", "yellow");
        }

        internal static IEnumerable<string> Lines(string key)
        {
            var kind = FusionGameplay.FormKind(key);
            if (kind == Kind.None) yield break;
            for (int step = 0; step < 2; step++)
                if (Chosen(key, step) is int which && which > 0) yield return $"{Of(kind, step, which).Name}: {Of(kind, step, which).Does}";
        }

        // --- Hits -----------------------------------------------------------------------------------------------------------------

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(SpellForms), name) { priority = Priority.Last };
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.DamageMe)), prefix: Hook(nameof(BeforePhysical)), postfix: Hook(nameof(AfterPhysical)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), nameof(Character.MagicDamageMe)), prefix: Hook(nameof(BeforeMagic)), postfix: Hook(nameof(AfterMagic)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.HealMe), new[] { typeof(Spell), typeof(int), typeof(bool), typeof(bool), typeof(Character) }), prefix: Hook(nameof(BeforeNativeHeal)));
        }

        internal struct Scope { internal bool On; internal string Key; internal bool Tick; }
        private static Scope now;
        private static bool adding;
        // What deals the next hits. A null key: nothing that has a choice.
        internal static Scope Enter(string key, bool tick) { var was = now; now = new Scope { On = true, Key = key, Tick = tick }; return was; }
        internal static void Leave(Scope was) => now = was;

        private struct Mark { internal string Key; internal Kind Kind; internal int Shape, Health; internal bool Tick; }

        private static readonly Dictionary<(Character, string), (int Ticks, float At)> patience = new Dictionary<(Character, string), (int, float)>();
        internal static readonly HashSet<string> AppliedForTest = new HashSet<string>();

        internal static float Factor(Kind kind, int shape, int edge, bool tick, float health, int ticks)
        {
            float factor = 1f;
            if (kind == Kind.Strike && !tick) factor = shape == 1 ? SplitMain : shape == 2 ? WoundNow : 1f;
            else if (kind == Kind.Lasting && tick) factor = shape == 1 ? SplitMain : shape == 2 ? Mathf.Min(PatientMost, PatientFrom + PatientStep * ticks) : 1f;
            return factor * (edge == 1 ? health > HighAbove ? HighDeals : ElseDeals : edge == 2 ? health < LowBelow ? LowDeals : ElseDeals : 1f);
        }

        // By how much a hit changes, and what has to follow it.
        private static float Before(Character target, Character attacker, int damage, out Mark mark)
        {
            mark = default;
            var me = GameData.PlayerStats?.Myself;
            if (adding || damage <= 0 || target == null || target.MyStats == null || attacker == null || attacker != me || target == me || !Load() || chosen.Count == 0) return 1f;
            string key = now.On ? now.Key : FusionGameplay.FormNow(attacker);
            if (key == null || !chosen.TryGetValue(key, out var choice) || choice.Which[0] + choice.Which[1] == 0) return 1f;
            var kind = FusionGameplay.FormKind(key);
            if (kind != Kind.Strike && kind != Kind.Lasting) return 1f;
            int ticks = 0;
            if (kind == Kind.Lasting && now.Tick && choice.Which[0] == 2)
            {
                bool known = patience.TryGetValue((target, key), out var before) && Time.time - before.At < PatientMemory;
                ticks = known ? before.Ticks : 0;
                // Several parts of one tick count once.
                if (!known || Time.time - before.At > .2f) patience[(target, key)] = (ticks + 1, Time.time);
                else ticks = Math.Max(0, ticks - 1);
            }
            mark = new Mark { Key = key, Kind = kind, Shape = choice.Which[0], Health = target.MyStats.CurrentHP, Tick = now.Tick };
            AppliedForTest.Add(key);
            return Factor(kind, choice.Which[0], choice.Which[1], now.Tick, target.MyStats.CurrentHP / (float)Math.Max(1, target.MyStats.CurrentMaxHP), ticks);
        }
        internal static int Times(int amount, float factor) => factor == 1f || amount <= 0 ? amount : (int)Math.Min(2000000000d, Math.Max(1d, Math.Round(amount * (double)factor)));

        private static void BeforePhysical(Character __instance, ref int __0, Character __3, out Mark __state) => __0 = Times(__0, Before(__instance, __3, __0, out __state));
        private static void BeforeMagic(Character __instance, ref int __0, Character __3, ref int __5, out Mark __state)
        {
            float factor = Before(__instance, __3, __0, out __state);
            __0 = Times(__0, factor); __5 = Times(__5, factor);
        }
        private static void AfterPhysical(Character __instance, GameData.DamageType __2, Mark __state) => After(__instance, GameData.DamageType.Physical, __state);
        private static void AfterMagic(Character __instance, GameData.DamageType __2, Mark __state) => After(__instance, __2, __state);

        private sealed class Split { internal Character From; internal string Key; internal Vector3 At; internal GameData.DamageType Type; internal float Amount; }
        private sealed class Wound { internal Character On; internal string Key; internal GameData.DamageType Type; internal float Left, Next; internal int Ticks; }
        private static readonly List<Split> splits = new List<Split>();
        private static readonly List<Wound> wounds = new List<Wound>();
        internal static int SplitForTest, WoundForTest;
        internal static readonly List<string> NoteForTest = new List<string>();

        private static void After(Character target, GameData.DamageType type, Mark mark)
        {
            if (mark.Key == null || mark.Shape == 0 || target == null || target.MyStats == null) return;
            int lost = mark.Health - Math.Max(0, target.MyStats.CurrentHP);
            // What follows meets the twist, curse or weakness of the enemy it lands on by itself: it must not count twice.
            float met = DungeonTwists.Taken(target) * target.MyStats.AmplifyDmg;
            if (lost > 0) Follow(target, type, mark.Key, mark.Kind, mark.Shape, mark.Tick, met > .01f ? lost / met : lost);
        }

        // Nothing can be dealt inside of a hit: it waits for the next frame.
        private static void Follow(Character target, GameData.DamageType type, string key, Kind kind, int shape, bool tick, float lost)
        {
            if (shape == 1 && tick == (kind == Kind.Lasting))
            {
                var split = splits.Find(one => one.From == target && one.Key == key);
                if (split == null) splits.Add(split = new Split { From = target, Key = key, Type = type, At = target.transform.position });
                split.Amount += lost * SplitEach / SplitMain;
            }
            else if (shape == 2 && kind == Kind.Strike && !tick && target.Alive && target.MyStats.CurrentHP > 0)
            {
                var wound = wounds.Find(one => one.On == target && one.Key == key);
                if (wound == null) wounds.Add(wound = new Wound { On = target, Key = key, Next = Time.time + 1f });
                wound.Type = type; wound.Left += lost * WoundLater / WoundNow; wound.Ticks = Mathf.RoundToInt(WoundFor);
            }
        }

        // Bleeding goes through the game by a way of its own.
        internal static int Bleed(Character target, Character attacker, int amount, string key, out Action<int> after)
        {
            after = null;
            var was = Enter(key, true);
            try
            {
                float factor = Before(target, attacker, amount, out var mark);
                if (mark.Key != null) after = lost => { if (lost > 0) Follow(target, GameData.DamageType.Physical, mark.Key, mark.Kind, mark.Shape, true, lost); };
                return Times(amount, factor);
            }
            finally { Leave(was); }
        }

        private static int scene;
        private static void Forget() { splits.Clear(); wounds.Clear(); patience.Clear(); }

        internal static void Tick()
        {
            int here = SceneManager.GetActiveScene().handle;
            var me = GameData.PlayerStats?.Myself;
            if (here != scene || me == null || !me.Alive || GameData.Zoning) { scene = here; Forget(); return; }
            if (patience.Count > 40) foreach (var old in patience.Where(pair => pair.Key.Item1 == null || Time.time - pair.Value.At > PatientMemory).Select(pair => pair.Key).ToArray()) patience.Remove(old);
            if (splits.Count > 0)
            {
                var due = splits.ToArray();
                splits.Clear();
                foreach (var split in due)
                {
                    int amount = Mathf.RoundToInt(split.Amount);
                    if (amount <= 0 || NPCTable.LiveNPCs == null) continue;
                    var others = NPCTable.LiveNPCs.Where(npc => npc != null && !npc.SimPlayer && npc.CurrentAggroTarget != null).Select(npc => npc.GetComponent<Character>())
                        .Where(one => one != null && one != split.From && one.Alive && !one.Invulnerable && one.MyStats != null && !FusionGameplay.Friendly(one, me) && Vector3.Distance(one.transform.position, split.At) <= SplitReach)
                        .OrderBy(one => Vector3.Distance(one.transform.position, split.At)).Take(SplitOthers).ToArray();
                    foreach (var one in others)
                    {
                        KeystoneVisuals.Bolt(split.At + 1.1f * Vector3.up, one.transform.position + 1.1f * Vector3.up, new Color(1f, .85f, .55f), .08f);
                        SplitForTest += Deal(one, amount, split.Type, split.Key);
                    }
                }
            }
            for (int i = wounds.Count - 1; i >= 0; i--)
            {
                var wound = wounds[i];
                if (wound.On == null || !wound.On.Alive || wound.On.MyStats == null) { wounds.RemoveAt(i); continue; }
                if (Time.time < wound.Next) continue;
                wound.Next = Time.time + 1f;
                float part = wound.Left / Math.Max(1, wound.Ticks);
                wound.Left -= part; wound.Ticks--;
                if (wound.Ticks <= 0) wounds.RemoveAt(i);
                if (part >= .5f) WoundForTest += Deal(wound.On, Mathf.Max(1, Mathf.RoundToInt(part)), wound.Type, wound.Key);
            }
        }

        private static int Deal(Character one, int amount, GameData.DamageType type, string key)
        {
            int before = one.MyStats.CurrentHP;
            adding = true;
            try { BossBoons.Quietly(() => FusionGameplay.BoonHit(one, amount, type, FusionGameplay.FormName(key))); }
            finally { adding = false; }
            int lost = before - Math.Max(0, one.MyStats.CurrentHP);
            if (NoteForTest.Count < 60) NoteForTest.Add(amount + ">" + lost);
            return lost;
        }

        // --- Heals ----------------------------------------------------------------------------------------------------------------

        private static int Foes(Character me) => NPCTable.LiveNPCs == null ? 0
            : NPCTable.LiveNPCs.Count(npc => npc != null && !npc.SimPlayer && npc.CurrentAggroTarget is Character at && at != null && (at == me || at.Master == me) && !FusionGameplay.Friendly(npc.GetComponent<Character>(), me));

        internal static (float Heals, float Wards) HealFactor(int shape, int edge, float health, int foes) =>
            ((shape == 1 ? health < UrgentBelow ? UrgentGives : CalmGives : shape == 2 ? ShelterHeals : 1f) * (edge == 1 ? foes >= CrowdFrom ? CrowdGives : ElseGives : edge == 2 ? foes == 1 ? DuelGives : ElseGives : 1f),
                shape == 2 ? ShelterWard / ShelterHeals : 0f);

        internal static int Healed(string key, Character ally, int amount)
        {
            if (amount <= 0 || key == null || ally == null || ally.MyStats == null || GameData.PlayerStats?.Myself == null || !Load() || !chosen.TryGetValue(key, out var choice)
                || choice.Which[0] + choice.Which[1] == 0 || FusionGameplay.FormKind(key) != Kind.Mend) return amount;
            AppliedForTest.Add(key);
            var stats = ally.MyStats;
            var (heals, wards) = HealFactor(choice.Which[0], choice.Which[1], stats.CurrentHP / (float)Math.Max(1, stats.CurrentMaxHP), choice.Which[1] > 0 ? Foes(GameData.PlayerStats.Myself) : 0);
            int healed = Times(amount, heals);
            // Only what really heals also shields.
            if (wards > 0f) FusionGameplay.FormWard(ally, Mathf.RoundToInt(Math.Min(healed, Math.Max(0, stats.CurrentMaxHP - stats.CurrentHP)) * wards), Mathf.RoundToInt(stats.CurrentMaxHP * ShelterMost), FusionGameplay.FormName(key));
            return healed;
        }

        private static void BeforeNativeHeal(Stats __instance, Spell __0, ref int __1, bool __3, Character __4)
        {
            if (__3 || __4 == null || __4 != GameData.PlayerStats?.Myself || __0 == null || __0.WornEffect || __instance == null) return;
            __1 = Healed(FusionGameplay.FormHealKey(__0, __4), __instance.Myself, __1);
        }

        // --- For the live test ----------------------------------------------------------------------------------------------------

        internal static void SetForTest(string key, int first, int second)
        {
            Load();
            chosen.Clear(); Forget();
            SplitForTest = WoundForTest = 0;
            if (key != null) { var choice = new Choice { Steps = 2 }; choice.Which[0] = first; choice.Which[1] = second; chosen[key] = choice; }
        }
        internal static void ReloadForTest() { path = null; Load(); }
        internal static bool SaveForTest() => Load() && Save();
    }

    internal sealed partial class FusionGameplay
    {
        private static readonly Dictionary<string, SpellForms.Kind> formKinds = new Dictionary<string, SpellForms.Kind>(StringComparer.Ordinal);
        private static Stats formOwner;

        internal static SpellForms.Kind FormKind(string key)
        {
            if (key == null) return SpellForms.Kind.None;
            if (formOwner != GameData.PlayerStats) { formOwner = GameData.PlayerStats; formKinds.Clear(); }
            if (formKinds.TryGetValue(key, out var known)) return known;
            var found = FindFormKind(key);
            return found == null ? SpellForms.Kind.None : formKinds[key] = found.Value;
        }

        private static SpellForms.Kind? FindFormKind(string key)
        {
            SpellForms.Kind From((bool DirectDamage, bool DamageTicks, bool DirectHeal, bool HealTicks) does) => does.DirectDamage ? SpellForms.Kind.Strike : does.DamageTicks ? SpellForms.Kind.Lasting
                : does.DirectHeal || does.HealTicks ? SpellForms.Kind.Mend : SpellForms.Kind.None;
            if (IsPaladinSkillKey(key))
            {
                var skill = PaladinNativeSkillFromKey(key);
                return skill != null && RebirthableSkill(skill) ? SpellForms.Kind.Strike : SpellForms.Kind.None;
            }
            if (TryReaverMasteryKey(key, out var reaver))
            {
                var info = ReaverArts[(int)reaver];
                // These live by what they leave behind.
                if (reaver is ReaverArt.WeaveOfRuin or ReaverArt.MutualTorment) return SpellForms.Kind.Lasting;
                return info.Role == ReaverRole.Warden || info.Range < 0f ? SpellForms.Kind.None : SpellForms.Kind.Strike;
            }
            if (DecodePaladin(key, "paladin_", out var art)) return active == null ? (SpellForms.Kind?)null : From(MasteryEffects(active.PaladinSpell(art), false, 0, 0));
            if (TryKeystoneMasteryKey(key, out int branch, out int node))
                return node < 18 || node > 19 || EndStars[branch, node - 18] == Ability.Summon || IsRebirthRescue(branch, node) ? SpellForms.Kind.None : From(MasteryEffects(active?.KeystoneSpell(branch, node), true, branch, node));
            // A learned spell. Until the spells are loaded there is no telling.
            var spell = GameData.PlayerStats?.Myself?.MySpells?.KnownSpells?.FirstOrDefault(one => one != null && MasteryKey(one) == key);
            if (spell == null) return null;
            if (spell.WornEffect || IsNativeSummon(spell) || DungeonLoot.IsProc(spell) || IsTravelSpell(spell) || RestoresMana(spell)) return SpellForms.Kind.None;
            if (IsDamageSpell(spell) && !DealsNoDamage(spell)) return From(MasteryEffects(spell, false, 0, 0));
            return IsHealingSpell(spell) ? SpellForms.Kind.Mend : SpellForms.Kind.None;
        }

        internal static string FormName(string key) => MasterySpellName(key) ?? "Spell";

        // The learned spell or skill of the player's own that is striking right now.
        internal static string FormNow(Character attacker)
        {
            var game = active;
            if (game == null || game.addedDamage || game.periodicHitDepth > 0) return null;
            var frame = game.resolver;
            if (frame != null) return frame.IsPlayerCast && !frame.ItemProc && frame.Caster == attacker && IsDamageSpell(frame.Spell) ? MasteryKey(frame.Spell) : null;
            return physicalSkillInUse != null && physicalSkillUser == attacker && RebirthableSkill(physicalSkillInUse) ? PaladinNativeSkillKey(physicalSkillInUse) : null;
        }

        internal static string FormTickKey(StatusEffect effect, Character source)
        {
            var game = active;
            if (game == null || source == null || source != GameData.PlayerStats?.Myself || effect?.Effect == null || effect.Effect.WornEffect || game.itemStatuses.TryGetValue(effect, out _)) return null;
            return MasteryKey(game.ledger == null ? effect.Effect : game.OriginOf(effect, game.ledger) ?? effect.Effect);
        }

        internal static string FormHealKey(Spell spell, Character caster)
        {
            var frame = active?.resolver;
            return frame != null && frame.ItemProc || DungeonLoot.IsProc(spell) ? null : MasteryAwardKey(frame, caster, spell);
        }

        // Beside a ward that is there: it only ever adds, and never past the cap.
        internal static void FormWard(Character ally, int amount, int most, string name)
        {
            if (active == null || ally == null || amount <= 0) return;
            int standing = active.barriers.TryGetValue(ally, out var ward) && ward.Expires > Time.time ? ward.Amount : 0;
            if (standing < most) active.Ward(ally, Math.Min(most, standing + amount), 15f, scaleBuff: false, spellName: name);
        }

        // --- For the live test
        internal static (string Key, string Name, SpellForms.Kind Kind)[] FormsForTest() =>
            RebirthSkills(GameData.PlayerStats).Select(one => (one.Key, one.Spell.SpellName, FormKind(one.Key))).ToArray();
        internal static bool FormHealForTest(string key, Character ally, int amount) => Heal(ally, amount, masteryKey: key);
    }
}
