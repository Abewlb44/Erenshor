using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // bosslinks=list: which bosses of the dungeon can be linked. bosslinks=rage: the bonds, and one defeated too early.
    // bosslinks=pair: both brought down together, and their treasure.
    internal static class BossLinksTest
    {
        private static WaitForSecondsRealtime Wait(float seconds) => new WaitForSecondsRealtime(seconds);

        internal static IEnumerable<object> Steps(string which, string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            BossLinks.Paused = false;
            float until = Time.realtimeSinceStartup + 25f;
            bool on = BossLinks.On(scene, tier);
            while (!BossLinks.Formed && Time.realtimeSinceStartup < until && (on || Time.realtimeSinceStartup < until - 17f)) yield return Wait(.5f);
            log($"  LIST {scene}: {string.Join(", ", BossLinks.FreeForTest(scene))}");
            log($"  tiers: {string.Join(", ", Enumerable.Range(1, 10).Select(level => level + " " + (BossLinks.On(scene, level) ? BossLinks.NameOf(BossLinks.BondOf(scene, level)) : "-")))}");
            Check(BossLinks.Formed == on, $"linked here: {BossLinks.Formed}, meant to be {on}");
            if (which == "list" || !BossLinks.Formed) yield break;

            var pair = BossLinks.Pair.ToArray();
            string Of(Character who) => DungeonClear.BossName(who.MyNPC);
            Vector3 home1 = pair[1].transform.position;
            void Live() { if (me.Alive) player.CurrentHP = 5000000; }
            IEnumerable<object> For(float seconds) { for (float end = Time.time + seconds; Time.time < end;) { Live(); yield return null; } }
            void Hit(Character who, float share, bool magic = true)
            {
                int amount = Math.Max(1, Mathf.RoundToInt(who.MyStats.CurrentMaxHP * share));
                if (magic) who.MagicDamageMe(amount, true, GameData.DamageType.Magic, me, 0f, amount); else who.DamageMe(amount, true, GameData.DamageType.Physical, me, false, false, amount);
            }
            // The average loss of a few equal hits; the health is put back.
            float Loss(Character who, bool magic)
            {
                int full = who.MyStats.CurrentHP;
                float sum = 0f;
                for (int i = 0; i < 12; i++) { int had = who.MyStats.CurrentHP; Hit(who, .002f, magic); sum += had - who.MyStats.CurrentHP; }
                who.MyStats.CurrentHP = full;
                return sum / 12f;
            }
            float Share(Character who) => who.MyStats.CurrentHP / (float)who.MyStats.CurrentMaxHP;
            log($"  pair: {Of(pair[0])} and {Of(pair[1])}, {Vector3.Distance(pair[0].transform.position, pair[1].transform.position):0} m apart, {BossLinks.NameOf(BossLinks.Kind)}");
            var near = ZoneEvents.Around(pair[0].transform.position, 40f, 6f);
            me.transform.position = near + .2f * Vector3.up;
            Physics.SyncTransforms();
            foreach (var step in For(1f)) yield return step;
            // A boss that resists the whole spell was not hurt and stays where it is, so go on until something lands.
            int whole = pair[0].MyStats.CurrentHP, tries = 0;
            for (; tries < 40 && pair[0].MyStats.CurrentHP >= whole; tries++) { Hit(pair[0], .01f, tries % 2 == 0); yield return null; }
            Check(pair[0].MyStats.CurrentHP < whole, $"{Of(pair[0])} is hurt after {tries} hits");
            pair[0].MyNPC.ForceAggroOn(me);
            foreach (var step in For(2f)) yield return step;
            float apart = Vector3.Distance(pair[0].transform.position, pair[1].transform.position);
            Check(BossLinks.Fighting && pair[1].Alive && apart < 30f, $"{Of(pair[1])} came ({apart:0} m away)");
            Check(pair[1].MyNPC.CurrentAggroTarget != null, $"and fights ({pair[1].MyNPC.CurrentAggroTarget?.name})");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-links-{which}-fight.png"));
            foreach (var step in For(1f)) yield return step;

            if (which == "rage")
            {
                BossLinks.SetForTest(BossLinks.Bond.Even);
                pair[0].MyStats.CurrentHP = pair[0].MyStats.CurrentMaxHP; pair[1].MyStats.CurrentHP = pair[1].MyStats.CurrentMaxHP;
                float open = Loss(pair[0], true);
                pair[0].MyStats.CurrentHP = Mathf.RoundToInt(pair[0].MyStats.CurrentMaxHP * .8f);
                float held = Loss(pair[0], true);
                Check(open > 0f && held / open > .25f && held / open < .5f, $"Even Guard: the one with less health is guarded (x{held / Math.Max(1f, open):0.00})");
                pair[0].MyStats.CurrentHP = pair[0].MyStats.CurrentMaxHP;

                BossLinks.SetForTest(BossLinks.Bond.Turning);
                bool before = BossLinks.GuardedForTest(pair[0], true);
                Check(before != BossLinks.GuardedForTest(pair[1], true), "Turning Shield: exactly one has it");
                BossLinks.TurnForTest();
                foreach (var step in For(.6f)) yield return step;
                Check(before != BossLinks.GuardedForTest(pair[0], true), "and it passes on");
                yield return null;
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-links-rage-shield.png"));
                foreach (var step in For(.6f)) yield return step;

                BossLinks.SetForTest(BossLinks.Bond.Wards);
                foreach (var boss in pair)
                {
                    bool steel = BossLinks.GuardedForTest(boss, false);
                    float weapons = Loss(boss, false), magic = Loss(boss, true);
                    log($"  {Of(boss)}: weapons {weapons:0}, magic {magic:0}, wards off {(steel ? "weapons" : "magic")}");
                    Check(steel != BossLinks.GuardedForTest(boss, true), $"Split Wards: {Of(boss)} wards off one of them");
                }

                BossLinks.SetForTest(BossLinks.Bond.Blood);
                foreach (var boss in pair) boss.MyStats.CurrentHP = Mathf.RoundToInt(boss.MyStats.CurrentMaxHP * .7f);
                for (int i = 0; i < 4; i++) { foreach (var boss in pair) Hit(boss, .0001f); foreach (var step in For(1f)) yield return step; }
                float kept = Share(pair[1]);
                Check(kept < .72f, $"Blood Bond: both hurt, nothing heals ({kept:P1})");
                foreach (var step in For(11f)) yield return step;
                Check(Share(pair[1]) > kept + .015f, $"left alone they heal ({kept:P1} to {Share(pair[1]):P1})");

                foreach (var boss in pair) boss.MyStats.CurrentHP = Mathf.RoundToInt(boss.MyStats.CurrentMaxHP * .6f);
                for (int i = 0; i < 200 && pair[0].Alive; i++) { pair[0].MyStats.CurrentHP = Math.Min(pair[0].MyStats.CurrentHP, 1); Hit(pair[0], 1f, i % 2 == 0); Live(); yield return null; }
                Check(!pair[0].Alive, $"{Of(pair[0])} is defeated first");
                foreach (var step in For(1f)) yield return step;
                Check(BossLinks.Enraged && BossLinks.Survivor == pair[1] && Share(pair[1]) > .7f, $"{Of(pair[1])} is enraged and healed to {Share(pair[1]):P0}");
                Check(!BossLinks.Pays(pair[1]), "and their treasure is lost");
                ScreenCapture.CaptureScreenshot(Path.Combine(home, "ascendant-links-rage-enraged.png"));
                foreach (var step in For(1f)) yield return step;
                yield break;
            }

            // Leaving the fight sends the called one home.
            foreach (var boss in pair) boss.MyStats.CurrentHP = Mathf.RoundToInt(boss.MyStats.CurrentMaxHP * .25f);
            foreach (var step in For(.5f)) yield return step;
            for (int i = 0; i < 200 && pair[0].Alive; i++) { pair[0].MyStats.CurrentHP = Math.Min(pair[0].MyStats.CurrentHP, 1); Hit(pair[0], 1f, i % 2 == 0); Live(); yield return null; }
            foreach (var step in For(1f)) yield return step;
            Check(!pair[0].Alive && !BossLinks.Enraged && BossLinks.Survivor == pair[1], $"with both low, {Of(pair[1])} is not enraged");
            Check(BossLinks.Pays(pair[1]), "it carries their treasure");
            var table = pair[1].GetComponent<LootTable>();
            for (int i = 0; i < 200 && pair[1] != null && pair[1].Alive; i++) { pair[1].MyStats.CurrentHP = Math.Min(pair[1].MyStats.CurrentHP, 1); Hit(pair[1], 1f, i % 2 == 0); Live(); yield return null; }
            foreach (var step in For(1.5f)) yield return step;
            log($"  it left: {string.Join(", ", (table?.ActualDrops ?? new List<Item>()).Where(item => item != null).Select(item => item.ItemName))}");
            Check(table != null && table.ActualDrops.Any(item => item != null && DungeonLoot.IsDungeonGear(item)), "with a piece of the dungeon's gear");
            Check(!BossLinks.Fighting, "the fight is over");
        }
    }
}
