using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Boon = AscendantRealms.BossBoons.Boon;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static void BoonLearnForTest()
        {
            var owned = active.worldroot.CurrentAtlas.Owned;
            if (ReaverActive) foreach (var info in ReaverArts) owned[info.Branch, info.Node] = true;
            else if (PaladinPrototypeActive) foreach (var art in PaladinAvailableArts) owned[PaladinConstellations.ArtBranch(art), PaladinConstellations.ArtNodeOf(art)] = true;
            else for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++) owned[branch, 18] = owned[branch, 19] = true;
        }
        internal static bool BoonBusyForTest => active.pendingKeystoneCast.HasValue || active.paladinCast.HasValue || !CanCastKeystone(GameData.PlayerStats);
        internal static void BoonReadyForTest()
        {
            active.abilityCooldown.Clear();
            Array.Clear(active.reaverCooldowns, 0, active.reaverCooldowns.Length);
            active.nextAbility = active.reaverGlobalUntil = 0f;
        }
        internal static void BoonSoulsForTest(int souls) => active.reaverSouls = souls;
        internal static (int Sun, int Moon) BoonOrbsForTest => active.ConvictionOrbs;
        internal static int BoonWardForTest => active.barriers.TryGetValue(GameData.PlayerStats.Myself, out var ward) && ward.Expires > Time.time ? ward.Amount : 0;
        internal static void BoonClearWardForTest() => active.barriers.Remove(GameData.PlayerStats.Myself);
        internal static void BoonCooldownForTest(string key, float seconds) { if (TryReaverMasteryKey(key, out var art)) active.reaverCooldowns[(int)art] = Time.time + seconds; else active.abilityCooldown[key] = Time.time + seconds; }
        internal static void BoonTicksForTest(Action ticks) { active.periodicHitDepth++; try { ticks(); } finally { active.periodicHitDepth--; } }
        internal static void BoonClearOrbsForTest() => active.conviction = default;
        internal static void BoonSunderForTest(Character foe, int stacks) => active.ApplyPaladinSunder(foe, 10f, "Test", stacks);
        internal static string BoonStatusForTest => active.Status;
        internal static bool BoonCastForTest(string key)
        {
            if (TryReaverMasteryKey(key, out var reaver)) return active.CastReaverArt(reaver);
            if (DecodePaladin(key, "paladin_", out var paladin)) return active.CastPaladinArt(paladin);
            return BoonAbility(key, out int branch, out int node) && active.CastAbility(branch, node);
        }
    }

    // boons=1 in the live test, in a dungeon: what each boon does to real enemies, the offers, and the panels.
    internal static class BoonTest
    {
        private static bool allowed;
        private static bool OnlyMeasured(Character __instance, ref int __result)
        {
            if (allowed || __instance != GameData.PlayerStats?.Myself) return true;
            __result = 0;
            return false;
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Harmony harmony, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            DungeonTwists.Force(DungeonTwists.Twist.None);
            foreach (string name in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe), nameof(Character.BleedDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), name), prefix: new HarmonyMethod(typeof(BoonTest), nameof(OnlyMeasured)) { priority = Priority.First + 1 });
            var caster = player.Myself;
            yield return new WaitForSecondsRealtime(3f);
            var active = SceneManager.GetActiveScene();
            bool reaver = FusionGameplay.IsReaver(player), paladin = FusionGameplay.IsPaladin(player), druid = WorldrootGameplay.IsDruid(player);
            FusionGameplay.BoonLearnForTest();
            BossBoons.HoldForTest();
            BossBoons.BossFell("Nobody");
            Check(BossBoons.Offer == null && BossBoons.Waiting == 0 && BossBoons.Mine.Count == 0, "in the game itself a fallen boss offers no boons");
            BossBoons.Offers = true;
            BossBoons.ExactForTest = true;

            // --- Offers ----------------------------------------------------------------------------------------------------------
            BossBoons.HoldForTest();
            var keystones = FusionGameplay.BoonKeystones();
            log($"  {keystones.Count} keystones can be changed: {string.Join(", ", keystones.Select(one => one.Name))}");
            Check(BossBoons.All.Length == Enum.GetValues(typeof(Boon)).Length && BossBoons.All.Select(one => one.Name).Distinct().Count() == BossBoons.All.Length && keystones.Count >= 5, $"{BossBoons.All.Length} boons, each with its own name");
            var seen = new Dictionary<string, int>();
            bool sound = true, own = true, pacts = true;
            for (int i = 0; i < 600; i++)
            {
                var three = BossBoons.Draw(player, 3);
                sound &= three.Count == 3 && three.Select(one => one.Name).Distinct().Count() == 3 && three.All(one => one.Entry.Needs.Length == 0);
                own &= three.Any(one => one.Entry.Sort != BossBoons.Sort.Blessing && one.Entry.Sort != BossBoons.Sort.Pact);
                pacts &= three.Count(one => one.Entry.Sort == BossBoons.Sort.Pact) <= 1;
                foreach (var one in three) seen[one.Entry.Name] = (seen.TryGetValue(one.Entry.Name, out int n) ? n : 0) + 1;
            }
            log("  in 600 offers: " + string.Join(", ", seen.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key} {pair.Value}")));
            var mine = reaver ? BossBoons.Sort.Reaver : paladin ? BossBoons.Sort.Paladin : BossBoons.Sort.Druid;
            Check(sound && own && pacts, "every offer has three different ones, one of them this character's, and at most one pact");
            Check(BossBoons.All.Where(one => one.Sort != BossBoons.Sort.Duo && one.Boon != Boon.PackHunt).All(one => (one.Sort is BossBoons.Sort.Reaver or BossBoons.Sort.Paladin or BossBoons.Sort.Druid && one.Sort != mine) != seen.ContainsKey(one.Name)),
                "all are offered, but none of another class");
            BossBoons.HoldForTest(Boon.CorpseBloom, Boon.LinkedFates);
            Check(Enumerable.Range(0, 60).Any(_ => BossBoons.Draw(player, 3).Any(one => one.Boon == Boon.PlagueOfFlowers)) && !BossBoons.Pool(player).Any(one => one.Boon == Boon.CorpseBloom || one.Boon == Boon.Thunderhead), "a duo comes once its two are held, and nothing twice");

            BossBoons.HoldForTest(Boon.ForkedLightning, Boon.GraveHarvest, Boon.RollingThunder, Boon.Thunderhead, reaver ? Boon.CrownOfSouls : paladin ? Boon.MorningStar : Boon.TurningSeasons);
            BossBoons.Take(new BossBoons.Held { Entry = BossBoons.Of(Boon.Twin), Key = keystones[0].Key, Keystone = keystones[0].Name });
            BoonPanel.ShowForTest(true);
            GameData.InCombat = false;
            yield return new WaitForSecondsRealtime(.3f);
            GameData.InCombat = false;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-boon-held.png"));
            yield return new WaitForSecondsRealtime(.7f);
            BossBoons.HoldForTest();

            // --- The enemies ------------------------------------------------------------------------------------------------------
            // Champions and enemies with a buff take hits differently.
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && one.MyStats != null && !one.Invulnerable && one.Master == null && one.MyStats.CurrentHP > 0 && !Champions.IsChampion(one) && EnemyCurses.On(one) == DungeonTrials.Curse.None).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).ToList();
            log($"  {foes.Count} enemies");
            // An open spot: the character and seven around the first of them.
            var center = foes[0].transform.position;
            const int Big = 40000000;
            var ring = new List<Character>();
            void Place(Character who, Vector3 at)
            {
                if (NavMesh.SamplePosition(at, out var ground, 3f, NavMesh.AllAreas)) at = ground.position;
                var agent = who.GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(at); else who.transform.position = at;
            }
            void Refill()
            {
                ring.RemoveAll(one => one == null || !one.Alive);
                foreach (var one in foes) if (ring.Count < 7 && one != null && one.Alive && !ring.Contains(one) && one.MyStats.CurrentHP > 0) ring.Add(one);
            }
            var resists = typeof(Stats).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(field => (field.FieldType == typeof(int) || field.FieldType == typeof(float)) && System.Text.RegularExpressions.Regex.IsMatch(field.Name, "^(Current|Base)(MR|ER|PR|VR)$")).ToArray();
            // Whenever a buff of its own ends, an enemy gets its real health back.
            void Keep(Character one) { if (one.MyStats.CurrentMaxHP < 1000000) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = Big; }
            void Hold()
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    var one = ring[i];
                    if (one == null || !one.Alive) continue;
                    one.MyNPC.enabled = false;
                    var agent = one.GetComponent<NavMeshAgent>();
                    if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
                    one.MyNPC.CurrentAggroTarget = caster;
                    Keep(one);
                    foreach (var field in resists) field.SetValue(one.MyStats, Convert.ChangeType(0, field.FieldType));
                    var at = center + (i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * 2.5f);
                    if (Vector3.Distance(one.transform.position, at) > 1.5f) Place(one, at);
                }
                GameData.PlayerControl.CurrentTarget = ring[0];
                GameData.InCombat = true;
                player.CurrentMana = player.GetCurrentMaxMana();
            }
            void Whole() { foreach (var one in ring) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = Big; }
            var struck = new List<(string Name, Character Foe, int Amount)>();
            BossBoons.Struck = (name, foe, amount) => struck.Add((name, foe, amount));
            Refill();
            if (NavMesh.SamplePosition(center + 3.5f * Vector3.back, out var beside, 4f, NavMesh.AllAreas)) caster.transform.position = beside.position + .2f * Vector3.up;
            Hold();
            Physics.SyncTransforms();
            // The character's own pets and weapon stay out of it.
            GameData.PlayerCombat.ForceAttackOff();

            IEnumerable<object> Wait(float seconds) { float end = Time.time + seconds; while (Time.time < end) { Hold(); yield return null; } }
            void Fresh(params Boon[] boons)
            {
                Refill(); Hold(); Whole();
                BossBoons.HoldForTest(boons);
                struck.Clear();
            }
            int Hit(Character foe, int amount = 100000, GameData.DamageType type = GameData.DamageType.Magic, bool critical = false)
            {
                Keep(foe);
                foe.MyStats.SpellShield = 0;
                int before = foe.MyStats.CurrentHP, lost = 0;
                // Some swings miss.
                for (int i = 0; i < 20 && lost <= 0; i++)
                {
                    if (type == GameData.DamageType.Physical) foe.DamageMe(amount, true, type, caster, false, critical, amount); else foe.MagicDamageMe(amount, true, type, caster, 0f, amount);
                    lost = before - Math.Max(0, foe.MyStats.CurrentHP);
                }
                return lost;
            }
            int Taken(int amount, Character by, bool deadly = false)
            {
                int health = player.CurrentHP;
                if (!deadly) player.CurrentHP = 50000000;
                bool safe = caster.Invulnerable;
                caster.Invulnerable = false;
                allowed = true;
                int before = player.CurrentHP, lost = 0;
                for (int i = 0; i < 40 && lost == 0; i++) { caster.MagicDamageMe(amount, false, GameData.DamageType.Magic, by, 0f, amount); lost = before - player.CurrentHP; }
                allowed = false;
                caster.Invulnerable = safe;
                if (!deadly) player.CurrentHP = health;
                return lost;
            }
            List<(string Name, Character Foe, int Amount)> By(string name) => struck.Where(one => one.Name == name).ToList();
            bool Is(double value, double wanted, double slack = .06) => Math.Abs(value - wanted) <= wanted * slack + 2;
            string Say(string name) => $"{By(name).Count} strikes of {string.Join("/", By(name).Select(one => one.Amount).Distinct().Take(4))}";
            void Kill(Character foe) { foe.MyStats.CurrentHP = 1; Hit(foe); }

            Fresh();
            foreach (var step in Wait(1f)) yield return step;
            foreach (var one in ring.ToArray())
            {
                Hit(one); Hit(one);
                int usually = Hit(one);
                if (usually == 100000) continue;
                log($"  {one.MyStats.MyName} is left out: a hit does {usually}; {one.MyStats.CurrentHP} of {one.MyStats.CurrentMaxHP} health, champion {Champions.IsChampion(one)}, effects {string.Join(", ", one.MyStats.StatusEffects.Where(effect => effect?.Effect != null).Select(effect => effect.Effect.SpellName))}");
                ring.Remove(one); foes.Remove(one);
            }
            Refill(); Hold(); Whole();
            foreach (var step in Wait(.3f)) yield return step;
            int plain = Enumerable.Range(0, 5).Select(_ => Hit(ring[0])).OrderBy(one => one).ElementAt(2);
            log($"  a plain hit deals {plain}; {ring.Count} enemies held");
            Check(ring.Count == 7 && plain > 0 && Hit(ring[0]) == plain, "a steady hit to measure with");

            Fresh(Boon.ForkedLightning);
            int dealt = Hit(ring[0], type: GameData.DamageType.Physical, critical: true);
            Hit(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            var fork = By("Forked Lightning");
            Check(fork.Count == 3 && fork.Select(one => one.Foe).Distinct().Count() == 3 && fork.All(one => one.Foe != ring[0] && Is(one.Amount, dealt * .4)), $"Forked Lightning: only a critical hit leaps, to three others ({dealt}: {Say("Forked Lightning")})");
            Fresh(Boon.ForkedLightning, Boon.RollingThunder, Boon.Thunderhead);
            Hit(ring[0], type: GameData.DamageType.Physical, critical: true);
            BossBoons.WalkForTest();
            Hit(ring[0]);
            foreach (var step in Wait(.4f)) yield return step;
            Check(By("Forked Lightning").Count == 6 && By("Rolling Thunder").Count == 7, $"Thunderhead: both reach three more ({By("Forked Lightning").Count}, {By("Rolling Thunder").Count})");
            Fresh(Boon.RollingThunder);
            Hit(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            int early = By("Rolling Thunder").Count;
            BossBoons.WalkForTest();
            dealt = Hit(ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            Check(early == 0 && By("Rolling Thunder").Count == 4 && Is(By("Rolling Thunder")[0].Amount, dealt * 1.5), $"Rolling Thunder: after 30 metres, four bolts ({dealt}: {Say("Rolling Thunder")})");

            Fresh(Boon.EchoingBlow);
            for (int i = 0; i < 10; i++) dealt = Hit(ring[0]);
            foreach (var step in Wait(.6f)) yield return step;
            Check(By("Echoing Blow").Count == 2 && By("Echoing Blow").All(one => Is(one.Amount, dealt * .7)), $"Echoing Blow: ten hits echo twice ({dealt}: {Say("Echoing Blow")})");

            Fresh(Boon.Hourglass);
            for (int i = 0; i < 4; i++) dealt = Hit(ring[0]);
            foreach (var step in Wait(6.4f)) yield return step;
            Check(By("Hourglass of Ruin").Count == 1 && Is(By("Hourglass of Ruin")[0].Amount, dealt * 4 * .35), $"Hourglass: a third of six seconds' damage again ({dealt * 4}: {Say("Hourglass of Ruin")})");

            Fresh(Boon.WildDice);
            var rolls = Enumerable.Range(0, 200).Select(_ => { ring[0].MyStats.CurrentHP = Big; return Hit(ring[0]) / (float)plain; }).ToArray();
            Check(rolls.Min() is >= .48f and < .65f && rolls.Max() is > 1.85f and <= 2.02f, $"Wild Dice: {rolls.Min():0.00} to {rolls.Max():0.00}, {rolls.Average():0.00} on average");

            player.CurrentHP = player.CurrentMaxHP;
            Fresh(Boon.BorrowedTime);
            Taken(1000000, ring[0], deadly: true);
            int kept = player.CurrentHP, more = 0;
            for (int i = 0; i < 3; i++) { allowed = true; caster.Invulnerable = false; caster.MagicDamageMe(5000, false, GameData.DamageType.Magic, ring[0], 0f, 5000); allowed = false; caster.Invulnerable = true; }
            more = kept - player.CurrentHP;
            yield return null;
            Check(caster.Alive && Is(kept, player.CurrentMaxHP / 3.0) && more <= 0 && !BossBoons.Wound, $"Borrowed Time: a killing blow leaves {kept} of {player.CurrentMaxHP}, then nothing hurts");
            BossBoons.BossFell("a test boss");
            Check(BossBoons.Wound && BossBoons.Offer != null, "a boss winds it up again, and offers a boon");
            player.CurrentHP = player.CurrentMaxHP;

            Fresh(Boon.StandingStone);
            player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(1.8f)) yield return step;
            bool still = BossBoons.Still;
            float stone = Hit(ring[0]) / (float)plain;
            caster.transform.position += .3f * Vector3.right;
            yield return null; yield return null;
            Check(still && Is(stone, 1.15) && !BossBoons.Still && Hit(ring[0]) == plain, $"Standing Stone: x{stone:0.00} until a step");

            Fresh(Boon.GrudgeLedger);
            player.CurrentHP = player.CurrentMaxHP;
            int hurt = Taken(Math.Max(20, player.CurrentMaxHP / 8), ring[1]);
            Hit(ring[0]);
            foreach (var step in Wait(.4f)) yield return step;
            Check(hurt > 0 && By("Grudge Ledger").Count == 1 && Is(By("Grudge Ledger")[0].Amount, hurt * 3.0), $"Grudge Ledger: {hurt} taken, {Say("Grudge Ledger")}");

            Fresh(Boon.MirrorSkin);
            player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(.1f)) yield return step;
            Taken(1000, ring[0]);
            foreach (var step in Wait(.3f)) yield return step;
            Check(By("Mirror Skin").Count >= 7 && By("Mirror Skin")[0].Amount % 6 == 0, $"Mirror Skin: thrown back at all seven attackers ({Say("Mirror Skin")})");

            var delay = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
            float Swing(Character one) { AccessTools.Method(typeof(Stats), "ResetMHAtkDelay", new[] { typeof(bool), typeof(float) }).Invoke(one.MyStats, new object[] { false, 1f }); return delay(one.MyStats); }
            Fresh(Boon.TimeThief);
            float usual = Swing(ring[0]);
            Hit(ring[0], type: GameData.DamageType.Physical, critical: true);
            float slowed = Swing(ring[0]);
            Check(Is(slowed / usual, 1.3), $"Time Thief: the enemy's next swing takes x{slowed / usual:0.00}");

            Fresh(Boon.LinkedFates);
            dealt = Hit(ring[0]);
            foreach (var step in Wait(.2f)) yield return step;
            Check(By("Linked Fates").Count == 3 && Is(By("Linked Fates")[0].Amount, dealt * .25), $"Linked Fates: {Say("Linked Fates")} of {dealt}");
            Fresh(Boon.LinkedFates, Boon.CorpseBloom, Boon.PlagueOfFlowers);
            Hit(ring[0]);
            foreach (var step in Wait(.2f)) yield return step;
            Check(By("Linked Fates").Count >= 6, $"Plague of Flowers: all six others are bound ({By("Linked Fates").Count})");

            Fresh(Boon.LongGrudge);
            for (int i = 0; i < 30; i++) dealt = Hit(ring[0]);
            int other = Hit(ring[1]);
            Check(Is(dealt / (double)plain, 1.4, .02) && Is(other, plain), $"Long Grudge: x{dealt / (float)plain:0.00} at most, x{other / (float)plain:0.00} on another");

            Fresh(Boon.OverflowingCup);
            player.CurrentHP = player.CurrentMaxHP;
            player.HealMe(player.CurrentMaxHP);
            Check(Is(FusionGameplay.BoonWardForTest, player.CurrentMaxHP * .2), $"Overflowing Cup: a ward of {FusionGameplay.BoonWardForTest} from {player.CurrentMaxHP} too much healing");
            int full = player.CurrentMaxHP;
            Fresh(Boon.GraveHarvest);
            Check(Is(player.CurrentMaxHP, full * .8), $"Grave Harvest: {full} health becomes {player.CurrentMaxHP}");
            player.CalcStats();
            Check(Is(player.CurrentMaxHP, full * .8), "and stays so however often it is counted");
            player.CurrentHP = player.CurrentMaxHP / 4;
            int low = player.CurrentHP;
            Kill(ring[6]);
            Check(Is(player.CurrentHP - low, player.CurrentMaxHP * .15, .5) && player.CurrentHP > low, $"a kill heals {player.CurrentHP - low}");
            Fresh();
            Check(player.CurrentMaxHP == full, "and the health comes back");
            player.CurrentHP = player.CurrentMaxHP;

            Fresh(Boon.CorpseBloom);
            foreach (var one in ring) one.MyStats.CurrentHP = one.MyStats.CurrentMaxHP = 20000000;
            Kill(ring[3]);
            Kill(ring[3]);
            foreach (var step in Wait(.6f)) yield return step;
            Check(By("Corpse Bloom").Count is >= 6 and <= 9 && Is(By("Corpse Bloom")[0].Amount, 4000000), $"Corpse Bloom: one death, one burst ({Say("Corpse Bloom")})");
            Fresh(Boon.CorpseBloom);
            foreach (var one in ring) { one.MyStats.CurrentMaxHP = 1000000; one.MyStats.CurrentHP = 150000; }
            int standing = ring.Count;
            Kill(ring[3]);
            float end = Time.time + 1.6f;
            while (Time.time < end) { foreach (var one in ring) if (one != null && one.Alive) one.MyNPC.CurrentAggroTarget = caster; yield return null; }
            log($"  a chain of blooms leaves {ring.Count(one => one != null && one.Alive)} of {standing}, {By("Corpse Bloom").Count} strikes");
            Check(ring.Count(one => one != null && one.Alive) == 0, "blooms set off blooms");

            Fresh(Boon.KillingSpree, Boon.RestlessWisps);
            log($"  {foes.Count(one => one != null && one.Alive)} enemies left");
            Kill(ring[6]); Kill(ring[5]);
            int spree = BossBoons.Spree, wisps = BossBoons.Wisps;
            ring.RemoveAll(one => !one.Alive);
            float sped = Hit(ring[0]) / (float)plain;
            foreach (var step in Wait(.6f)) yield return step;
            // The second kill's own hit already sent the first wisp.
            Check(spree == 2 && Is(sped, 1.12, .02), $"Killing Spree: two kills, x{sped:0.00}");
            Check(By("Restless Wisps").Count >= 1 && By("Restless Wisps").All(one => Is(one.Amount, Big * .08)), $"Restless Wisps: {wisps} waiting, {Say("Restless Wisps")}");

            Fresh(Boon.Undertaker);
            ring[0].MyStats.CurrentHP = (int)(Big * .16f);
            Hit(ring[0]);
            foreach (var step in Wait(.2f)) yield return step;
            bool lives = ring[0].Alive;
            ring[0].MyStats.CurrentHP = (int)(Big * .14f);
            var doomed = ring[0];
            Hit(doomed);
            foreach (var step in Wait(.3f)) yield return step;
            Check(lives && (doomed == null || !doomed.Alive), "The Undertaker: 16% lives, 14% dies");

            Fresh(Boon.FallingSky);
            dealt = Hit(ring[0]);
            foreach (var step in Wait(1.2f)) yield return step;
            Check(By("Falling Sky").Count >= ring.Count && Is(By("Falling Sky")[0].Amount, dealt * .6), $"Falling Sky: {Say("Falling Sky")} on {ring.Count}, hardest hit {dealt}");
            yield return null;

            // --- Keystones ----------------------------------------------------------------------------------------------------------
            IEnumerable<object> Cast(string key, Action<bool> done)
            {
                float limit = Time.time + 5f;
                while (FusionGameplay.BoonBusyForTest && Time.time < limit) { Hold(); yield return null; }
                FusionGameplay.BoonReadyForTest();
                if (reaver) { FusionGameplay.BoonSoulsForTest(8); FusionGameplay.BoonCorrupt(ring[0], 5); }
                Hold();
                bool cast = FusionGameplay.BoonCastForTest(key);
                yield return null;
                limit = Time.time + 6f;
                while (FusionGameplay.BoonBusyForTest && Time.time < limit) { Hold(); yield return null; }
                done(cast);
            }
            int twins = 0, longer = 0, hungry = 0, tried = 0;
            string bad = "";
            Check(caster.Alive, "the character is still alive");
            if (!caster.Alive) yield break;
            foreach (var (key, name) in keystones)
            {
                Refill(); Hold(); Whole();
                player.CurrentHP = player.CurrentMaxHP;
                bool cast = false;
                BossBoons.HoldForTest();
                foreach (var step in Cast(key, ok => cast = ok)) yield return step;
                if (!cast) { log($"  {name} cannot be used here: {FusionGameplay.BoonStatusForTest}"); continue; }
                float once = FusionGameplay.BoonRecharge(key);
                foreach (var step in Wait(.9f)) yield return step;
                tried++;
                Refill(); Hold(); Whole();
                BossBoons.HoldForTest();
                BossBoons.Take(new BossBoons.Held { Entry = BossBoons.Of(Boon.Twin), Key = key, Keystone = name });
                int released = FusionGameplay.BoonRepeats;
                foreach (var step in Cast(key, ok => cast = ok)) yield return step;
                float twice = FusionGameplay.BoonRecharge(key);
                foreach (var step in Wait(.9f)) yield return step;
                bool again = FusionGameplay.BoonRepeats == released + 1, slower = Is(twice, once * 1.5, .1), kept2 = FusionGameplay.BoonRecharge(key) <= twice;
                twins += again ? 1 : 0; longer += slower && kept2 ? 1 : 0;
                BossBoons.HoldForTest();
                BossBoons.Take(new BossBoons.Held { Entry = BossBoons.Of(Boon.Hungry), Key = key, Keystone = name });
                Refill(); Hold();
                float left = FusionGameplay.BoonRecharge(key);
                bool ate = left > 0f;
                if (tried <= 6) { Kill(ring[ring.Count - 1]); ate &= FusionGameplay.BoonRecharge(key) <= 0f; }
                hungry += ate ? 1 : 0;
                if (!again || !slower || !ate) bad += $" {name} (again {again}, {once:0.0} to {twice:0.0} s, hungry {ate}: {left:0.0})";
            }
            Check(tried >= 5 && twins == tried && longer == tried && hungry == tried, $"Twin and Hungry on {tried} keystones: {twins} again, {longer} longer, {hungry} fed.{bad}");

            string first = keystones.Select(one => one.Key).First();
            bool used = false;
            string Usable() => first;
            foreach (var (key, name) in keystones)
            {
                Refill(); Hold(); Whole(); BossBoons.HoldForTest();
                foreach (var step in Cast(key, ok => used = ok)) yield return step;
                if (used && FusionGameplay.BoonRecharge(key) > 0f) { first = key; break; }
            }
            foreach (var step in Wait(1.5f)) yield return step;
            Fresh(Boon.BloodPrice);
            player.CurrentHP = player.CurrentMaxHP;
            int manaBefore = 0;
            foreach (var step in Wait(.5f)) yield return step;
            manaBefore = player.CurrentMana;
            FusionGameplay.BoonReadyForTest();
            if (reaver) { FusionGameplay.BoonSoulsForTest(8); FusionGameplay.BoonCorrupt(ring[0], 5); }
            used = FusionGameplay.BoonCastForTest(Usable());
            int manaAfter = player.CurrentMana;
            foreach (var step in Cast(first, _ => { })) yield return step;
            float priced = Hit(ring[0]) / (float)plain;
            Check(used && player.CurrentHP < player.CurrentMaxHP && priced > 1.2f, $"Blood Price: mana {manaBefore} to {manaAfter}, {player.CurrentHP} of {player.CurrentMaxHP} health, x{priced:0.00}");
            player.CurrentHP = player.CurrentMaxHP;
            foreach (var step in Wait(1.5f)) yield return step;

            if (reaver)
            {
                Fresh(Boon.CrownOfSouls);
                FusionGameplay.BoonSoulsForTest(5);
                float crowned = Hit(ring[0]) / (float)plain;
                FusionGameplay.BoonSoulsForTest(10);
                dealt = Hit(ring[0]);
                int after = FusionGameplay.BoonSouls;
                foreach (var step in Wait(.3f)) yield return step;
                Check(Is(crowned, 1.15) && after == 5 && By("Crown of Souls").Count >= 5 && Is(By("Crown of Souls")[0].Amount, dealt), $"Crown of Souls: x{crowned:0.00} at five, ten reap {Say("Crown of Souls")} and leave {after}");
                Fresh(Boon.Contagion);
                FusionGameplay.BoonCorrupt(ring[1], 4);
                Hit(ring[1]);
                var clean = ring.ToDictionary(one => one, one => FusionGameplay.BoonCorruption(one));
                Kill(ring[1]);
                yield return null;
                log("    " + string.Join(", ", ring.Where(one => one != null).Select(one => $"{one.Alive} {FusionGameplay.BoonCorruption(one)}")));
                Check(ring.Count(one => one != null && one.Alive && FusionGameplay.BoonCorruption(one) == Math.Min(5, clean[one] + 4)) >= 5, $"Contagion: {ring.Count(one => one.Alive && FusionGameplay.BoonCorruption(one) == 4)} others carry the four stacks");
                Fresh(Boon.SoulTax);
                FusionGameplay.BoonSoulsForTest(3);
                BossBoons.KeystoneUsed(first, 0);
                Check(FusionGameplay.BoonSouls == 4 && Is(player.CurrentMaxHP - player.CurrentHP, player.CurrentMaxHP * .03, .1), $"Soul Tax: a Soul for {player.CurrentMaxHP - player.CurrentHP} health");
                player.CurrentHP = player.CurrentMaxHP;
                Fresh(Boon.BlackEcho);
                int ready = 0;
                for (int i = 0; i < 60; i++)
                {
                    FusionGameplay.BoonCooldownForTest(first, 20f);
                    BossBoons.KeystoneUsed(first, 0, payoff: true);
                    foreach (var step in Wait(.08f)) yield return step;
                    if (FusionGameplay.BoonRecharge(first) <= 0f) ready++;
                }
                Check(ready is >= 7 and <= 31, $"Black Echo: {ready} of 60 ready again");
            }
            if (paladin)
            {
                Fresh(Boon.MorningStar);
                dealt = Hit(ring[0]);
                player.CurrentHP = player.CurrentMaxHP / 2;
                int half = player.CurrentHP;
                FusionGameplay.BoonOrbs(1, 1);
                foreach (var step in Wait(.4f)) yield return step;
                Check(By("Morning Star").Count == 1 && By("Morning Star")[0].Amount >= dealt * .39 && By("Morning Star")[0].Amount <= dealt * .5 && player.CurrentHP > half, $"Morning Star: {Say("Morning Star")} of {dealt}, healed {player.CurrentHP - half}");
                Fresh(Boon.LingeringEclipse);
                var before = FusionGameplay.BoonOrbsForTest;
                FusionGameplay.BoonClearOrbsForTest();
                BossBoons.EclipseSpent();
                foreach (var step in Wait(.8f)) yield return step;
                Check(FusionGameplay.BoonOrbsForTest == (2, 2), $"Lingering Eclipse: {FusionGameplay.BoonOrbsForTest} orbs come back");
                Fresh(Boon.Martyr);
                FusionGameplay.BoonClearOrbsForTest();
                player.CurrentHP = player.CurrentMaxHP;
                Taken(50, ring[0]); Taken(50, ring[0]);
                yield return null; yield return null;
                var orbs = FusionGameplay.BoonOrbsForTest;
                Check(orbs.Sun + orbs.Moon == 1, $"Oath of the Martyr: two hits at once give {orbs.Sun + orbs.Moon} orb");
                Fresh(Boon.ShatteredFaith);
                FusionGameplay.BoonSunderForTest(ring[1], 5);
                foreach (var step in Wait(.1f)) yield return step;
                int stacks = FusionGameplay.BoonSunder(ring[1]);
                Hit(ring[1]);
                Kill(ring[1]);
                foreach (var step in Wait(.4f)) yield return step;
                Check(stacks == 5 && By("Shattered Faith").Count >= 5 && Is(By("Shattered Faith")[0].Amount, Big * .15), $"Shattered Faith: {stacks} stacks, {Say("Shattered Faith")}");
            }
            if (druid)
            {
                Fresh(Boon.TurningSeasons);
                dealt = Hit(ring[0]);
                player.CurrentHP = player.CurrentMaxHP / 2;
                int half = player.CurrentHP;
                BossBoons.KeystoneUsed(first, 0);
                int spring = player.CurrentHP - half;
                BossBoons.KeystoneUsed(first, 0);
                foreach (var step in Wait(.6f)) yield return step;
                BossBoons.KeystoneUsed(first, 0);
                float autumn = Hit(ring[0]) / (float)plain;
                float calm = Swing(ring[1]);
                BossBoons.KeystoneUsed(first, 0);
                float winter = Swing(ring[1]) / calm;
                Check(spring > 0 && By("Summer").Count >= 5 && Is(By("Summer")[0].Amount, dealt * 1.2) && Is(autumn, 1.4) && FusionGameplay.BoonWardForTest > 0 && Is(winter, 1.4),
                    $"Turning Seasons: heals {spring}, burns {Say("Summer")}, x{autumn:0.00}, ward {FusionGameplay.BoonWardForTest} and swings x{winter:0.00}");
                Fresh(Boon.GatheringStorm);
                for (int i = 0; i < 3; i++) dealt = Hit(ring[0], type: GameData.DamageType.Elemental);
                foreach (var step in Wait(.4f)) yield return step;
                Check(By("Gathering Storm").Count >= 5 && Is(By("Gathering Storm")[0].Amount, dealt * 1.2), $"Gathering Storm: {Say("Gathering Storm")} from {dealt}");
                Fresh(Boon.CreepingBloom);
                FusionGameplay.BoonTicksForTest(() => { for (int i = 0; i < 4; i++) dealt = Hit(ring[0], type: GameData.DamageType.Poison); });
                foreach (var step in Wait(.3f)) yield return step;
                Check(By("Creeping Bloom").Count >= 5 && Is(By("Creeping Bloom")[0].Amount, dealt * 2.0), $"Creeping Bloom: {Say("Creeping Bloom")} from ticks of {dealt}");
                var wolf = ring[ring.Count - 1];
                var master = wolf.Master;
                Fresh(Boon.PackHunt);
                wolf.Master = caster;
                int bite = 0;
                for (int i = 0; i < 4; i++) { int was = ring[0].MyStats.CurrentHP; ring[0].DamageMe(100000, false, GameData.DamageType.Physical, wolf, false, false, 100000); bite = Math.Max(bite, was - ring[0].MyStats.CurrentHP); }
                wolf.Master = master;
                foreach (var step in Wait(.7f)) yield return step;
                Check(By("The Pack Hunts").Count == 3, $"The Pack Hunts: {Say("The Pack Hunts")} after four bites of {bite}");
            }

            // --- All at once ---------------------------------------------------------------------------------------------------------
            Fresh(BossBoons.All.Where(one => one.Sort != BossBoons.Sort.Keystone && one.Boon != Boon.Undertaker && one.Boon != Boon.CorpseBloom && one.Boon != Boon.GraveHarvest).Select(one => one.Boon).ToArray());
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 60; i++) { Hit(ring[0], 1000, i % 3 == 0 ? GameData.DamageType.Physical : GameData.DamageType.Elemental, i % 3 == 0); Hold(); yield return null; }
            foreach (var step in Wait(1.5f)) yield return step;
            log($"  with everything held, 60 hits made {struck.Count} strikes in {watch.Elapsed.TotalSeconds:0.0} s: {string.Join(", ", struck.GroupBy(one => one.Name).Select(group => $"{group.Key} {group.Count()}"))}");
            Check(struck.Count is > 50 and < 1500, "boons never set each other off without end");

            // --- The panels, from a real boss --------------------------------------------------------------------------------------------
            foreach (var one in ring) if (one != null && one.Alive) Kill(one);
            BossBoons.HoldForTest();
            var boss = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene == active && DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>()).FirstOrDefault(one => one != null && one.Alive && one.MyStats.CurrentHP > 0);
            Check(boss != null, "a boss to defeat");
            if (boss != null)
            {
                string who = DungeonClear.BossName(boss.MyNPC);
                Place(caster, boss.transform.position + 3f * Vector3.back);
                Physics.SyncTransforms();
                for (int i = 0; i < 200 && boss != null && boss.Alive; i++)
                {
                    boss.Invulnerable = false;
                    boss.MagicDamageMe(boss.MyNPC.AggroTable.Any(slot => slot != null && slot.Player == caster) ? (int)Math.Min(1000000000L, boss.MyStats.CurrentMaxHP * 10L) : 50, true, GameData.DamageType.Magic, caster, 0f, 0);
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(1f);
                Check(BossBoons.Offer?.Count == 3, $"{who} falls and offers three boons");
                BossBoons.BossFell(who);
                Check(BossBoons.Waiting == 1, "but only once in a visit");
                float calm = Time.realtimeSinceStartup + 20f;
                while (Time.realtimeSinceStartup < calm && GameData.InCombat) { GameData.InCombat = false; yield return new WaitForSecondsRealtime(.2f); }
                GameData.InCombat = false;
                BoonPanel.ShowForTest(false);
                yield return new WaitForSecondsRealtime(.3f);
                GameData.InCombat = false;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-boon-choice.png"));
                yield return new WaitForSecondsRealtime(.7f);
                var shown = BossBoons.Offer.Select(one => one.Name).ToArray();
                var essence = EquipmentEnchantments.Essence();
                foreach (var slot in GameData.PlayerInv.StoredSlots) if (EquipmentEnchantments.IsMaterial(slot.MyItem?.Id)) { slot.MyItem = GameData.PlayerInv.Empty; slot.Quantity = 1; }
                Check(!BossBoons.Reroll(out string poor), "no reroll without essence: " + poor);
                DungeonContracts.Give(GameData.PlayerInv, new List<(Item, int)> { (essence, 20) }, out _);
                Check(BossBoons.Reroll(out _) && EquipmentEnchantments.CountEssence(GameData.PlayerInv) == 15 && BossBoons.RerollCost == 10 && !BossBoons.Offer.Any(one => shown.Contains(one.Name)), $"5 essence draws three others, the next costs {BossBoons.RerollCost}");
                var pick = BossBoons.Offer[0];
                Check(BossBoons.Choose(pick) && BossBoons.Mine.Single().Same(pick) && BossBoons.Offer == null, $"one is taken: {pick.Name}");
                BossBoons.HoldForTest(Boon.GreedyBargain, Boon.EchoingBlow, reaver ? Boon.CrownOfSouls : paladin ? Boon.MorningStar : Boon.TurningSeasons);
                BossBoons.Grant(null);
                Check(BossBoons.Offer?.Count == 4 && BossBoons.Picks == 2, "a Greedy Bargain offers four, to take two");
                BoonPanel.ShowForTest(false);
                GameData.InCombat = false;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-boon-four.png"));
                yield return new WaitForSecondsRealtime(.7f);
                BossBoons.Choose(BossBoons.Offer[0]);
                BossBoons.Choose(BossBoons.Offer[0]);
                Check(BossBoons.Offer == null && BossBoons.Mine.Count == 5, "and both are held");
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>()) { npc.enabled = false; npc.CurrentAggroTarget = null; }
                BoonPanel.ShowForTest(true);
                for (int i = 0; i < 90; i++) { GameData.InCombat = false; yield return null; }
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-boon-list.png"));
                yield return new WaitForSecondsRealtime(.7f);
            }
            GameData.InCombat = false;
            bool reset = DungeonClear.BeginRun();
            log($"  the area is reset: {reset}");
            if (!reset) BossBoons.NewVisit();
            Check(BossBoons.Mine.Count == 0 && BossBoons.Waiting == 0, "resetting the area takes them all away");
            BossBoons.Struck = null;
            BossBoons.ExactForTest = false;
        }
    }
}
