using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // orbs=1: Sun and Moon orbs, Sunder and Eclipse with real casts on a real enemy, and the texts that explain them.
    internal sealed partial class FusionGameplay
    {
        private static bool testNoCriticals;
        private static long testDealt;
        // What a keystone sends before misses, resists and the game's damage roll.
        private static long testSent;
        private static readonly List<string> testHits = new List<string>();
        private static void CountTestSent(Character source, int amount, string spellName)
        {
            if (source == GameData.PlayerStats?.Myself && spellName != null && !spellName.Contains(" · ")) { if (testSent == 0) testSent = amount; testHits.Add($"{spellName} {amount}"); }
        }

        private static bool NoTestSwings() => false;
        private static void CountTestHits(object[] __args, int __result)
        {

            if (__result > 0 && __args.Any(arg => arg is Character who && who == GameData.PlayerStats?.Myself))
            {
                testDealt += __result;
            }
        }

        private static bool NoTestCriticals(ref float __result)
        {
            if (!testNoCriticals) return true;
            __result = 1f;
            return false;
        }

        internal static IEnumerable<object> OrbRuleSteps(Stats player, string scene, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            var game = active;
            var caster = player.Myself;
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc))
                .Select(npc => npc.GetComponent<Character>()).Where(one => one.Alive && one.MyStats.CurrentMaxHP > 0 && !one.Invulnerable && one.BossXp < 1f)
                .OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).First();
            var resists = typeof(Stats).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(field => (field.FieldType == typeof(int) || field.FieldType == typeof(float))
                    && System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^(Current|Base)(MR|ER|PR|VR)$")).ToArray();
            foreach (string hit in new[] { "DamageMe", "MagicDamageMe" })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), hit),
                    prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(OnlyOwnHits)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(FusionGameplay), nameof(CountTestHits)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "CalcStats"), postfix: new HarmonyMethod(typeof(FusionGameplay), nameof(GearedPool)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(RollKeystoneDamageCritical)),
                prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(NoTestCriticals)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(FusionGameplay), nameof(Hit)), prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(CountTestSent)));
            // Casting switches automatic swings back on; they would blur what each cast does.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "DoAuto"), prefix: new HarmonyMethod(typeof(FusionGameplay), nameof(NoTestSwings)));
            var armor = AccessTools.DeclaredField(typeof(Stats), "CurrentAC");
            player.Level = 35;
            caster.Invulnerable = false;
            const int big = 100000000;
            void Orbs(int sun, int moon) => game.conviction = (caster, SceneManager.GetActiveScene().handle, sun, moon, Time.time + 30f);
            string Held() => $"{game.ConvictionOrbs.Sun} Sun, {game.ConvictionOrbs.Moon} Moon";
            void Hold()
            {
                GameData.PlayerCombat.ForceAttackOff();
                var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
                var at = caster.transform.position + caster.transform.forward * 1.8f;
                if (Vector3.Distance(foe.transform.position, at) > .7f && (agent == null || !agent.enabled || !agent.Warp(at))) foe.transform.position = at;
                foreach (var field in resists) field.SetValue(foe.MyStats, Convert.ChangeType(0, field.FieldType));
                GameData.PlayerControl.CurrentTarget = foe;
                foe.MyNPC.CurrentAggroTarget = caster;
            }
            void Fresh(int sun, int moon)
            {
                GameData.PlayerCombat.ForceAttackOff();
                Hold();
                foe.MyStats.CurrentMaxHP = foe.MyStats.CurrentHP = big;
                armor.SetValue(foe.MyStats, 0);
                foe.MyStats.Stunned = false;
                game.paladinSunders.Clear();
                game.paladinSunderStacks.Clear();
                game.consecratedGround.Clear();
                game.roleCasts.Clear();
                game.abilityCooldown.Clear();
                game.nextAbility = 0f;
                game.nextPassiveOrb = 0f;
                player.CurrentHP = player.CurrentMaxHP / 2;
                player.CurrentMana = 3000;
                Orbs(sun, moon);
            }
            bool Busy() => game.paladinCast.HasValue || caster.MySpells.isCasting() || !CanCastKeystone(player);
            // Wait out a cast and its later strikes, keeping the enemy in place.
            IEnumerable<object> Settle(float seconds)
            {
                float end = Time.time + 6f;
                while (Busy() && Time.time < end) { Hold(); yield return null; }
                end = Time.time + seconds;
                while (Time.time < end) { Hold(); yield return null; }
            }
            GameData.PlayerCombat.ForceAttackOff();

            // --- Jobs -------------------------------------------------------------------------------------------------------
            Check(KeystoneJobs.Length == PaladinArts.Length, "every keystone has a job");
            Check(NativeSkillJob(GameData.SkillDatabase.SkillDatabase.First(skill => skill != null && skill.SkillName == "Shield Bash")).Aspect == CelestialMark.Moon, "Shield Bash is a Moon skill");

            // --- Your example, one-handed ------------------------------------------------------------------------------------
            ArmForTest(player, twoHanded: false);
            game.SetKeystonesForTest(OneHandArts, 0);
            yield return new WaitForSecondsRealtime(.5f);
            Physics.SyncTransforms();
            Fresh(0, 0);
            GameData.InCombat = true;
            foreach (var (art, want) in new[] { (PaladinArt.IronVigil, (2, 0)), (PaladinArt.SlashAndBash, (3, 0)), (PaladinArt.CrescentRiposte, (3, 2)) })
            {
                bool cast = false;
                testDealt = 0;
                for (int tries = 0; tries < 12 && testDealt == 0; tries++)
                {
                    Hold();
                    game.abilityCooldown.Clear();
                    cast = game.CastPaladinArt(art);
                    foreach (var step in Settle(.8f)) yield return step;
                }
                Check(cast && game.ConvictionOrbs == want, $"{PaladinArtName(art)}: {want.Item1} Sun, {want.Item2} Moon (cast {cast}, {Held()}) {game.Status}");
            }
            var moonBolt = GameData.SpellDatabase.GetSpellByID("67599726");
            bool began = false;
            for (int tries = 0; tries < 8 && game.ConvictionOrbs.Moon < 3; tries++)
            {
                Hold();
                began = caster.MySpells.StartSpell(moonBolt, foe.MyStats);
                foreach (var step in Settle(1.2f)) yield return step;
            }
            Check(began && game.ConvictionOrbs == (3, 3) && game.EclipseReady, $"Moon Bolt makes 3 Sun and 3 Moon: Eclipse ready ({began}, {Held()})");
            int breaker = PaladinMana(PaladinArt.ShelterOfSoluna, 0, player);
            Check(breaker > 0 && game.KeystoneManaNow(PaladinArt.ShelterOfSoluna, 0, player) == 0 && game.KeystoneManaNow(PaladinArt.SlashAndBash, 0, player) > 0,
                $"with an Eclipse ready Aegis Breaker costs 0 instead of {breaker} mana, a Builder still costs its own");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-orbs-ready.png"));
            yield return new WaitForSecondsRealtime(.4f);
            Hold();
            game.abilityCooldown.Clear();
            player.CurrentHP = 1000;
            player.CurrentMana = 2000;
            testDealt = 0;
            bool finished = game.CastPaladinArt(PaladinArt.ShelterOfSoluna);
            for (float until = Time.time + 3f; Busy() && Time.time < until;) yield return null;
            Check(finished && game.ConvictionStacks == 0, $"Aegis Breaker spends every orb ({finished}, {Held()}) {game.Status}");
            Check(player.CurrentMana >= 2000 + 4000 * 3 * MoonManaPercent / 100, $"it costs nothing and the 3 Moon orbs restore mana (2000 -> {player.CurrentMana})");
            Check(player.CurrentHP >= 1000 + 4000 * 3 * MoonHealPercent / 100, $"and heal (1000 -> {player.CurrentHP})");
            foreach (var step in Settle(1f)) yield return step;
            // Its hits can miss: the Sun orbs come back, so strike again until it lands.
            for (int tries = 0; tries < 8 && testDealt == 0; tries++)
            {
                foreach (var step in Settle(MissedFinisherSeconds)) yield return step;
                Check(game.ConvictionOrbs == (3, 0), $"a missed Finisher returns its 3 Sun orbs ({Held()})");
                game.abilityCooldown.Clear();
                game.CastPaladinArt(PaladinArt.ShelterOfSoluna);
                foreach (var step in Settle(1f)) yield return step;
            }
            Check(game.SunderStacks(foe) == 3, $"the 3 Sun orbs leave 3 Sunder stacks ({game.SunderStacks(foe)})");
            foreach (var step in Settle(1f)) yield return step;
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-orbs-sunder.png"));
            Check(game.SunderStacks(foe) == 3, "and nothing uses the stacks up");

            // --- Only Finishers spend -----------------------------------------------------------------------------------------
            foreach (bool twoHanded in new[] { false, true })
            {
                var arts = (twoHanded ? TwoHandArts : OneHandArts).ToArray();
                ArmForTest(player, twoHanded);
                game.SetKeystonesForTest(arts, 0);
                yield return new WaitForSecondsRealtime(.3f);
                foreach (var art in arts.Where(HasPaladinWeaponFor))
                {
                    var job = KeystoneJobs[(int)art];
                    if (job.Role == PaladinRole.Finisher)
                    {
                        // Moon orbs alone leave no Sunder, so the difference is the orbs' own damage.
                        // Hits roll their damage and can miss, so compare the best of several casts.
                        var dealt = new long[2];
                        int casts = 0, missed = 0;
                        Time.timeScale = 3f;
                        for (int tries = 0; tries < 6; tries++)
                        {
                            int turn = tries % 2;
                            Fresh(0, turn * 5);
                            foreach (var step in Settle(.05f)) yield return step;
                            foe.MyStats.CurrentHP = big;
                            testNoCriticals = true;
                            testDealt = testSent = 0;
                            testHits.Clear();
                            bool cast = game.CastPaladinArt(art);
                            if (!cast) Check(false, $"{PaladinArtName(art)} casts {game.Status}");
                            foreach (var step in Settle(1.6f)) yield return step;
                            testNoCriticals = false;
                            log($"    {turn * 5} orbs: {string.Join(", ", testHits)}");
                            casts++;
                            if (testDealt == 0) missed++;
                            dealt[turn] = Math.Max(dealt[turn], testSent);
                        }
                        Time.timeScale = 1f;
                        float ratio = dealt[1] / (float)Math.Max(1, dealt[0]), want = 1f + 5 * OrbDamagePercent / 100f;
                        // Its own rank 0 bonus for a Moon orb.
                        if (art == PaladinArt.FaithAegis) want *= 1.15f;
                        log($"  {PaladinArtName(art)}: missed {missed} of {casts}");
                        Check(Math.Abs(ratio - want) < .03f * want, $"{PaladinArtName(art)}: 5 orbs deal {ratio:0.00}x, wanted {want:0.00}x ({dealt[0]} -> {dealt[1]})");
                    }
                    else
                    {
                        bool cast = false;
                        for (int tries = 0; tries < 8; tries++)
                        {
                            Fresh(2, 2);
                            cast = game.CastPaladinArt(art);
                            foreach (var step in Settle(1.6f)) yield return step;
                            if (game.ConvictionStacks != 4) break;
                        }
                        int gained = job.Role == PaladinRole.Opener ? 2 : 1;
                        var want = job.Aspect == CelestialMark.Moon ? (2, 2 + gained) : (2 + gained, 2);
                        Check(cast && game.ConvictionOrbs == want, $"{PaladinArtName(art)} ({job.Role}) builds {gained} and spends none ({Held()}) {game.Status}");
                    }
                }
            }

            // --- Vanilla spells and skills -------------------------------------------------------------------------------------
            var known = caster.MySkills.KnownSkills;
            ArmForTest(player, twoHanded: false);
            yield return new WaitForSecondsRealtime(.3f);
            foreach (var (name, sun, moon) in new[] { ("Shield Bash", 0, 2), ("Stunning Strike", 2, 0), ("Kick", 1, 0) })
            {
                var skill = GameData.SkillDatabase.SkillDatabase.FirstOrDefault(one => one != null && one.SkillName == name);
                if (skill == null) continue;
                if (!known.Contains(skill)) known.Add(skill);
                for (int tries = 0; tries < 12; tries++)
                {
                    Fresh(0, 0);
                    caster.MySkills.DoSkill(skill, foe);
                    if (foe.MyStats.CurrentHP < big) break;
                    yield return null;
                }
                Check(game.ConvictionOrbs == (sun, moon), $"{name} builds {sun} Sun, {moon} Moon ({Held()})");
            }
            foreach (var (id, sun, moon) in new[] { ("67599726", 0, 1), ("5299099", 0, 2), ("11174852", 2, 0), ("11638242", 1, 0), ("21629440", 1, 0), ("15096861", 0, 1), ("37659720", 1, 0) })
            {
                var spell = GameData.SpellDatabase.GetSpellByID(id);
                Fresh(0, 0);
                foreach (var step in Settle(.1f)) yield return step;
                bool started = false;
                for (int tries = 0; tries < 8 && game.ConvictionStacks == 0; tries++)
                {
                    Fresh(0, 0);
                    GameData.InCombat = true;
                    started = caster.MySpells.StartSpell(spell, spell.Type == Spell.SpellType.Heal ? player : foe.MyStats);
                    foreach (var step in Settle(.6f)) yield return step;
                }
                Check(started && game.ConvictionOrbs == (sun, moon), $"{spell.SpellName} builds {sun} Sun, {moon} Moon ({started}, {Held()})");
            }
            foreach (string id in new[] { "19869075", "9311575" })
            {
                var spell = GameData.SpellDatabase.GetSpellByID(id);
                var most = new int[2];
                // Vanilla rolls each hit, so compare the best of several.
                for (int turn = 0; turn < 2; turn++)
                    for (int tries = 0; tries < 6; tries++)
                    {
                        Fresh(0, turn * 5);
                        foreach (var step in Settle(.05f)) yield return step;
                        foe.MyStats.CurrentHP = big;
                        testNoCriticals = true;
                        testDealt = 0;
                        caster.MySpells.StartSpell(spell, foe.MyStats);
                        foreach (var step in Settle(.3f)) yield return step;
                        testNoCriticals = false;
                        most[turn] = Math.Max(most[turn], (int)testDealt);
                        if (turn == 1 && testDealt > 0) Check(game.ConvictionStacks == 0, $"{spell.SpellName} spends the orbs ({Held()})");
                    }
                log($"  {spell.SpellName}: best of 6 {most[0]} -> with 5 orbs {most[1]} ({most[1] / (float)Math.Max(1, most[0]):0.00}x)");
                Check(most[1] > most[0] * 1.15f, $"{spell.SpellName} hits harder with 5 orbs ({most[0]} -> {most[1]})");
            }
            var smite = GameData.SkillDatabase.SkillDatabase.First(one => one != null && one.SkillName == "Celestial Smite III");
            if (!known.Contains(smite)) known.Add(smite);
            string plain = null, charged = null;
            Fresh(0, 0);
            plain = SkillDamageLine(smite, player);
            Orbs(5, 5);
            charged = SkillDamageLine(smite, player);
            Check(plain != charged, $"Celestial Smite's hotbar damage counts the orbs you hold ({plain} -> {charged})");
            for (int tries = 0; tries < 20 && game.ConvictionStacks > 0; tries++) { Hold(); caster.MySkills.DoSkill(smite, foe); yield return null; }
            Check(game.ConvictionStacks == 0 && game.SunderStacks(foe) == 5, $"Celestial Smite is a Finisher: spends 5 and 5, {game.SunderStacks(foe)} Sunder stacks");

            // --- Sunder -------------------------------------------------------------------------------------------------------
            int Flat()
            {
                int before = foe.MyStats.CurrentHP;
                game.Hit(caster, foe, 10000, canOpen: true, type: GameData.DamageType.Void, spellName: "test", masteryScaled: false);
                return before - foe.MyStats.CurrentHP;
            }
            Fresh(0, 0);
            int clean = 0, torn = 0;
            for (int i = 0; i < 12; i++) clean = Math.Max(clean, Flat());
            game.ApplyPaladinSunder(foe, SunderSeconds, "test", 9);
            for (int i = 0; i < 12; i++) torn = Math.Max(torn, Flat());
            Check(game.SunderStacks(foe) == MaxSunderStacks, "Sunder stops at 5 stacks");
            float raised = torn / (float)Math.Max(1, clean), full = 1f + SunderStackPercent * MaxSunderStacks / 100f;
            Check(Math.Abs(raised - full) < .02f, $"5 Sunder stacks: the enemy takes {raised:0.00}x, wanted {full:0.00}x ({clean} -> {torn})");
            float fades = Time.time + SunderSeconds + .5f;
            Time.timeScale = 4f;
            while (Time.time < fades) { Hold(); yield return null; }
            Time.timeScale = 1f;
            Check(game.SunderStacks(foe) == 0, "Sunder fades after 10 seconds");

            // --- Colours ------------------------------------------------------------------------------------------------------
            Fresh(3, 1);
            game.GainConviction(caster, inCombat: true, gained: 3);
            Check(game.ConvictionOrbs == (4, 3), $"neutral orbs take the colour you hold fewer of ({Held()})");
            Fresh(5, 5);
            game.GainConviction(caster, inCombat: true, CelestialMark.Sun, 2);
            Check(game.ConvictionOrbs == (5, 5), $"five of each at most ({Held()})");

            // --- Texts --------------------------------------------------------------------------------------------------------
            Fresh(3, 3);
            var old = new System.Text.RegularExpressions.Regex("sunlit|moonlit|combo|lunar mark|solar mark|conviction(?! orbs)|every sunder stack", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var art in PaladinAvailableArts)
                foreach (int rank in new[] { 0, 10 })
                {
                    string text = game.PaladinDescription(art, rank, player).Replace("Banner of Conviction", "");
                    var found = old.Match(text + string.Join(" ", PaladinExpansionMilestones(art)));
                    Check(!found.Success && text.Contains("Role: "), $"{PaladinArtName(art)} rank {rank} explains the new rules ({found.Value})");
                    if (rank == 10) log($"  [{PaladinArtName(art)}] {text.Replace("\n", " | ")}");
                }
            foreach (var spell in GameData.SpellDatabase.SpellDatabase.Where(IsNativePaladinSpell))
            {
                string line = game.NativeSpellRotationLine(spell);
                Check(line == null ? spell.ManaCost <= 0 : !old.IsMatch(line), $"{spell.SpellName} explains its orbs");
                log($"  <{spell.SpellName}> {line?.Replace("\n", " | ")}");
            }
            foreach (var kind in new[] { PaladinSpellKind.Celestial, PaladinSpellKind.Challenge, PaladinSpellKind.Radiance, PaladinSpellKind.Mending })
                Check(!old.IsMatch(string.Join(" ", PaladinNativeMilestoneText(kind))), $"{kind} tier texts");
            Orbs(0, 0);
        }
    }
}
