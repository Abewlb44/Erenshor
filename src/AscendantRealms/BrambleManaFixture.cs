#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private static Func<Character, int> BrambleFixtureRoll;

        private IEnumerable<object> VerifyBrambleAndMana(Stats player, Character enemy, GrandAtlas atlas, Vector3 position)
        {
            VerifyKeystoneManaIncrease(player);
            TrimBramblePoison(player);
            bramblePoisonMisses.Remove(enemy);
            RequirePaladinTest(!RollBramblePoison(enemy, 15) && !RollBramblePoison(enemy, 30)
                && RollBramblePoison(enemy, 44) && !RollBramblePoison(enemy, 15) && RollBramblePoison(enemy, 29),
                "Poison rolls start at 15%, advance by 15 points per miss, and reset on success");
            RequirePaladinTest(Enumerable.Range(0, 7).Select(_ => RollBramblePoison(enemy, 99))
                .SequenceEqual(new[] { false, false, false, false, false, false, true }),
                "Six consecutive misses guarantee poison on the seventh damaging volley");
            RequirePaladinTest(atlas.RestoreNode(3, 0) && atlas.RestoreNode(3, 19), "Unlocked Bramble Arrowstorm");
            RequirePaladinTest(Enumerable.Range(0, 11).Select(BrambleVolleys)
                .SequenceEqual(new[] { 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5 }), "Checked the volley count at every fusion rank");
            player.Myself.Invulnerable = true;
            player.CurrentHP = player.CurrentMaxHP;
            player.Myself.Alive = true;
            Vector3 initialEnemyPosition = enemy.transform.position;
            HoldTierBenchmarkRegeneration(enemy);
            int resistance = enemy.MyStats.GetCurrentPR();
            RequirePaladinTest(resistance > 0, "The native enemy has poison resistance");
            var arrows = new List<int>();
            var ticks = new List<int>();
            ObserveSchoolComponent = (branch, node, element, name, target, amount, dealt) =>
            {
                if ((branch, node) != (3, 19) || target != enemy) return;
                if (element == GameData.DamageType.Physical) arrows.Add(dealt);
                if (name == BramblePoisonName) ticks.Add(amount);
            };
            foreach (int rank in new[] { 0, 4, 10 })
            {
                arrows.Clear();
                ticks.Clear();
                bramblePoisonMisses.Clear();
                int rolls = 0;
                BrambleFixtureRoll = target => target != enemy ? 99 : rolls++ % 2 == 0 ? 99 : 20;
                enemy.MyStats.CurrentHP = enemy.MyStats.CurrentMaxHP;
                enemy.MyNPC.CurrentAggroTarget = player.Myself;
                Vector3 enemyPosition = enemy.transform.position;
                player.Myself.transform.position = position;
                int mana = EffectiveKeystoneMana(3, 19, rank, player.Level, player);
                player.CurrentMana = Math.Max(player.GetCurrentMaxMana(), mana);
                int before = player.CurrentMana;
                ReleaseKeystone(player, 3, 19, rank, mana, enemy, player.Myself, null);
                RequirePaladinTest(before - player.CurrentMana == mana, $"Bramble +{rank} spent its calculated {mana} mana");
                float deadline = Time.time + 10f;
                int expectedTicks = BrambleVolleys(rank) / 2 * BramblePoisonSeconds;
                while ((arrows.Count < BrambleVolleys(rank) || ticks.Count < expectedTicks) && Time.time < deadline)
                {
                    player.Myself.transform.position = position;
                    enemy.transform.position = initialEnemyPosition;
                    enemy.MyNPC.CurrentAggroTarget = player.Myself;
                    yield return null;
                }
                PaladinLog($"BRAMBLE +{rank}: {rolls} rolls, arrows {string.Join(",", arrows)}, ticks {string.Join(",", ticks)}, enemy moved {Vector3.Distance(enemyPosition, enemy.transform.position):0.##}m");
                RequirePaladinTest(arrows.Count == BrambleVolleys(rank) && arrows.All(dealt => dealt > 0)
                    && ticks.Count == expectedTicks && rolls == arrows.Count,
                    $"Bramble +{rank} landed {arrows.Count} volleys and {ticks.Count} ticks on the native enemy");
                int[] expectedStacks = arrows.Where((_, index) => index % 2 == 1)
                    .Select(dealt => Scale(dealt, WorldrootGameplay.SpellSchoolDamage(player, AtlasStat.PoisonDamage))).ToArray();
                RequirePaladinTest(ticks.Sum() == expectedStacks.Sum(), "Poison stacks inherited damage from their own physical volleys");
                int reduced = Math.Max(0, resistance - BrambleResistanceLoss);
                RequirePaladinTest(enemy.MyStats.GetCurrentPR() == (rank >= BrambleResistanceRank ? reduced : resistance),
                    $"Bramble +{rank} showed the correct resistance during the volley sequence");
            }
            ObserveSchoolComponent = null;
            BrambleFixtureRoll = null;

            int ComparePoisonHit()
            {
                int before = enemy.MyStats.CurrentHP;
                enemy.MagicDamageMe(300, true, GameData.DamageType.Poison, player.Myself, 0f, 300);
                return before - enemy.MyStats.CurrentHP;
            }
            int reducedHit = ComparePoisonHit();
            float expiry = Time.time + BrambleResistanceSeconds + .5f;
            while (HasPoisonMarker(enemy, EnemyDebuff.BrambleResistance) && Time.time < expiry) yield return null;
            int normalHit = ComparePoisonHit();
            RequirePaladinTest(enemy.MyStats.GetCurrentPR() == resistance && reducedHit > normalHit,
                $"After the icon expired, native poison damage returned to {normalHit} from {reducedHit}");
            RequirePaladinTest(RollBramblePoison(enemy, 20) && !RollBramblePoison(enemy, 20),
                "The last missed volley carried its bonus across the end of the cast and reset after its next proc");
        }

        private IEnumerable<object> VerifyMeterAndRebirthScrolls()
        {
            foreach (bool boss in new[] { false, true })
            foreach (int tier in new[] { 0, 10 })
            {
                float cap = HeroicRewards.BoostDropChance((boss ? 1f / 108 : 1f / 216) * .6f, tier);
                RequirePaladinTest(RebirthScrollDrops(boss, tier, cap - .000001f) && !RebirthScrollDrops(boss, tier, cap + .000001f),
                    $"The {(boss ? "boss" : "regular enemy")} Rebirth Scroll chance was 40% lower at Heroic Tier {tier}");
            }
            var inventory = GameData.PlayerInv.InvWindow;
            inventory.SetActive(true);
            AscendantRealmsPlugin.ShowCombatMeterFixture(healing: false);
            yield return null;
            Canvas.ForceUpdateCanvases();
            var meterWindow = AscendantRealmsPlugin.CombatMeterFixtureWindow;
            RequirePaladinTest(meterWindow != null, "Created the meter on the native inventory canvas");
            bool controls = meterWindow.VerifyControls(out var layout);
            RequirePaladinTest(controls, $"The meter resized, locked both drag handles, and changed background opacity ({layout})");
            RequirePaladinTest(meterWindow.VerifyRateColumns(), "Rows show exact whole-number DPS and HPS between amount and share; the checkbox toggles the setting");
            bool foreground = meterWindow.VerifyInventoryOverlap(inventory, out var overlap);
            RequirePaladinTest(foreground, $"Inventory and meter overlapped in the native canvas with inventory in front ({overlap})");
            var resetMeter = new CombatMeter { ResetBetweenFights = true };
            resetMeter.Advance(10, true);
            resetMeter.Record("a", "Damage", null, GameData.DamageType.Magic, 80, false);
            resetMeter.Record("b", "Healing", null, GameData.DamageType.Magic, 90, true);
            resetMeter.Advance(20, false);
            RequirePaladinTest(resetMeter.Damage == 80 && resetMeter.Healing == 90 && resetMeter.Seconds == 10,
                "The meter kept the previous fight visible while out of combat");
            resetMeter.Record("a", "Opening hit", null, GameData.DamageType.Magic, 24, false, combatEventTime: 30);
            resetMeter.Advance(30, true);
            resetMeter.Advance(40, false);
            RequirePaladinTest(resetMeter.Damage == 24 && resetMeter.Healing == 0 && resetMeter.Seconds == 10,
                "Automatic reset cleared both tabs and the timer while retaining the opening hit");
            resetMeter.ResetBetweenFights = false;
            resetMeter.Advance(50, true);
            resetMeter.Record("a", "Next fight", null, GameData.DamageType.Magic, 12, false);
            resetMeter.Advance(60, false);
            RequirePaladinTest(resetMeter.Damage == 36 && resetMeter.Seconds == 20,
                "Unticking automatic reset kept totals and accumulated combat time across fights");
        }

        private void VerifyKeystoneManaIncrease(Stats player)
        {
            var native = SpellConstellations.CatalogForClass(player.CharacterClass)
                .Where(spell => spell.RequiredLevel == 35 && spell.ManaCost > 0)
                .OrderByDescending(spell => spell.ManaCost).ToArray();
            RequirePaladinTest(native.Length > 0, "Loaded the native level-35 Druid mana benchmarks");
            PaladinLog("VANILLA " + string.Join(", ", native.Take(6).Select(spell => $"{spell.SpellName} {spell.ManaCost} mana")));
            RequirePaladinTest(EffectiveKeystoneMana(3, 19, 10, player.Level, null) > native[0].ManaCost,
                "A top-rank major attack costs more mana than the most expensive native level-35 Druid spell");
            foreach (var (branch, node) in AllKeystones())
            {
                var role = EndStars[branch, node - 18];
                var control = KeystoneControlStyle(branch, node);
                var support = ManaSupportStyle(branch, node);
                int previous = 95;
                if (KeystoneImpactStyle(branch, node) != ImpactStyle.None
                    || control is ControlStyle.Bramble or ControlStyle.Canopy || IsLivingFortress(branch, node)) previous = 235;
                else if (support == ManaSupport.Lucid) previous = 170;
                else if (support != ManaSupport.None) previous = 90;
                else if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact || IsMountainHeart(branch, node)) previous = 110;
                else if (RequiresEnemy(role)) previous = 180;
                else if (role == Ability.Summon) previous = 140;
                else if (role == Ability.Companion && KeystoneCompanionStyle(branch, node) != CompanionStyle.Bond) previous = 155;
                int oldBase = Scale(KeystoneBaseMana(branch, node, player.Level), previous);
                var costs = new List<int>();
                for (int rank = 0; rank <= 10; rank++)
                {
                    int oldCost = WorldrootGameplay.PreviousLinearKeystoneMana(oldBase, rank, player);
                    int newCost = EffectiveKeystoneMana(branch, node, rank, player.Level, player);
                    costs.Add(newCost);
                    if (IsRebirthRescue(branch, node) ? newCost != 0 : newCost <= oldCost)
                        throw new InvalidOperationException($"Unexpected mana cost for {GrandAtlas.Name(branch, node)} +{rank}: {oldCost} → {newCost}");
                }
                if (!IsRebirthRescue(branch, node) && costs[10] - costs[9] <= costs[1] - costs[0])
                    throw new InvalidOperationException($"Tier costs failed to accelerate for {GrandAtlas.Name(branch, node)}");
                PaladinLog($"COST {GrandAtlas.Name(branch, node)} Base {costs[0]} / +5 {costs[5]} / +10 {costs[10]}");
            }
            foreach (var art in PaladinPrototypeArts)
            {
                int previous = Scale(PaladinArts[(int)art].Mana, IsPaladinAttack(art) ? 180 : 95);
                for (int rank = 0; rank <= 10; rank++)
                    if (PaladinMana(art, rank, player) <= WorldrootGameplay.PreviousLinearKeystoneMana(previous, rank, player))
                        throw new InvalidOperationException($"Mana cost failed to rise for {PaladinArtName(art)} +{rank}");
                PaladinLog($"COST {PaladinArtName(art)} Base {PaladinMana(art, 0, player)} / +5 {PaladinMana(art, 5, player)} / +10 {PaladinMana(art, 10, player)}");
            }
            RequirePaladinTest(true, "Verified all 40 Druid and all four Paladin keystone mana costs at all 11 ranks");
        }
    }
}
#endif
