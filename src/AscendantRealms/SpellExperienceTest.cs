using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // spellxp=1 in the live test: really cast every spell that trades health for mana, and every Reaver
    // keystone, and see that each earns spell XP and can be rebirthed.
    internal sealed partial class FusionGameplay
    {
        // Saves from when a rebirth began at level 1 keep every level they had, and new rebirths begin at 0.
        private static void SavedRebirths(Action<string> log, Action<bool, string> Check)
        {
            string file = System.IO.Path.Combine(Application.temporaryCachePath, "ascendant-rebirth-check.txt");
            const string old = "AscendantRealms spell mastery v15", max = "spell_max", none = "spell_none", some = "spell_some", mid = "spell_mid", plain = "spell_plain";
            const int full = 144675000, start = 20000;
            try
            {
                foreach (var (state, times) in new[] { ("0\t0\t0", 1), ("2\t1\t0", 0), ("1\t1\t0", 3) })
                {
                    string tail = $"\t37500\t0\t30000\t{times}\t0\t25000", which = $"{state.Split('\t')[0]} character and {times} spell rebirths";
                    System.IO.File.WriteAllLines(file, new[] { old, state, $"{max}\t{full - start}{tail}", $"{none}\t0{tail}", $"{some}\t1000{tail}", $"{mid}\t114015000{tail}" });
                    var book = new SpellMasteryBook(file);
                    string Read() => $"{book.Progress(max).Level}/{book.Progress(none).Level}/{book.Progress(some).Level}, {book.ExperienceToNextLevel(mid, 49)} left";
                    string expected = $"50/0/1, {full - start - 114015000} left";
                    Check(Read() == expected && book.BankedPower(none) == 37.5f, $"old save, {which}: {Read()}");
                    book.AwardPrecise(none, 5000);
                    for (int i = 0; i < 2; i++) { book.Flush(); book = new SpellMasteryBook(file); }
                    Check(System.IO.File.ReadAllLines(file)[0].EndsWith("v16") && Read() == expected && book.ExperienceToNextLevel(none, 49) == full - 5000, $"converted once only: {Read()}");
                }
                System.IO.File.WriteAllLines(file, new[] { old, "0\t0\t0", $"{plain}\t114015000\t0\t0\t0\t0\t0\t0" });
                var fresh = new SpellMasteryBook(file);
                Check(fresh.ExperienceToNextLevel(plain, 49) == full - 114015000, "a spell never rebirthed is unchanged");
                fresh.AwardPrecise(plain, full);
                int power = fresh.RunPower(plain);
                Check(fresh.RebirthSkill(plain, useScroll: false) && fresh.Progress(plain).Level == 0 && fresh.RunPower(plain) == 0 && fresh.BankedPower(plain) == power / 2f, "a rebirth starts at level 0 and banks half");
                Check(!fresh.AwardPrecise(plain, start - 1) && fresh.Progress(plain).Level == 0 && fresh.AwardPrecise(plain, 1) && fresh.Progress(plain).Level == 1 && fresh.RunPower(plain) == 1, "level 1 is earned and counts");
                fresh.AwardPrecise(plain, full);
                fresh.Flush();
                fresh = new SpellMasteryBook(file);
                Check(fresh.Progress(plain).Level == 50, "and it reaches 50 again");
                bool reset = fresh.BeginCharacterReset();
                fresh.FinishCharacterReset();
                fresh = new SpellMasteryBook(file);
                Check(reset && fresh.Progress(plain).Level == 0 && fresh.Progress("spell_new").Level == 0, "a character rebirth starts every spell at 0");
            }
            finally { foreach (string left in new[] { file, file + ".lock" }) if (System.IO.File.Exists(left)) System.IO.File.Delete(left); }
        }

        // Costs paid in health need a character that can be hurt. Nobody else may hurt it meanwhile: an enemy once killed it halfway.
        private static bool OnlyOwnHits(Character __instance, object[] __args, ref int __result)
        {
            if (__instance != GameData.PlayerStats?.Myself || !__args.OfType<Character>().Any(other => other != null && other != __instance)) return true;
            __result = 0;
            return false;
        }

        internal static IEnumerable<object> SpellExperienceSteps(Stats player, string scene, Action<string> log, Action<bool, string> Check, HarmonyLib.Harmony harmony)
        {
            var game = active;
            var caster = player.Myself;
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && !one.Invulnerable && one.MyStats.CurrentMaxHP > 0).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).FirstOrDefault();
            Check(foe != null && game?.currentMastery != null, "an enemy and spell XP to test with");
            if (foe == null || game?.currentMastery == null) yield break;
            SavedRebirths(log, Check);
            var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
            int Left(string key) => game.currentMastery.ExperienceToNextLevel(key, SpellMasteryBook.MaxLevel - 1);
            void Ready(bool full = false)
            {
                var at = caster.transform.position + caster.transform.forward * 3f;
                if (agent == null || !agent.enabled || !agent.Warp(at)) foe.transform.position = at;
                foe.MyStats.CurrentMaxHP = foe.MyStats.CurrentHP = 5000000;
                player.CurrentHP = full ? player.CurrentMaxHP : player.CurrentMaxHP * 3 / 4;
                player.CurrentMana = full ? player.GetCurrentMaxMana() : player.GetCurrentMaxMana() / 2;
                GameData.PlayerControl.CurrentTarget = foe;
                game.masteryCreditWindows.Clear();
                Physics.SyncTransforms();
            }
            foreach (string hit in new[] { "DamageMe", "MagicDamageMe" })
                harmony.Patch(HarmonyLib.AccessTools.DeclaredMethod(typeof(Character), hit),
                    prefix: new HarmonyLib.HarmonyMethod(typeof(FusionGameplay), nameof(OnlyOwnHits)) { priority = HarmonyLib.Priority.First });
            bool safe = caster.Invulnerable;
            caster.Invulnerable = true;
            // Spells above the character's level cannot be started.
            int level = player.Level;
            player.Level = 35;
            foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(one => RestoresMana(one) && SpellConstellations.IsForClass(one, player.CharacterClass)))
                log($"  {spell.SpellName}: " + string.Join(", ", typeof(Spell).GetFields().Where(field => field.FieldType.IsPrimitive && !Equals(field.GetValue(spell), Activator.CreateInstance(field.FieldType))).Select(field => $"{field.Name} {field.GetValue(spell)}")));
            // The highest ones cost more health than this character has.
            var costs = GameData.SpellDatabase.SpellDatabase.Where(one => RestoresMana(one) && one.CasterHealing < -200).ToDictionary(one => one, one => one.CasterHealing);
            foreach (var spell in costs.Keys) spell.CasterHealing = -100;
            // A maxed spell cannot show a gain.
            void Room(string key) { if (Left(key) <= 0) game.currentMastery.RebirthSkill(key, useScroll: true); }
            float pace = Time.timeScale;
            Time.timeScale = 3f;
            var spells = GameData.SpellDatabase.SpellDatabase.Where(one => one != null && !one.WornEffect && !IsNativeSummon(one) && !one.CharmTarget && SpellConstellations.IsForClass(one, player.CharacterClass))
                .GroupBy(MasteryKey).Select(group => group.First()).ToArray();
            bool Converts(Spell spell) => spell.Type == Spell.SpellType.Heal && spell.MyDamageType == GameData.DamageType.Magic;
            var earned = new List<string>();
            foreach (var (spell, full) in spells.Where(Converts).Select(one => (one, false)).Concat(spells.Where(one => Converts(one) && one.CasterHealing < 0).Select(one => (one, true))))
            {
                float quiet = Time.realtimeSinceStartup + 4f;
                while (caster.MySpells.isCasting() && Time.realtimeSinceStartup < quiet) yield return null;
                Ready(full);
                bool friendly = Converts(spell) || IsHealingSpell(spell) && !IsDamageSpell(spell) || IsDefensiveSpell(spell) || spell.Type == Spell.SpellType.Beneficial;
                string key = MasteryKey(spell);
                Room(key);
                // An invulnerable character pays no health, and the game lets it absorb its own spells.
                caster.Invulnerable = false;
                int before = Left(key), health = player.CurrentHP, mana = player.CurrentMana;
                bool started = caster.MySpells.StartSpell(spell, friendly ? player : foe.MyStats);
                // At a higher speed the game can end a long cast before its effect. Regeneration may not refill the mana meanwhile.
                Time.timeScale = spell.SpellChargeTime > 60f ? 1f : 3f;
                float until = Time.realtimeSinceStartup + 3f + spell.SpellChargeTime / 60f;
                float began = Time.time, ended = 0f;
                int jump = 0, last = mana;
                while (Time.realtimeSinceStartup < until && Left(key) == before)
                {
                    if (caster.MySpells.isCasting()) { if (player.CurrentMana - last < 700) player.CurrentMana = mana; } else if (ended == 0f) ended = Time.time;
                    jump = Math.Max(jump, player.CurrentMana - last);
                    last = player.CurrentMana;
                    yield return null;
                }
                int gain = before - Left(key);
                string line = $"{spell.SpellName}{(full ? " at full mana" : "")} ({spell.Type} {spell.MyDamageType}, started {started}) +{gain / (float)SpellMasteryBook.ExperiencePrecision:0.##} XP";
                if (gain > 0) earned.Add(line);
                if (!Converts(spell)) continue;
                log($"  {line}; health {health} -> {player.CurrentHP}, mana {mana} -> {player.CurrentMana}; charged {(ended > 0f ? ended - began : -1f):0.0} s of {spell.SpellChargeTime / 60f:0.0}, largest mana gain {jump}, health now {player.CurrentHP}, combat {GameData.InCombat}, stunned {player.Stunned}");
                Check(gain > 0, $"{spell.SpellName}{(full ? " at full mana" : "")} earns spell XP");
                if (full) continue;
                // Levels make it restore more.
                float power = game.MasteryPower(key);
                game.currentMastery.AwardPrecise(key, 200000 * SpellMasteryBook.ExperiencePrecision);
                float grown = game.MasteryPower(key);
                Ready();
                int start = player.CurrentMana;
                caster.MySpells.StartSpell(spell, player);
                until = Time.realtimeSinceStartup + 9f;
                while (Time.realtimeSinceStartup < until && caster.MySpells.isCasting()) yield return null;
                yield return new WaitForSecondsRealtime(1f);
                log($"    mastery level {game.MasteryLevel(key)}, power {power:0.##} -> {grown:0.##}: mana {start} -> {player.CurrentMana}; {string.Join(" · ", MasteryHoverLines(spell, player))}");
            }
            log($"  {earned.Count} spells earn XP: {string.Join("; ", earned)}");
            caster.Invulnerable = true;
            foreach (var cost in costs) cost.Key.CasterHealing = cost.Value;
            if (ReaverActive)
            {
                var silent = new List<string>();
                foreach (ReaverArt art in Enum.GetValues(typeof(ReaverArt)))
                {
                    Ready();
                    Array.Clear(game.reaverCooldowns, 0, game.reaverCooldowns.Length);
                    game.reaverSouls = MaxSouls;
                    game.reaverGlobalUntil = 0f;
                    player.CurrentMana = player.GetCurrentMaxMana();
                    var info = ReaverArts[(int)art];
                    var owned = game.worldroot.CurrentAtlas.Owned;
                    bool had = owned[info.Branch, info.Node];
                    owned[info.Branch, info.Node] = true;
                    Room(ReaverMasteryKey(art));
                    int before = Left(ReaverMasteryKey(art));
                    bool cast;
                    try { cast = game.CastReaverArt(art); }
                    finally { owned[info.Branch, info.Node] = had; }
                    int gain = before - Left(ReaverMasteryKey(art));
                    if (art == ReaverArt.DarkRitual) log($"  keystone Dark Ritual: cast {cast} {game.Status}, +{gain / (float)SpellMasteryBook.ExperiencePrecision:0.##} XP");
                    if (gain <= 0) silent.Add($"{ReaverArtName(art)} (cast {cast} {game.Status})");
                    yield return new WaitForSecondsRealtime(.15f);
                }
                Check(silent.Count == 0, $"every Reaver keystone earns spell XP ({string.Join("; ", silent)})");
            }
            Time.timeScale = pace;
            caster.Invulnerable = safe;
            player.Level = level;

            // Damageless "damage" spells are taunts: their levels shorten them, and a rebirth keeps some of that.
            var taunts = GameData.SpellDatabase.SpellDatabase.Where(spell => spell != null && !spell.WornEffect && DealsNoDamage(spell)).ToArray();
            log("  without damage: " + string.Join("; ", taunts.Select(spell => $"{spell.SpellName} ({(IsUtilitySpell(spell) ? "utility" : "other")}, taunt {spell.TauntSpell}, jolt {spell.JoltSpell})")));
            foreach (var odd in taunts.Where(spell => !spell.TauntSpell))
                log($"  {odd.SpellName}: {string.Join(", ", typeof(Spell).GetFields().Where(field => field.GetValue(odd) is object value && !(value is int zero && zero == 0) && !(value is float none && none == 0f) && !(value is bool off && !off)).Select(field => field.Name + " " + field.GetValue(odd)))}");
            if (IsPaladin(player))
            {
                player.Level = 35;
                var stats = foe.MyStats;
                // Rank 10 and its star, in memory only.
                var ranks = (Dictionary<string, (int Rank, int Copies)>)HarmonyLib.AccessTools.Field(typeof(FusionLedger), "entries").GetValue(game.ledger);
                foreach (string name in new[] { "Lunar Madness", "Glimpse of Truth", "Impending Doom", "Moonlit Frenzy" })
                {
                    var spell = taunts.FirstOrDefault(one => one.SpellName == name);
                    string key = MasteryKey(spell);
                    game.currentMastery.RebirthSkill(key, useScroll: true);
                    float usual = 3f, slow = UtilityIndividualRecovery(usual, spell, player);
                    int had = Left(key), gain = 0;
                    bool started = false;
                    string line = SpellKey(spell);
                    var route = SpellConstellations.For(spell);
                    var stars = game.worldroot.CurrentAtlas.Owned;
                    bool star = stars[route.Branch, route.Node], ranked = ranks.TryGetValue(line, out var rankBefore);
                    ranks[line] = (10, 0);
                    stars[route.Branch, route.Node] = true;
                    game.paladinSunders.Remove(foe);
                    for (int tries = 0; tries < 8 && gain <= 0; tries++)
                    {
                        Ready();
                        // Rank 10 costs more than this character holds.
                        player.CurrentMana = 5000;
                        GameData.PlayerControl.CurrentTarget = foe;
                        started = caster.MySpells.StartSpell(spell, stats);
                        float until = Time.time + 6f;
                        while (caster.MySpells.isCasting() && Time.time < until) yield return null;
                        yield return new WaitForSecondsRealtime(.3f);
                        gain = had - Left(key);
                    }
                    bool sundered = game.HasSunder(foe);
                    stars[route.Branch, route.Node] = star;
                    if (ranked) ranks[line] = rankBefore; else ranks.Remove(line);
                    Check(sundered, $"{name}: its rank perks work on a real cast (Sunder)");
                    game.currentMastery.AwardPrecise(key, int.MaxValue / 2);
                    float quick = UtilityIndividualRecovery(usual, spell, player);
                    string offered = string.Join(" · ", SkillRebirthGains(spell, player));
                    bool done = game.currentMastery.RebirthSkill(key, useScroll: false);
                    float kept = UtilityIndividualRecovery(usual, spell, player);
                    Check(gain > 0 && offered.Length > 0 && done && quick < kept && kept < slow,
                        $"{name}: earns XP ({gain}), offers {offered}, recovery {slow:0.###}s, {quick:0.###}s at level 50, {kept:0.###}s after the rebirth; started {started}, mana {player.CurrentMana}");
                }
                player.Level = level;
            }

            // Everything the Skill Rebirth page can list has something to bank at level 50, or its button stays grey.
            bool atlas = !ReaverActive;
            var page = RebirthSkills(player).Select(entry => entry.Spell).Concat(spells.Where(spell => MasteryKey(spell) != null))
                .Concat(ReaverActive ? Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().Select(game.ReaverSpell) : Enumerable.Empty<Spell>())
                .GroupBy(MasteryKey).Select(group => group.First()).ToArray();
            var stuck = new List<string>();
            foreach (var spell in page)
            {
                game.currentMastery.AwardPrecise(MasteryKey(spell), int.MaxValue / 2);
                // A pure cure has nothing that mastery could raise.
                if (!SkillRebirthGains(spell, player).Any() && spell.SpellName != "Antidote") stuck.Add(spell.SpellName);
            }
            log($"  {page.Length} spells and skills for the Skill Rebirth page");
            Check(stuck.Count == 0, $"each can be rebirthed at level 50 ({string.Join("; ", stuck)})");
            // Every keystone really rebirths: for free at 50, and with a scroll below it.
            GameData.InCombat = false;
            var board = game.worldroot.CurrentAtlas.Owned;
            var had50 = (bool[,])board.Clone();
            var spent = (List<(int Branch, int Node)>)HarmonyLib.AccessTools.Field(typeof(GrandAtlas), "allocations").GetValue(game.worldroot.CurrentAtlas);
            var spentBefore = spent.ToArray();
            foreach (var one in AllKeystones()) { if (!board[one.Branch, one.Node]) spent.Add((one.Branch, one.Node)); board[one.Branch, one.Node] = true; }
            int scrolls = RebirthScrollCount(GameData.PlayerInv);
            var bag = GameData.PlayerInv.StoredSlots.First(one => one != null && one.MyItem == GameData.PlayerInv.Empty);
            var failed = new List<string>();
            var keystones = RebirthSkills(player).Where(entry => IsKeystoneSpell(entry.Spell) || IsReaverKeystoneSpell(entry.Spell) || DecodePaladin(entry.Spell.Id, PaladinSpellPrefix, out _)).ToArray();
            foreach (var entry in keystones)
                foreach (bool scroll in new[] { false, true })
                {
                    while (GameData.Zoning) yield return null;
                    // Not a wait: an enemy nearby starts combat again every frame.
                    GameData.InCombat = false;
                    long round = game.currentMastery.SkillRebirths(entry.Key);
                    float bank = game.currentMastery.BankedPower(entry.Key) + game.currentMastery.BankedUtilityPower(entry.Key);
                    game.currentMastery.AwardPrecise(entry.Key, scroll ? 3000 * SpellMasteryBook.ExperiencePrecision : int.MaxValue / 2);
                    int at = game.MasteryLevel(entry.Key);
                    bool offers = SkillRebirthGains(entry.Spell, player).Any();
                    if (scroll) { scrolls = RebirthScrollCount(GameData.PlayerInv); bag.MyItem = game.SkillRebirthScroll(); bag.Quantity = 1; }
                    bool done = game.RebirthSkill(player, entry.Key, round, out string told);
                    if (!done && scroll && File.Exists(SkillRebirthPath(player)))
                    {
                        // Windows sometimes still holds the game's previous save when they follow each other this fast.
                        // The rebirth must then finish by itself.
                        float began = Time.realtimeSinceStartup;
                        while (File.Exists(SkillRebirthPath(player)) && Time.realtimeSinceStartup - began < 10f) { GameData.InCombat = false; yield return null; }
                        done = !File.Exists(SkillRebirthPath(player)) && game.currentMastery.SkillRebirths(entry.Key) == round + 1;
                        log($"  {entry.Spell.SpellName}: the save was held, finished by itself {done} after {Time.realtimeSinceStartup - began:0.0} s");
                    }
                    float after = game.currentMastery.BankedPower(entry.Key) + game.currentMastery.BankedUtilityPower(entry.Key);
                    if (!offers || !done || (at == 50) == scroll || at < 5 || game.MasteryLevel(entry.Key) != 0 || after <= bank || scroll && RebirthScrollCount(GameData.PlayerInv) != scrolls)
                        failed.Add($"{entry.Spell.SpellName} {(scroll ? "scroll" : "free")} from {at}: offers {offers}, done {done}, bank {bank} -> {after}, {told}");
                    if (scroll && bag.MyItem != GameData.PlayerInv.Empty) { bag.MyItem = GameData.PlayerInv.Empty; bag.Quantity = 1; }
                }
            Array.Copy(had50, board, board.Length);
            spent.Clear();
            spent.AddRange(spentBefore);
            Check(keystones.Length == 40 && failed.Count == 0, $"all {keystones.Length} keystones rebirth, free and by scroll ({string.Join("; ", failed.Take(8))})");
            if (atlas)
            {
                // There is no Paladin in the test profile. Only free rebirths here, since a scroll saves the character.
                var own = player.CharacterClass;
                var blocked = new List<string>();
                try
                {
                    player.CharacterClass = GameData.ClassDB.Paladin;
                    // The class has a progress file of its own.
                    game.GetLedger(player);
                    foreach (PaladinArt art in PaladinAvailableArts)
                    {
                        var spell = game.PaladinSpell(art);
                        string key = MasteryKey(spell);
                        game.currentMastery.AwardPrecise(key, int.MaxValue / 2);
                        bool offers = SkillRebirthGains(spell, player).Any();
                        float bank = game.currentMastery.BankedPower(key) + game.currentMastery.BankedUtilityPower(key);
                        bool done = game.currentMastery.RebirthSkill(key, useScroll: false);
                        if (!offers || !done || game.MasteryLevel(key) != 0 || game.currentMastery.BankedPower(key) + game.currentMastery.BankedUtilityPower(key) <= bank)
                            blocked.Add($"{PaladinArtName(art)} offers {offers}, done {done}");
                    }
                }
                finally { player.CharacterClass = own; game.GetLedger(player); }
                Check(blocked.Count == 0, $"all {PaladinAvailableArts.Count()} Paladin keystones rebirth ({string.Join("; ", blocked)})");
            }
            // No spell is ever shown by its id, whether or not the game can find it.
            var raw = EnchantableSpells().Select(spell => spell.Id).Concat(Enum.GetValues(typeof(ReaverArt)).Cast<ReaverArt>().Select(art => ReaverSpellPrefix + (int)art))
                .Concat(PaladinAvailableArts.Select(art => PaladinSpellPrefix + (int)art)).Concat(AllKeystones().Select(one => KeystoneSpellId(one.Branch, one.Node))).Concat(new[] { "ar_reaver_99", "987654321" })
                .Select(id => (id, Text: EquipmentEnchantments.DescribeTertiary(id, 5))).Where(one => one.Text.Contains("ar_") || one.Text.Contains(one.id)).ToArray();
            Check(raw.Length == 0 && EquipmentEnchantments.DescribeTertiary("ar_reaver_21", 5).Contains("Wither"), $"spell names, never ids: {EquipmentEnchantments.DescribeTertiary("ar_reaver_21", 5)} ({string.Join("; ", raw.Take(5).Select(one => one.Text))})");
            Check(EnchantableSpells().All(spell => !DecodeReaver(spell.Id, out var art) || ReaverArts[(int)art].Power > 0), "only keystones that deal damage can be rolled");
            if (atlas) yield break;
            // Dark Ritual, the game's own and the keystone.
            var ritual = GameData.SpellDatabase.SpellDatabase.First(one => one != null && one.SpellName == "Dark Ritual" && RestoresMana(one));
            int most = player.GetCurrentMaxMana();
            Check(NativeManaRestore(ritual, player, ritual.Mana) == Math.Max(ritual.Mana, Pct(most, DarkRitualManaPercent)), $"Dark Ritual restores {NativeManaRestore(ritual, player, ritual.Mana)} of {most} mana");
            string ritualKey = MasteryKey(ritual);
            int extra = ManaMasteryBonus(player, ritual);
            game.currentMastery.AwardPrecise(ritualKey, 1);
            while (game.MasteryLevel(ritualKey) > 0) if (!game.currentMastery.RebirthSkill(ritualKey, useScroll: true)) break;
            float banked = game.MasteryPower(ritualKey);
            game.currentMastery.AwardPrecise(ritualKey, 20 * SpellMasteryBook.ExperiencePrecision);
            Check(Mathf.Abs(MasteryBonus(game.MasteryPower(ritualKey) - banked, true, false) - 2f) < .01f, $"and its first level adds {MasteryBonus(game.MasteryPower(ritualKey) - banked, true, false)} mana (was +{extra})");
            log("  " + string.Join(" | ", MasteryHoverLines(ritual, player).Concat(NativeSpellValues(ritual, 0, player))));
            // The real thing, on Event Horizon.
            var horizon = ReaverArt.EventHorizon;
            string horizonKey = ReaverMasteryKey(horizon);
            var spot = ReaverArts[(int)horizon];
            bool learned = game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node];
            game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node] = true;
            GameData.InCombat = false;
            game.currentMastery.AwardPrecise(horizonKey, int.MaxValue / 2);
            float bankBefore = game.currentMastery.BankedPower(horizonKey);
            long times = game.currentMastery.SkillRebirths(horizonKey);
            log("  Event Horizon banks: " + string.Join(" · ", SkillRebirthGains(game.ReaverSpell(horizon), player)));
            Check(RebirthSkills(player).Any(entry => entry.Key == horizonKey), "Event Horizon is on the page");
            Check(ReadyForSkillRebirth(player), "out of combat with an empty cursor");
            bool reborn = game.RebirthSkill(player, horizonKey, times, out string answer);
            log($"  {answer} Bank {bankBefore} -> {game.currentMastery.BankedPower(horizonKey)}; {string.Join(" · ", MasteryBreakdown(game.ReaverSpell(horizon), player).Banked)}");
            Check(reborn && game.MasteryLevel(horizonKey) == 0 && game.currentMastery.RunPower(horizonKey) == 0 && game.currentMastery.SkillRebirths(horizonKey) == times + 1 && game.currentMastery.BankedPower(horizonKey) > bankBefore + 10f, "Event Horizon rebirths to level 0 and keeps its bank");
            game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node] = learned;
        }
    }
}
