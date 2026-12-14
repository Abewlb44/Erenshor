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
        private IEnumerable<object> VerifyCombatMeterAndRebirth(Stats player, Character enemy)
        {
            VerifyMasteryBanking(player);
            var sample = new CombatMeter();
            sample.Advance(100, true);
            for (int i = 0; i < 10_000; i++)
            {
                sample.Record("test_damage", "Damage", null, GameData.DamageType.Magic, int.MaxValue, false);
                sample.Record("test_heal", "Heal", null, GameData.DamageType.Magic, 4, true);
            }
            sample.Record("test_damage", "Damage", null, GameData.DamageType.Magic, 0, false);
            sample.Advance(105, false);
            sample.Advance(500, true);
            sample.Advance(505, false);
            RequirePaladinTest(sample.Damage == (long)int.MaxValue * 10_000 && sample.Healing == 40_000
                && sample.Rows(false).Single().Events == 10_000 && sample.Seconds == 10,
                "20,000 recorded events stayed exact without integer overflow and excluded out-of-combat time");
            sample.Clear(505);
            RequirePaladinTest(sample.Damage == 0 && sample.Healing == 0 && sample.Seconds == 0
                && sample.Rows(false).Length == 0 && sample.Rows(true).Length == 0, "Clear reset both tabs and the combat timer");

            var owner = player.Myself;
            owner.Invulnerable = true;
            HoldTierBenchmarkRegeneration(enemy);
            var magicBolt = Native("Magic Bolt");
            var poison = Native("Weak Poison");
            var minorHealing = Native("Minor Healing");
            Meter.Clear(Time.timeAsDouble);

            int before = enemy.MyStats.CurrentHP;
            Resolve(magicBolt, enemy.MyStats);
            int direct = before - enemy.MyStats.CurrentHP;
            RequirePaladinTest(direct > 0 && Meter.Damage == direct && Meter.Rows(false).Single().Name == magicBolt.SpellName
                && Meter.Rows(false).Single().Icon == magicBolt.SpellIcon,
                $"Native Magic Bolt recorded {direct} actual HP damage once with its spell icon");

            before = enemy.MyStats.CurrentHP;
            Resolve(poison, enemy.MyStats);
            int poisonDamage = before - enemy.MyStats.CurrentHP;
            long beforeTicks = Meter.Damage;
            int hpBeforeTicks = enemy.MyStats.CurrentHP;
            for (int i = 0; i < 3; i++) enemy.MyStats.TickEffects(false);
            poisonDamage += hpBeforeTicks - enemy.MyStats.CurrentHP;
            var poisonRow = Meter.Rows(false).SingleOrDefault(row => row.Name == poison.SpellName);
            RequirePaladinTest(poisonRow != null && Meter.Damage > beforeTicks && poisonRow.Total == poisonDamage
                && Meter.Damage == direct + poisonDamage, $"Weak Poison ticks contributed exactly {poisonDamage} actual HP damage");
            foreach (var effect in enemy.MyStats.StatusEffects)
                if (effect?.Effect != null && effect.Owner == owner && effect.Effect.TargetDamage > 0) effect.Duration = 0f;
            pendingEvents.Clear();

            player.CurrentHP = player.CurrentMaxHP - 25;
            Resolve(minorHealing, player);
            long healed = Meter.Healing;
            Resolve(minorHealing, player);
            RequirePaladinTest(healed == 25 && Meter.Healing == healed
                && Meter.Rows(true).Single().Name == minorHealing.SpellName,
                "Minor Healing credited exactly 25 HP restored and excluded the second cast's overheal");

            var anchor = owner.transform.position;
            player.CurrentHP = 1;
            canopyTestDamage = 0;
            canopyTestVolleys.Clear();
            var canopyObserver = new Harmony("atlas.fixture.meter-canopy");
            canopyObserver.Patch(AccessTools.Method(typeof(FusionGameplay), nameof(Hit)), postfix: PatchMethod(nameof(MeasureCanopyHit)));
            canopyObserver.Patch(AccessTools.Method(typeof(FusionGameplay), nameof(Heal)),
                prefix: PatchMethod(nameof(BeforeCanopyTestHeal)), postfix: PatchMethod(nameof(AfterCanopyTestHeal)));
            try
            {
                ReleaseKeystone(player, 11, 19, 10, 0, enemy, owner, null);
                float volleyEnd = Time.time + 4f;
                while (Time.time < volleyEnd)
                {
                    owner.transform.position = anchor;
                    yield return null;
                }
            }
            finally { canopyObserver.UnpatchSelf(); }
            var canopy = Meter.Rows(false).SingleOrDefault(row => row.Name == "Canopy Volley");
            var canopyHeal = Meter.Rows(true).SingleOrDefault(row => row.Name == "Canopy Volley");
            int volleyDamage = canopyTestVolleys.Sum(volley => volley.Damage);
            int selfHeal = canopyTestVolleys.Sum(volley => volley.Healed);
            RequirePaladinTest(canopyTestVolleys.Count == 2 && canopy?.Events >= 2 && canopy.Total == volleyDamage
                && canopyHeal?.Events >= 2 && canopyHeal.Total >= selfHeal,
                $"Canopy Volley grouped both live volleys ({canopy?.Total}/{volleyDamage} damage, {canopyHeal?.Total} healing with {selfHeal} HP restored to the Druid)");

            long beforeOverkill = Meter.Damage;
            enemy.MyStats.CurrentHP = 7;
            enemy.MagicDamageMe(3000, true, GameData.DamageType.Magic, owner, 0f, 3000);
            RequirePaladinTest(Meter.Damage - beforeOverkill == 7, "A lethal native attack credited only the last 7 HP");
            RequirePaladinTest(Meter.Rows(false).Sum(row => row.Total) == Meter.Damage
                && Meter.Rows(true).Sum(row => row.Total) == Meter.Healing, "Per-spell entries sum exactly to both totals");

            AscendantRealmsPlugin.ShowCombatMeterFixture(healing: false);
            yield return new WaitForSecondsRealtime(.9f);
            ScreenCapture.CaptureScreenshot(PaladinFixtureOutput + ".damage.png");
            yield return new WaitForSecondsRealtime(.8f);
            AscendantRealmsPlugin.ShowCombatMeterFixture(healing: true);
            yield return new WaitForSecondsRealtime(.9f);
            ScreenCapture.CaptureScreenshot(PaladinFixtureOutput + ".healing.png");
            yield return new WaitForSecondsRealtime(.8f);

            Spell Native(string name) => SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == name);
            void Resolve(Spell spell, Stats target)
            {
                var effect = UnityEngine.Object.Instantiate(GameData.EffectDB.ParticleFXVessel).GetComponent<SpellVessel>();
                effect.CreateSpellChargeEffect(spell, target.transform, target, owner.MySpells, 60f, false, false, 1f);
                try { AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell").Invoke(effect, null); }
                finally { UnityEngine.Object.Destroy(effect.gameObject); }
            }
        }

        private void VerifyMasteryBanking(Stats player)
        {
            string path = PaladinFixtureOutput + ".rebirth-v14-" + Guid.NewGuid().ToString("N");
            const string summon = "ability_18_19";
            const string bolt = "spell_fixture_bolt";
            File.WriteAllText(path, "AscendantRealms spell mastery v13\n0\t0\t0\n" +
                "ability_18_19\t0\t9000\t50\t8000\t1\t5\n");
            var book = new SpellMasteryBook(path);
            RequirePaladinTest(book.OriginalSummonRank(summon) == null && book.SummonStatBonuses(summon).Permanent == 10f
                && book.ArmorBankedBonus(summon) == 5 && book.BankedPower(summon) == 9f,
                "Existing v13 permanent gains loaded at their original values");
            (int Rank, bool NodeOwned)? baseline = null;
            for (int reset = 1; reset <= 3; reset++)
            {
                foreach (string key in new[] { summon, bolt, VeilMasteryKey, CosmicBalanceMasteryKey })
                    book.AwardPrecise(key, book.ExperienceToNextLevel(key, 49));
                int runPower = book.RunPower(bolt);
                int summonRunPower = book.RunPower(summon);
                float summonDamageBefore = book.BankedPower(summon);
                int utilityPower = book.UtilityRunPower(bolt);
                int cosmicRun = book.CosmicManaBonuses().Current;
                float damageBefore = book.BankedPower(bolt);
                float utilityBefore = book.BankedUtilityPower(bolt);
                float cosmicBefore = book.CosmicManaBonuses().Permanent;
                float wardBefore = book.DefensiveBankedShield(bolt);
                RequirePaladinTest(book.BeginCharacterReset(), "Committed the simulated character-wide rebirth");
                book.FinishCharacterReset();
                book = new SpellMasteryBook(path);
                baseline ??= book.OriginalSummonRank(summon);
                RequirePaladinTest(baseline.HasValue && book.OriginalSummonRank(summon) == baseline
                    && book.SummonStatBonuses(summon).Permanent == 10f + 10f * reset
                    && book.BankedPower(summon) == summonDamageBefore + summonRunPower
                    && book.ArmorBankedBonus(VeilMasteryKey) == 25f * reset
                    && Math.Abs(book.BankedPower(bolt) - damageBefore - runPower * .5f) < .001f
                    && Math.Abs(book.BankedUtilityPower(bolt) - utilityBefore - utilityPower * .5f) < .001f
                    && Math.Abs(book.CosmicManaBonuses().Permanent - cosmicBefore - cosmicRun * .5f) < .001f
                    && Math.Abs(book.DefensiveBankedShield(bolt) - wardBefore - 125f) < .001f,
                    $"Rebirth {reset} banked half the ordinary gains, 10% of the original pet stats, and all flat pet damage");
            }
            const string skill = "spell_individual_fixture";
            book.AwardPrecise(skill, book.ExperienceToNextLevel(skill, 49));
            int individualRun = book.RunPower(skill);
            RequirePaladinTest(book.RebirthSkill(skill, false) && book.BankedPower(skill) == individualRun * .5f,
                "Individual level-50 rebirth used the same 50% retention");

            var nativePet = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Summon Cursed Fawn");
            string nativeKey = MasteryKey(nativePet);
            book.AwardPrecise(nativeKey, book.ExperienceToNextLevel(nativeKey, 28));
            int fawnRun = book.RunPower(nativeKey);
            RequirePaladinTest(fawnRun > 0 && book.RebirthSkill(nativeKey, true) && book.OriginalSummonRank(nativeKey).HasValue
                && book.SummonStatBonuses(nativeKey).Permanent == 10f && book.BankedPower(nativeKey) == fawnRun,
                "A native summon at mastery 29 banked a full 10% of its base stats and all of its flat damage");
            RequirePaladinTest(SummonMasteryStat(1000, 1000, 0, 10) == 1100 && SummonMasteryStat(100, 100, 0, 10) == 110
                && SummonMasteryStat(1500, 1000, 0, 20) == 1700,
                "Two rebirths added 200 HP even when fusion raised the current base from 1000 to 1500");

            var magicBolt = SpellConstellations.CatalogForClass(player.CharacterClass).First(spell => spell.SpellName == "Magic Bolt");
            string keyBolt = MasteryKey(magicBolt);
            int xp = EventExperience(player.Myself, keyBolt, 1);
            double modifiers = (1d + HeroicCombatCaps.MasteryExperienceBonus(player.Myself) / 100d)
                * RebirthBonuses.XpMultiplier(player);
            var cadence = GetMasteryCadence(keyBolt, player);
            int expected = (int)Math.Round(7.8d * SpellMasteryBook.ExperiencePrecision * cadence.Seconds / 3d
                * modifiers * (1d + .20d * HeroicRewards.ActiveTier));
            RequirePaladinTest(xp == expected && Enumerable.Range(0, 11).All(tier =>
                Math.Abs(HeroicRewards.SpellExperienceMultiplier(tier, player) / RebirthBonuses.XpMultiplier(player)
                    - (1d + .20d * tier)) < .001d),
                $"Mastery XP uses 7.8 base XP per 3 seconds of spell cadence before Heroic and other bonuses ({xp / 1000d:0.###} XP at Tier {HeroicRewards.ActiveTier})");
        }
    }
}
#endif
