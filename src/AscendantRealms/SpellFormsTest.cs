using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // forms=1 in the live test: the spell choices on real hits and heals, and what a kill writes into the bestiary.
    internal static class SpellFormsTest
    {
        private static object Wait(float seconds) => new WaitForSecondsRealtime(seconds);
        private static void Shot(string home, string name) => ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-forms-{name}.png"));

        internal static IEnumerable<object> Steps(string scene, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = EnemyCamps.Paused = Nemesis.Paused = WindUps.Paused = DangerSpells.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            me.Invulnerable = true;
            yield return Wait(2f);
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();

            // --- On paper: what a choice is worth over a whole fight, from full health to none
            float Worth(SpellForms.Kind kind, int shape, int edge, bool tick, int hits)
            {
                float sum = 0f;
                for (int i = 0; i < hits; i++) sum += SpellForms.Factor(kind, shape, edge, tick, 1f - (i + .5f) / hits, i);
                return sum / hits;
            }
            float high = Worth(SpellForms.Kind.Strike, 0, 1, false, 100), low = Worth(SpellForms.Kind.Strike, 0, 2, false, 100);
            Check(Math.Abs(high - 1f) < .03f && Math.Abs(low - 1f) < .03f, $"Opening and Finishing come to the same over a fight ({high:0.000}, {low:0.000})");
            float alone = SpellForms.SplitMain, three = alone + 2 * SpellForms.SplitEach, wound = SpellForms.WoundNow + SpellForms.WoundLater;
            Check(alone < 1f && three <= 1.16f && wound <= 1.11f, $"Sweeping: {alone:0.00} on one, {three:0.00} on three. Wounding: {wound:0.00} if it lasts, {SpellForms.WoundNow:0.00} if not");
            log($"  Patient: {string.Join(", ", new[] { 4, 6, 8, 12 }.Select(ticks => $"{ticks} ticks {Worth(SpellForms.Kind.Lasting, 2, 0, true, ticks):0.00}"))}");

            // --- What has a choice
            var forms = FusionGameplay.FormsForTest();
            foreach (var group in forms.GroupBy(one => one.Kind)) log($"  {group.Key}: {string.Join(", ", group.Select(one => one.Name))}");
            Check(forms.Any(one => one.Kind == SpellForms.Kind.Strike), $"{forms.Count(one => one.Kind != SpellForms.Kind.None)} of {forms.Length} abilities have choices");

            // --- Real hits
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                // An elite's curse would change what each of them takes.
                .Where(one => one != null && one.Alive && one.MyStats != null && !one.Invulnerable && !Champions.IsChampion(one)).OrderByDescending(one => one.MyStats.CurrentMaxHP).Take(3).ToArray();
            Check(foes.Length == 3, "three enemies");
            if (foes.Length < 3) yield break;
            void Gather()
            {
                for (int i = 0; i < 3; i++)
                {
                    var at = me.transform.position + me.transform.forward * 3f + me.transform.right * (i - 1) * 1.6f;
                    var agent = foes[i].GetComponent<UnityEngine.AI.NavMeshAgent>();
                    if (agent != null && agent.isOnNavMesh) agent.Warp(at); else foes[i].transform.position = at;
                    foes[i].MyNPC.ForceAggroOn(me);
                    foes[i].MyStats.CurrentHP = foes[i].MyStats.CurrentMaxHP;
                }
            }
            Gather();
            yield return Wait(.6f);
            var strike = forms.First(one => one.Kind == SpellForms.Kind.Strike);
            // Without resistances, a hit is worth the same every time.
            void Bare() { foreach (string resist in new[] { "CurrentMR", "CurrentER", "CurrentPR", "CurrentVR" }) foreach (var one in foes) HarmonyLib.AccessTools.Field(typeof(Stats), resist).SetValue(one.MyStats, 0); }
            BossBoons.ExactForTest = true;
            var hits = new int[3];
            var sums = new Dictionary<int, (long Main, long Others, long Later)>();
            foreach (int shape in new[] { 0, 1, 2 })
            {
                SpellForms.SetForTest(strike.Key, shape, 0);
                long main = 0;
                int size = Math.Max(40, foes.Min(one => one.MyStats.CurrentMaxHP) / 200), landed = 0;
                SpellForms.NoteForTest.Clear();
                for (int i = 0; i < 30; i++)
                {
                    if (i % 6 == 0) Gather();
                    Bare();
                    int before = foes[1].MyStats.CurrentHP;
                    var was = SpellForms.Enter(strike.Key, false);
                    try { foes[1].MagicDamageMe(size, true, GameData.DamageType.Magic, me, 0f, size); } finally { SpellForms.Leave(was); }
                    main += before - foes[1].MyStats.CurrentHP;
                    if (before > foes[1].MyStats.CurrentHP) landed++;
                    yield return null;
                }
                // The wound needs its eight seconds, and a living enemy.
                for (float end = Time.time + 9f; shape == 2 && Time.time < end;) { Gather(); Bare(); yield return null; }
                yield return null;
                log($"  {landed} of 30 hits of {size} landed; {string.Join(" ", SpellForms.NoteForTest.Take(40))}");
                hits[shape] = landed;
                sums[shape] = (main, SpellForms.SplitForTest, SpellForms.WoundForTest);
                log($"  {(shape == 0 ? "as it was" : SpellForms.Of(SpellForms.Kind.Strike, 0, shape).Name)}: {main} on the target, {SpellForms.SplitForTest} on two others, {SpellForms.WoundForTest} over time");
            }
            // An enemy of a Heroic Tier shrugs some hits off, so what one that landed is worth is compared.
            double one0 = sums[0].Main / (double)Math.Max(1, hits[0]);
            double Share(long sum, int shape) => sum / one0 / Math.Max(1, hits[shape]);
            Check(sums[0].Others == 0 && sums[0].Later == 0, "without a choice nothing is added");
            log($"  worth: Sweeping {Share(sums[1].Main, 1):0.00} and {Share(sums[1].Others, 1):0.00}, Wounding {Share(sums[2].Main, 2):0.00} and {Share(sums[2].Later, 2):0.00}");
            Check(Math.Abs(Share(sums[1].Main, 1) - .75) < .03 && Math.Abs(Share(sums[1].Others, 1) - .4) < .03, $"Sweeping: {Share(sums[1].Main, 1):0.00} and {Share(sums[1].Others, 1):0.00}");
            Check(Math.Abs(Share(sums[2].Main, 2) - .65) < .03 && Math.Abs(Share(sums[2].Later, 2) - .45) < .03, $"Wounding: {Share(sums[2].Main, 2):0.00} and {Share(sums[2].Later, 2):0.00}");
            BossBoons.ExactForTest = false;

            // --- Every keystone with a choice really uses it
            FusionGameplay.BoonLearnForTest();
            log("  learned: " + string.Join(", ", FusionGameplay.BoonKeystones().Select(one => $"{one.Name} {FusionGameplay.FormKind(one.Key)}")));
            var missed = new List<string>();
            int tried = 0;
            foreach (var (key, name) in FusionGameplay.BoonKeystones())
            {
                var kind = FusionGameplay.FormKind(key);
                if (kind != SpellForms.Kind.Strike && kind != SpellForms.Kind.Lasting) continue;
                tried++;
                bool seen = false;
                for (int attempt = 0; attempt < 9 && !seen; attempt++)
                {
                    // Some of the Paladin's need a two-handed weapon.
                    if ((attempt == 3 || attempt == 6) && player.CharacterClass == GameData.ClassDB.Paladin) { FusionGameplay.ArmForTest(player, attempt == 3); yield return Wait(.3f); }
                    SpellForms.SetForTest(key, 1, 1);
                    SpellForms.AppliedForTest.Clear();
                    Gather();
                    player.CurrentMana = player.GetCurrentMaxMana();
                    GameData.PlayerControl.CurrentTarget = foes[1];
                    FusionGameplay.BoonReadyForTest();
                    // Finishers strike with the orbs they spend.
                    GameData.InCombat = true;
                    if (player.CharacterClass == GameData.ClassDB.Paladin) FusionGameplay.BoonOrbs(3, 3);
                    FusionGameplay.BoonRepeat(key);
                    float until = Time.realtimeSinceStartup + 2.5f;
                    while (!(seen = SpellForms.AppliedForTest.Contains(key)) && Time.realtimeSinceStartup < until) yield return Wait(.1f);
                }
                if (player.CharacterClass == GameData.ClassDB.Paladin) FusionGameplay.ArmForTest(player, false);
                if (!seen) missed.Add($"{name} ({kind})");
            }
            log($"  {tried} keystones tried, missed: {string.Join(", ", missed)}");
            Check(tried >= 5 && missed.Count == 0, $"{tried} keystones were used and changed{(missed.Count > 0 ? ", but not " + string.Join(", ", missed) : "")}");

            // --- Learned skills and spells
            var use = me.GetComponent<UseSkill>();
            foreach (var skill in me.MySkills.KnownSkills.Where(skill => skill != null).Distinct().ToArray())
            {
                string key = FusionGameplay.FormSkillKeyForTest(skill);
                if (FusionGameplay.FormKind(key) != SpellForms.Kind.Strike || use == null) continue;
                bool seen = false;
                for (int attempt = 0; attempt < 12 && !seen; attempt++)
                {
                    SpellForms.SetForTest(key, 1, 1);
                    SpellForms.AppliedForTest.Clear();
                    Gather();
                    GameData.PlayerControl.CurrentTarget = foes[1];
                    try { use.DoSkillNoChecks(skill, foes[1]); } catch (Exception exception) { log($"  {skill.SkillName}: {exception.GetType().Name}"); break; }
                    seen = SpellForms.AppliedForTest.Contains(key);
                    yield return Wait(.15f);
                }
                log($"  skill {skill.SkillName}: {(seen ? "changed" : "not seen (it may need another weapon)")}");
            }

            // --- Heals
            var mend = forms.FirstOrDefault(one => one.Kind == SpellForms.Kind.Mend);
            if (mend.Key != null)
            {
                int max = player.CurrentMaxHP;
                int Heal(int shape, float from) { SpellForms.SetForTest(mend.Key, shape, 0); return SpellForms.Healed(mend.Key, me, 100); }
                player.CurrentHP = max / 4;
                int plain = Heal(0, 0f), urgent = Heal(1, 0f), shelter = Heal(2, 0f);
                player.CurrentHP = Mathf.RoundToInt(max * .8f);
                int calm = Heal(1, 0f);
                Check(plain == 100 && urgent == 120 && calm == 80 && shelter == 70, $"{mend.Name}: {plain} as it was, Urgent {urgent} and {calm}, Sheltering {shelter}");
                player.CurrentHP = max;
            }
            else log("  no heal with a choice");

            // --- Rules and keeping
            SpellForms.SetForTest(null, 0, 0);
            GameData.InCombat = false;
            Check(SpellForms.Choose(strike.Key, 0, 1, 9) != null && SpellForms.Choose(strike.Key, 0, 1, 10) == null && SpellForms.Choose(strike.Key, 1, 2, 29) != null, "level 10 opens the first choice, level 29 not yet the second");
            SpellForms.ReloadForTest();
            Check(SpellForms.Chosen(strike.Key, 0) == 1 && SpellForms.Chosen(strike.Key, 1) == 0, "the choice is saved and read again");
            Check(SpellForms.Choose(strike.Key, 0, 2, 0) == null && SpellForms.Choose(strike.Key, 1, 1, 0) != null, "after a rebirth only what was open stays open");
            GameData.InCombat = true;
            Check(SpellForms.Choose(strike.Key, 0, 1, 50) != null, "not in a fight");
            GameData.InCombat = false;
            plugin.ShowSpellFormsForTest(true, strike.Key);
            yield return Wait(1f);
            Shot(home, "choices");
            yield return Wait(.5f);
            plugin.ShowSpellFormsForTest(false);
            SpellForms.SetForTest(null, 0, 0); SpellForms.SaveForTest();

            // --- The bestiary
            var everyone = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>()?.MyStats != null).ToArray();
            log($"  {everyone.Count(npc => npc.HandSetResistances)} of {everyone.Length} enemies here have resistances of their own");
            var set = Resources.FindObjectsOfTypeAll<NPC>().Where(npc => npc != null && npc.HandSetResistances).Select(npc => $"{npc.name} {npc.GetComponent<Stats>()?.BaseMR}/{npc.GetComponent<Stats>()?.BaseER}/{npc.GetComponent<Stats>()?.BasePR}/{npc.GetComponent<Stats>()?.BaseVR}").Distinct().ToArray();
            log($"  loaded with their own: {set.Length}: {string.Join(", ", set.Take(30))}");
            foreach (var npc in everyone.Where(npc => npc.GetComponent<Character>().MyStats.GetCurrentMR() >= 60).Take(5))
            {
                var odd = npc.GetComponent<Character>();
                log($"  high: {odd.MyStats.MyName} level {odd.MyStats.Level}, elite {Champions.IsChampion(odd)}, by hand {npc.HandSetResistances}, base {odd.MyStats.BaseMR}/{odd.MyStats.BaseER}, shows {odd.MyStats.GetCurrentMR()}/{odd.MyStats.GetCurrentER()}");
            }
            var kinds = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene) && npc.GetComponent<Character>() is Character one && one.Alive && !one.Invulnerable && one.MyStats != null)
                .GroupBy(npc => DungeonClear.BossName(npc)).OrderByDescending(group => group.Count()).First().Select(npc => npc.GetComponent<Character>()).Take(3).ToArray();
            string kindName = DungeonClear.BossName(kinds[0].MyNPC);
            int had = Bestiary.Find(scene, kindName)?.Kills ?? 0;
            foreach (var one in kinds)
            {
                int At(string field) => (int)HarmonyLib.AccessTools.Field(typeof(Stats), field).GetValue(one.MyStats);
                log($"  {one.MyStats.MyName} level {one.MyStats.Level}, elite {Champions.IsChampion(one)}, set by hand {one.MyNPC.HandSetResistances}, magic {At("BaseMR")} + {At("seMR")} = {At("CurrentMR")}, shows {one.MyStats.GetCurrentMR()}, effects: {string.Join(", ", one.MyStats.StatusEffects.Where(slot => slot?.Effect != null).Select(slot => slot.Effect.SpellName + " " + slot.Effect.MR))}");
                one.transform.position = me.transform.position + 3f * me.transform.forward;
                one.MyNPC.ForceAggroOn(me);
                yield return Wait(.8f);
                for (int i = 0; i < 200 && one != null && one.Alive; i++) { one.MyStats.CurrentHP = 1; one.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 0); yield return null; }
                yield return Wait(.4f);
            }
            var beast = Bestiary.Find(scene, kindName);
            Check(beast != null && beast.Kills == had + kinds.Length, $"{kindName}: {had} kills before, {beast?.Kills} after {kinds.Length}");
            if (beast == null) yield break;
            log($"  {Bestiary.Write(beast)}");
            Check(beast.Knows(Bestiary.Part.Resists) == beast.Kills >= 3, $"its resistances are known after three ({string.Join("/", beast.Stops)}, {beast.Seen.Count} seen)");
            string line = Bestiary.Write(beast);
            Check(Bestiary.Read(line) is Bestiary.Beast again && Bestiary.Write(again) == line && Bestiary.Read("a|b|c") == null, "an entry is written and read the same");
            Bestiary.ReloadForTest();
            Check(Bestiary.Find(scene, kindName)?.Kills == had + kinds.Length, "the bestiary is saved and read again");
            Bestiary.Find(scene, kindName).Kills = 15;
            foreach (string text in Bestiary.Fight(beast)) log("  " + text);
            log("  plan: " + Bestiary.Plan(scene));
            plugin.ShowBestiaryForTest(true, scene, kindName);
            yield return Wait(1f);
            Shot(home, "bestiary");
            yield return Wait(.5f);
            // A caster and a boss.
            foreach (bool boss in new[] { false, true })
            {
                var npc = UnityEngine.Object.FindObjectsOfType<NPC>().FirstOrDefault(one => DungeonClear.Combatant(one) && DungeonClear.Boss(one, scene) == boss && (boss || DangerSpells.Spells(one)) && one.GetComponent<Character>() is Character alive && alive.Alive && !alive.Invulnerable);
                if (npc == null) { log($"  no {(boss ? "boss" : "caster")} here"); continue; }
                string name = DungeonClear.BossName(npc);
                var one2 = npc.GetComponent<Character>();
                one2.transform.position = me.transform.position + 3f * me.transform.forward;
                npc.ForceAggroOn(me);
                yield return Wait(.8f);
                for (int i = 0; i < 400 && one2 != null && one2.Alive; i++) { one2.MyStats.CurrentHP = 1; one2.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 0); yield return null; }
                yield return Wait(.6f);
                var entry = Bestiary.Find(scene, name);
                Check(entry != null && entry.Kills > 0 && entry.Boss == boss, $"{name} is written down{(entry == null ? "" : $", {entry.Kills} kills, boss {entry.Boss}")}");
                if (entry == null) continue;
                entry.Kills = 15;
                log($"  {Bestiary.Write(entry)}");
                foreach (string text in Bestiary.Fight(entry)) log("  " + text);
                log("  plan: " + Bestiary.Plan(scene));
                plugin.ShowBestiaryForTest(true, scene, name);
                yield return Wait(1f);
                Shot(home, boss ? "boss" : "caster");
                yield return Wait(.5f);
            }
            plugin.ShowBestiaryForTest(false);
            me.Invulnerable = false;
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static string FormSkillKeyForTest(Skill skill) => PaladinNativeSkillKey(skill);
    }
}
