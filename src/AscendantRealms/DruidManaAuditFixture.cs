#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private void VerifyDruidManaCosts(Stats player)
        {
            var spells = GameData.SpellDatabase.SpellDatabase.Where(spell => spell != null && !spell.WornEffect
                && SpellConstellations.IsForClass(spell, player.CharacterClass)).ToArray();
            int priced = 0;
            foreach (var spell in spells.Where(spell => spell.Id != null && spell.Id.All(char.IsDigit)))
            {
                if (spell.ManaCost <= 0)
                {
                    if (WorldrootGameplay.CastingManaAtRank(spell, player, 10) != 0) throw new InvalidOperationException(spell.SpellName + " was originally free.");
                    continue;
                }
                int baseline = WorldrootGameplay.CastingManaAtRank(spell, player, 0);
                int last = baseline;
                for (int rank = 1; rank <= FusionLedger.MaxRank; rank++)
                {
                    int cost = WorldrootGameplay.CastingManaAtRank(spell, player, rank);
                    if (cost < last) throw new InvalidOperationException($"{spell.SpellName} became cheaper at +{rank}.");
                    last = cost;
                }
                if (last <= baseline) throw new InvalidOperationException(spell.SpellName + " fusion didn't add mana cost.");
                priced++;
                PaladinLog($"DRUID MANA|{spell.SpellName}|{spell.RequiredLevel}|{spell.ManaCost}|{baseline}|{last}");
            }
            RequirePaladinTest(priced >= 50, $"Audited Base through +10 costs for {priced} native Druid spells");

            var owner = player.Myself;
            var heal = spells.First(spell => spell.SpellName == "Minor Healing");
            var previous = ledger;
            int storedMana = player.CurrentMana, storedHp = player.CurrentHP;
            string scratch = PaladinFixtureOutput + ".druid-mana-0744";
            try
            {
                ledger = new FusionLedger(scratch);
                foreach (int rank in new[] { 0, 10 })
                {
                    string key = SpellKey(heal);
                    if (rank == 10)
                        RequirePaladinTest(ledger.AddCopies(key, FusionLedger.MaxCopies) && ledger.UpgradeAll(key) && ledger.Rank(key) == rank,
                            "Prepared +10 Minor Healing in the isolated fusion ledger");
                    int expected = WorldrootGameplay.EffectiveCastingMana(heal, player);
                    player.CurrentMana = player.GetCurrentMaxMana();
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 2);
                    int before = player.CurrentMana;
                    var vessel = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                    vessel.CreateSpellChargeEffect(heal, player.transform, player, owner.MySpells, 60f, true, false, 1f);
                    try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(vessel, null); }
                    finally { UnityEngine.Object.Destroy(vessel.gameObject); }
                    RequirePaladinTest(before - player.CurrentMana == expected,
                        $"Minor Healing +{rank} spent {before - player.CurrentMana} mana and its live preview used {expected}");
                }
            }
            finally
            {
                ledger = previous;
                player.CurrentMana = storedMana;
                player.CurrentHP = storedHp;
                File.Delete(scratch);
                File.Delete(scratch + ".lock");
            }
        }

        private void MeasureEndgameDruidMana(Stats player)
        {
            var heroic = HeroicProgression.Connect(out string status);
            RequirePaladinTest(heroic != null && heroic.EnsureProfile(player), "Loaded the cloned Druid and Heroic AA definitions " + status);
            var provider = heroic.Provider;
            var ranks = (Dictionary<string, int>)AccessTools.Field(provider, "PurchasedAARanks").GetValue(null);
            var savedRanks = ranks.ToArray();
            var all = heroic.Abilities(player, false).ToArray();
            var aaBonus = AccessTools.DeclaredMethod(provider, "GetAARankBonusValue", new[] { typeof(string), typeof(Dictionary<string, int>) });
            var atlas = new GrandAtlas();
            atlas.SetBudget(GrandAtlas.Cap);
            // Cosmic primary, Worldroot secondary, Stormcaller tertiary, Spiritwalker fourth.
            foreach (int branch in new[] { 19, 8, 4, 0, 3, 1, 16, 7 })
                for (int node = 0; node < GrandAtlas.NodeCount; node++)
                    RequirePaladinTest(atlas.BuyPath(branch, node) || atlas.Owned[branch, node], $"Atlas {branch}/{node}");
            RequirePaladinTest(atlas.Spent == GrandAtlas.Cap, "Spent all 256 Atlas points through legal paths and family budgets");
            var atlasField = AccessTools.Field(typeof(WorldrootGameplay), "store");
            var oldAtlas = atlasField.GetValue(worldroot);
            var oldMastery = currentMastery;
            var regen = AccessTools.DeclaredMethod(typeof(Stats), "RegenEffects", new[] { typeof(float) });
            var maxManaField = AccessTools.Field(typeof(Stats), "CurrentMaxMana");
            int mana = player.CurrentMana;
            bool combat = GameData.InCombat;
            string scratch = PaladinFixtureOutput + ".mana-audit";
            try
            {
                File.WriteAllText(scratch + ".atlas", "AscendantRealms atlas v4\nxp:" + GrandAtlas.MaxAtlasXp + "\n"
                    + string.Concat(atlas.OrderedAllocations.Select(node => $"{node.Branch}:{node.Node}\n")));
                atlasField.SetValue(worldroot, new AtlasStore(scratch + ".atlas"));
                ranks.Clear();
                foreach (var aa in all) ranks[aa.Name] = aa.MaxRank;
                foreach (var aa in all.Where(aa => aa.Description.IndexOf("mana", StringComparison.OrdinalIgnoreCase) >= 0
                    || aa.Name.Contains("Wisdom") || aa.Name.Contains("Intelligence")))
                    PaladinLog($"AA|{aa.Name}|{aa.MaxRank}|{aaBonus?.Invoke(null, new object[] { aa.Name, ranks })}|{aa.Description}");
                var activeAbilities = heroic.Abilities(player, true).ToArray();
                var surge = activeAbilities.Single(aa => aa.Name == HeroicCombatCaps.SurgeOfMana);
                foreach (var aa in activeAbilities.Where(aa => aa.Description.IndexOf("mana", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    var type = aa.Definition.GetType();
                    var strength = (int[])AccessTools.Property(type, "BuffStrengthPerRank")?.GetValue(aa.Definition);
                    var cooldown = (float[])AccessTools.Property(type, "CooldownSecondsPerRank")?.GetValue(aa.Definition);
                    PaladinLog($"ACTIVATED|{aa.Name}|{aa.MaxRank}|{strength?.LastOrDefault()}|{cooldown?.LastOrDefault()}|{aa.Description}");
                }
                var spellCatalog = SpellConstellations.CatalogForClass(player.CharacterClass);
                int[] resetCases = { 0, 30, 30 };
                for (int scenario = 0; scenario < resetCases.Length; scenario++)
                {
                    int skillRebirths = resetCases[scenario], characterRebirths = scenario == 2 ? 30 : 0;
                    int bank = skillRebirths == 0 ? 0 : 25000 + (skillRebirths - 1) * 24500;
                    int utilityBank = skillRebirths == 0 ? 0 : 34500 + (skillRebirths - 1) * 34000;
                    int runXp = skillRebirths == 0 ? 144675000 : 144655000;
                    File.WriteAllLines(scratch + ".spellxp", new[] { "AscendantRealms spell mastery v15", $"{characterRebirths}\t1\t0",
                        $"{CosmicBalanceMasteryKey}\t{runXp}\t0\t0\t{utilityBank}\t{skillRebirths}\t0\t{bank}",
                        $"{AbilityKey(4, 18)}\t{runXp}\t0\t0\t{utilityBank}\t{skillRebirths}\t0\t0" });
                    currentMastery = new SpellMasteryBook(scratch + ".spellxp");
                    player.CalcStats();
                    var now = worldroot.CurrentAtlas;
                    PaladinLog($"BUILD|{scenario}|{skillRebirths}|{characterRebirths}|{now.Spent}|{player.GetCurrentMaxMana()}|{player.GetCurrentWis()}|{now.RawPassive(AtlasStat.ManaEfficiency)}|{now.RawPassive(AtlasStat.ManaRegeneration)}|{CosmicCastMasteryMana()}");
                    foreach (var spell in spellCatalog.Where(spell => spell.ManaCost > 0 && (spell.SpellName == "Magic Bolt"
                        || spell.SpellName == "Weak Poison" || spell.SpellName == "Minor Healing" || spell.RequiredLevel >= 32)))
                        PaladinLog($"SPELL|{scenario}|{spell.SpellName}|{spell.RequiredLevel}|{spell.ManaCost}|{WorldrootGameplay.CastingManaAtRank(spell, player, 10)}|{spell.SpellChargeTime / 60f:0.##}|{UtilityIndividualRecovery(spell.Cooldown, spell, player):0.##}");
                    foreach (var (branch, node) in now.Allocations.Where(entry => GrandAtlas.IsKeystone(entry.Node)))
                        PaladinLog($"KEYSTONE|{scenario}|{GrandAtlas.Name(branch, node)}|{EffectiveKeystoneMana(branch, node, 10, player.Level, player)}|{EffectiveKeystoneRecharge(branch, node, 10):0.##}");
                    int actualPool = player.GetCurrentMaxMana();
                    foreach (int pool in new[] { actualPool, 4000, 8000, 12000 }.Distinct())
                    {
                        maxManaField.SetValue(player, pool);
                        if (scenario == 1 && pool == 8000)
                        {
                            VerifyManaSupportPayout(player, pool);
                            var utility = AccessTools.DeclaredMethod(provider, "ApplyUtilityEffect");
                            var args = utility.GetParameters().Select(parameter => parameter.ParameterType == typeof(int) ? (object)surge.MaxRank
                                : parameter.ParameterType == typeof(Character) ? player.Myself : surge.Definition).ToArray();
                            player.CurrentMana = 0;
                            utility.Invoke(null, args);
                            RequirePaladinTest(player.CurrentMana == HeroicCombatCaps.DruidSurgeOfMana(pool, 100000),
                                $"Max-rank Druid Surge of Mana restored {player.CurrentMana} mana through the live AA handler");
                        }
                        foreach (bool inCombat in new[] { true, false })
                        {
                            GameData.InCombat = inCombat;
                            int total = 0;
                            for (int tick = 0; tick < 10; tick++)
                            {
                                player.CurrentMana = 0;
                                regen.Invoke(player, new object[] { inCombat ? 1f : 50f });
                                total += player.CurrentMana;
                            }
                            PaladinLog($"REGEN|{scenario}|{pool}|{inCombat}|{total / 10f:0.##}");
                            if (inCombat) ReportEndgameRotation(player, scenario, pool, total / 30d);
                        }
                    }
                }
            }
            finally
            {
                ranks.Clear();
                foreach (var pair in savedRanks) ranks.Add(pair.Key, pair.Value);
                atlasField.SetValue(worldroot, oldAtlas);
                currentMastery = oldMastery;
                GameData.InCombat = combat;
                player.CalcStats();
                player.CurrentMana = mana;
                File.Delete(scratch + ".atlas");
                File.Delete(scratch + ".spellxp");
            }
        }

        private void VerifyManaSupportPayout(Stats player, int pool)
        {
            RequirePaladinTest(ManaSupportRestore(3000, CosmicInitialMana) == Pct(3000, CosmicInitialMana)
                && ManaSupportRestore(3000, LunarInitialMana) == Pct(3000, LunarInitialMana)
                && ManaSupportRestore(12000, CosmicInitialMana) > ManaSupportRestore(pool, CosmicInitialMana),
                "Mana support keeps its original scaling through 3,000 mana and grows beyond 8,000");
            var oldCycle = lunarCycle;
            var oldBoons = boons.ToArray();
            int scheduled = timed.Count;
            try
            {
                var owner = player.Myself;
                player.CurrentMana = 0;
                ReleaseManaSupport(player, ManaSupport.Lunar, owner, 10);
                RequirePaladinTest(player.CurrentMana == ManaSupportRestore(pool, LunarInitialMana),
                    $"Lunar Cycle restored {player.CurrentMana} mana immediately on an 8,000-mana target");
                player.CurrentMana = 0;
                ReleaseManaSupport(player, ManaSupport.Cosmic, owner, 10);
                int immediate = player.CurrentMana;
                var pulses = timed.Skip(scheduled).ToArray();
                RequirePaladinTest(pulses.Length == 4 && immediate == ManaSupportRestore(pool, CosmicInitialMana),
                    $"Cosmic Balance restored {immediate} mana immediately and scheduled four pulses");
                foreach (var pulse in pulses) pulse.Apply();
                int expected = immediate + 4 * ManaSupportRestore(pool, CosmicPulse(10)) + CosmicCastMasteryMana();
                RequirePaladinTest(player.CurrentMana == expected,
                    $"Cosmic Balance restored {expected} total mana including its full {CosmicCastMasteryMana()} mastery mana");
            }
            finally
            {
                timed.RemoveRange(scheduled, timed.Count - scheduled);
                boons.Clear();
                foreach (var pair in oldBoons) boons.Add(pair.Key, pair.Value);
                lunarCycle = oldCycle;
            }
        }

        private void ReportEndgameRotation(Stats player, int scenario, int pool, double regenPerSecond)
        {
            int Cost(int branch, int node) => EffectiveKeystoneMana(branch, node, 10, player.Level, player);
            float Recharge(int branch, int node) => EffectiveKeystoneRecharge(branch, node, 10);
            const int rank = 10;
            int cosmic = ManaSupportRestore(pool, CosmicInitialMana) + CosmicPulses(rank) * ManaSupportRestore(pool, CosmicPulse(rank))
                + CosmicCastMasteryMana();
            int lunar = ManaSupportRestore(pool, LunarInitialMana);
            int oldCosmic = Pct(pool, CosmicInitialMana) + CosmicPulses(rank) * Pct(pool, CosmicPulse(rank)) + CosmicCastMasteryMana();
            int oldLunar = Pct(pool, LunarInitialMana);
            double funded = regenPerSecond + (cosmic - Cost(19, 19)) / Recharge(19, 19) + (lunar - Cost(4, 18)) / Recharge(4, 18);
            double oldFunded = regenPerSecond + (oldCosmic - Cost(19, 19)) / Recharge(19, 19) + (oldLunar - Cost(4, 18)) / Recharge(4, 18);
            double full = Cost(3, 19) / Recharge(3, 19) + Cost(1, 19) / Recharge(1, 19) + Cost(16, 19) / Recharge(16, 19);
            var spells = SpellConstellations.CatalogForClass(player.CharacterClass);
            double NativeCost(string name) => WorldrootGameplay.CastingManaAtRank(spells.First(spell => spell.SpellName == name), player, rank);
            double selective = (Cost(3, 19) + Cost(1, 19)) / 30d + (NativeCost("Magic Bolt") + NativeCost("Weak Poison")) / 6d
                + NativeCost("Minor Healing") / 12d;
            double emergency = full + NativeCost("Planar Healing") / 30d;
            PaladinLog($"ROTATION|{scenario}|{pool}|{regenPerSecond:0.##}|{oldFunded:0.##}|{funded:0.##}|{selective:0.##}|{full:0.##}|{emergency:0.##}|{cosmic}|{lunar}");
            double withSurge = funded + HeroicCombatCaps.DruidSurgeOfMana(pool, 100000) / 60d;
            PaladinLog($"SURGE|{scenario}|{pool}|{withSurge:0.##}");
            if (scenario == 1 && pool is 4000 or 8000 or 12000 && !(regenPerSecond < selective && selective < funded && withSurge < full))
                throw new InvalidOperationException($"The mana model at {pool} must reward support and still price out a continuous three-keystone rotation.");
        }
    }
}
#endif
