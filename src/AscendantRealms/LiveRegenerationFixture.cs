#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private sealed class RecoverySample
        {
            internal float At, Listed, ManaListed, RecentDamage, RecentCast, Multiplier;
            internal int Before, Missing, Actual, ManaBefore, ManaMissing, ManaActual, Wis, WisScale, MaxMana;
            internal string CombatRow, RestedRow;
            internal bool InCombat;
        }

        private static List<RecoverySample> liveRecovery;
        private static List<(float At, int Amount, bool Combat)> liveMinorTicks;
        private static RecoverySample openRecovery;
        private static int beforeMinorTick = -1;

        private static void BeforeLiveRecovery(Stats __instance)
        {
            if (liveRecovery == null || __instance != GameData.PlayerStats) return;
            var display = GameData.PlayerStatDisp;
            display.UpdateDisplayStats();
            var regen = (TMP_Text)AccessTools.Field(typeof(CalcStats), "DispRegen").GetValue(display);
            var manaRegen = (TMP_Text)AccessTools.Field(typeof(CalcStats), "DispManaRegen").GetValue(display);
            openRecovery = new RecoverySample
            {
                At = Time.time,
                Listed = float.Parse(regen.text, CultureInfo.CurrentCulture),
                ManaListed = float.Parse(manaRegen.text, CultureInfo.CurrentCulture),
                RecentDamage = __instance.RecentDmg,
                RecentCast = __instance.RecentCast,
                Before = __instance.CurrentHP,
                Missing = __instance.CurrentMaxHP - __instance.CurrentHP,
                ManaBefore = __instance.CurrentMana,
                MaxMana = __instance.GetCurrentMaxMana(),
                ManaMissing = __instance.GetCurrentMaxMana() - __instance.CurrentMana,
                Wis = __instance.GetCurrentWis(),
                WisScale = __instance.WisScaleMod,
                InCombat = GameData.InCombat
            };
            if (Environment.GetEnvironmentVariable("AR_REGEN_SHEET") == "1")
            {
                var rows = GameData.PlayerInv.InvWindow.GetComponentsInChildren<TMP_Text>();
                openRecovery.CombatRow = rows.FirstOrDefault(row => row.name == "Atlas Combat Regen")?.text;
                openRecovery.RestedRow = rows.FirstOrDefault(row => row.name == "Atlas Rested Regen")?.text;
            }
        }

        private static void AfterLiveRecovery(Stats __instance, float __0)
        {
            if (openRecovery == null || liveRecovery == null || __instance != GameData.PlayerStats) return;
            openRecovery.Actual = __instance.CurrentHP - openRecovery.Before;
            openRecovery.ManaActual = __instance.CurrentMana - openRecovery.ManaBefore;
            openRecovery.Multiplier = __0;
            liveRecovery.Add(openRecovery);
            openRecovery = null;
        }

        private static void BeforeLiveMinorTick(Stats __instance)
        {
            if (liveMinorTicks == null || __instance != GameData.PlayerStats) return;
            beforeMinorTick = __instance.StatusEffects.Any(status => status?.Effect?.Id == MinorRegenerationSpellId && status.Duration > 0f)
                ? __instance.CurrentHP : -1;
        }

        private static void AfterLiveMinorTick(Stats __instance)
        {
            if (liveMinorTicks == null || __instance != GameData.PlayerStats || beforeMinorTick < 0) return;
            int restored = __instance.CurrentHP - beforeMinorTick;
            beforeMinorTick = -1;
            liveMinorTicks.Add((Time.time, Math.Max(0, restored), GameData.InCombat));
        }

        private IEnumerable<object> VerifyLiveMinorRegeneration(Stats player)
        {
            var owner = player.Myself;
            var control = GameData.PlayerControl;
            Vector3 home = owner.transform.position;
            var homeRotation = owner.transform.rotation;
            int initialHP = player.CurrentHP, initialMana = player.CurrentMana;
            bool invulnerable = owner.Invulnerable, sitting = control.Sitting;
            var originalLedger = ledger;
            var originalMastery = currentMastery;
            var known = owner.MySpells.KnownSpells;
            var minor = RestoredMinorRegeneration();
            bool alreadyKnown = known.Contains(minor);
            string scratch = PaladinFixtureOutput + ".live-regeneration";
            var harmony = new Harmony("ascendant.fixture.live-health-recovery");
            var enemies = Array.Empty<Character>();
            try
            {
                if (Environment.GetEnvironmentVariable("AR_REGEN_SHEET") == "1")
                {
                    GameData.PlayerInv.ForceOpenInv();
                    GameData.PlayerStatDisp.UpdateDisplayStats();
                    Canvas.ForceUpdateCanvases();
                    var texts = GameData.PlayerInv.InvWindow.GetComponentsInChildren<TMP_Text>(true);
                    var rows = texts.Where(row => row.name == "Atlas Combat Regen" || row.name == "Atlas Rested Regen").ToArray();
                    foreach (var row in rows) row.ForceMeshUpdate();
                    if (rows.Length != 2)
                        PaladinLog("STAT LABELS | " + string.Join(" | ", texts.Where(label => label.text.IndexOf("regen", StringComparison.OrdinalIgnoreCase) >= 0)
                            .Select(label => $"{label.name} [{label.text}] active {label.isActiveAndEnabled}")) + $" | total labels {texts.Length}");
                    RequirePaladinTest(rows.Length == 2 && rows.All(row => !row.isTextTruncated && row.rectTransform.rect.width > 0),
                        "Combat and rested recovery are visible on separate rows without truncation");
                }
                RequirePaladinTest(minor != null, "Loaded castable Minor Regeneration");
                if (!alreadyKnown) known.Add(minor);
                ledger = new FusionLedger(scratch);
                string key = SpellKey(minor);
                RequirePaladinTest(ledger.AddCopies(key, FusionLedger.MaxCopies) && ledger.UpgradeAll(key) && SpellRank(minor) == 10,
                    "Prepared Minor Regeneration +10 using an isolated fusion ledger");
                currentMastery = new SpellMasteryBook(scratch + ".xp");
                liveRecovery = new List<RecoverySample>();
                liveMinorTicks = new List<(float, int, bool)>();
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), "RegenEffects", new[] { typeof(float) }),
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(FusionGameplay), nameof(BeforeLiveRecovery))) { priority = Priority.First },
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(FusionGameplay), nameof(AfterLiveRecovery))) { priority = Priority.Last });
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.TickEffects), new[] { typeof(bool) }),
                    prefix: PatchMethod(nameof(BeforeLiveMinorTick)), postfix: PatchMethod(nameof(AfterLiveMinorTick)));

                bool restOnly = Environment.GetEnvironmentVariable("AR_LIVE_REGEN_REST_ONLY") == "1";
                bool restFirst = Environment.GetEnvironmentVariable("AR_LIVE_REGEN_REST_FIRST") == "1";
                if (restOnly || restFirst)
                {
                    control.Sitting = false;
                    float restDeadline = Time.time + 35f;
                    while ((GameData.InCombat || player.RecentDmg > 0f || player.RecentCast > 0f) && Time.time < restDeadline)
                        yield return null;
                    RequirePaladinTest(!GameData.InCombat && player.RecentDmg <= 0f && player.RecentCast <= 0f,
                        "ErenTest Druid was fully rested before measuring");
                    player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 10);
                    player.CurrentMana = 1;
                    float observedAfter = Time.time;
                    restDeadline = Time.time + 8f;
                    RecoverySample restedOnly = null;
                    while (Time.time < restDeadline)
                    {
                        restedOnly = liveRecovery.FirstOrDefault(sample => sample.At >= observedAfter && !sample.InCombat
                            && sample.RecentDamage <= 0f && sample.RecentCast <= 0f
                            && sample.Missing > 20 && sample.ManaMissing > 20);
                        if (restedOnly != null) break;
                        yield return null;
                    }
                    CheckRecovery(restedOnly, "RESTED");
                    CheckManaRecovery(player, restedOnly, "RESTED");
                    if (restOnly) yield break;
                }

                var candidates = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                    .Where(enemy => enemy != null && enemy.IsAliveForFixture(owner) && enemy.MyStats.Level is >= 6 and <= 8)
                    .OrderBy(x => (x.transform.position - home).sqrMagnitude).ToArray();
                Character first = null;
                foreach (var candidate in candidates)
                {
                    if (!NavMesh.SamplePosition(candidate.transform.position + 2.5f * Vector3.forward, out var spot, 3f, NavMesh.AllAreas))
                        continue;
                    owner.transform.position = spot.position + Vector3.up * .15f;
                    Physics.SyncTransforms();
                    if (!Near(owner, candidate, 5f) || !Visible(candidate)) continue;
                    first = candidate;
                    break;
                }
                RequirePaladinTest(first != null, "Found a live native mob in melee range and line of sight");
                enemies = new[] { first }.Concat(candidates.Where(enemy => enemy != first && Near(first, enemy, 55f)).Take(1)).ToArray();
                owner.Invulnerable = false;
                control.Sitting = false;
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                player.CurrentMana = player.GetCurrentMaxMana();
                foreach (var enemy in enemies)
                {
                    enemy.MyNPC.AggroTable.Add(new AggroSlot(owner, 5000));
                    enemy.MyNPC.CurrentAggroTarget = owner;
                }
                PaladinLog("LIVE TARGETS | " + string.Join(" | ", enemies.Select(enemy => $"{enemy.MyStats.MyName}, level {enemy.MyStats.Level}")));
                float deadline = Time.time + 25f;
                while ((!GameData.InCombat || player.RecentDmg <= 0f) && Time.time < deadline) yield return null;
                RequirePaladinTest(GameData.InCombat && player.RecentDmg > 0f && owner.Alive,
                    "A live mob landed a hit and put the Druid in combat");
                // The resting tick before the first hostile hit can fill the Druid to maximum HP.
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                player.CurrentMana = Math.Max(1, player.GetCurrentMaxMana() / 4);
                RequirePaladinTest(Ward(owner, player.CurrentMaxHP * 12, 24f, scaleBuff: false, spellName: "ErenTest ward"),
                    "Applied a temporary ward after the first real hit to keep the Druid alive during measurement");
                PaladinLog($"COMBAT START | {player.CurrentHP}/{player.CurrentMaxHP} HP before the cast");
                control.CurrentTarget = owner;
                int manaBefore = player.CurrentMana;
                float castAt = Time.time;
                bool landed = false;
                for (int attempt = 1; attempt <= 4 && !landed; attempt++)
                {
                    if (!CanCastKeystone(player)) yield return new WaitForSeconds(.7f);
                    bool started = owner.MySpells.StartSpell(minor, player);
                    deadline = Time.time + 4f;
                    while (Time.time < deadline)
                    {
                        landed = player.StatusEffects.Any(effect => effect?.Effect == minor && effect.Duration > 0f);
                        if (landed || started && CastingSpellField.GetValue(owner.MySpells) == null) break;
                        yield return null;
                    }
                    PaladinLog($"CAST ATTEMPT | {attempt} | started {started} | status active {landed} | HP {player.CurrentHP} | mana {player.CurrentMana} | alive {owner.Alive} | combat {GameData.InCombat}");
                    if (!landed) yield return new WaitForSeconds(.7f);
                }
                RequirePaladinTest(landed, "A normal Minor Regeneration +10 cast applied its native healing status");
                var otherHealing = player.StatusEffects.Where(effect => effect?.Effect != null && effect.Effect != minor
                    && effect.Duration > 0f && effect.Effect.TargetHealing > 0).ToArray();
                RequirePaladinTest(otherHealing.Length == 0, "Minor Regeneration was the only active healing-over-time spell");
                deadline = Time.time + 18f;
                while (Time.time < deadline && (liveMinorTicks.Count(tick => tick.At >= castAt && tick.Combat) < 2
                    || !liveRecovery.Any(sample => sample.At >= castAt && sample.InCombat && sample.RecentDamage > 0f && sample.Missing > 10)))
                    yield return null;
                var ticks = liveMinorTicks.Where(tick => tick.At >= castAt && tick.Combat).Select(tick => tick.Amount).ToArray();
                PaladinLog($"SPELL TICKS | {string.Join(", ", ticks)} HP | native mana cost {WorldrootGameplay.EffectiveCastingMana(minor, player)} | mana {manaBefore} before casting");
                RequirePaladinTest(ticks.Any(amount => amount > 0),
                    $"Minor Regeneration +10 restored {ticks.Sum()} HP across {ticks.Length} sampled ticks in combat");
                var combat = liveRecovery.FirstOrDefault(sample => sample.At >= castAt && sample.InCombat
                    && sample.RecentDamage > 0f && sample.Missing > 10 && sample.ManaMissing > 10);
                CheckRecovery(combat, "IN COMBAT");
                CheckManaRecovery(player, combat, "IN COMBAT");
                if (restFirst) yield break;

                // End the encounter through the native damage path, then wait for the game's own recovery timers.
                foreach (var enemy in enemies.Where(enemy => enemy.Alive))
                    enemy.DamageMe(enemy.MyStats.CurrentMaxHP * 10, true, GameData.DamageType.Physical, owner, false, false, 0);
                ExpireWard(owner);
                control.CurrentTarget = null;
                player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                player.CurrentMana = Math.Max(1, player.GetCurrentMaxMana() / 5);
                float restAt = Time.time;
                deadline = Time.time + 40f;
                RecoverySample rested = null;
                while (Time.time < deadline)
                {
                    rested = liveRecovery.FirstOrDefault(sample => sample.At > restAt && !sample.InCombat
                        && sample.RecentDamage <= 0f && sample.RecentCast <= 0f && sample.Missing > 20 && sample.ManaMissing > 20);
                    if (rested != null) break;
                    if (player.CurrentHP >= player.CurrentMaxHP - 20)
                        player.CurrentHP = Math.Max(1, player.CurrentMaxHP / 4);
                    if (player.CurrentMana >= player.GetCurrentMaxMana() - 20)
                        player.CurrentMana = Math.Max(1, player.GetCurrentMaxMana() / 5);
                    yield return null;
                }
                CheckRecovery(rested, "RESTED");
                CheckManaRecovery(player, rested, "RESTED");
            }
            finally
            {
                harmony.UnpatchSelf();
                if (barriers.TryGetValue(owner, out var remainingWard) && remainingWard.SpellName == "ErenTest ward")
                    ExpireWard(owner);
                liveRecovery = null;
                liveMinorTicks = null;
                openRecovery = null;
                if (!alreadyKnown && minor != null) known.Remove(minor);
                if (minor != null)
                    foreach (var status in player.StatusEffects)
                        if (status?.Effect == minor) status.Duration = 0f;
                ledger = originalLedger;
                currentMastery = originalMastery;
                player.CurrentHP = Math.Min(initialHP, player.CurrentMaxHP);
                player.CurrentMana = Math.Min(initialMana, player.GetCurrentMaxMana());
                owner.Invulnerable = invulnerable;
                control.Sitting = sitting;
                owner.transform.position = home;
                owner.transform.rotation = homeRotation;
                foreach (var suffix in new[] { "", ".lock", ".xp", ".xp.lock" }) File.Delete(scratch + suffix);
            }
        }

        private void CheckRecovery(RecoverySample sample, string mode)
        {
            RequirePaladinTest(sample != null, $"Observed a natural {mode} HP recovery tick with missing health");
            int expected = Math.Min(Mathf.RoundToInt(sample.Listed), sample.Missing);
            RequirePaladinTest(Math.Abs(sample.Actual - expected) <= 1,
                $"{mode} | sheet {sample.Listed:0.#} HP/tick | actual {sample.Actual} HP | {sample.Missing} HP missing");
        }

        private void CheckManaRecovery(Stats player, RecoverySample sample, string mode)
        {
            var regenPercent = (float)AccessTools.Method(typeof(WorldrootGameplay), "RegenBonus")
                .Invoke(null, new object[] { player, AtlasStat.ManaRegeneration });
            var heroic = HeroicProgression.Connect(out _);
            var bonus = AccessTools.Method(heroic.Provider, "GetAARankBonusValue", new[] { typeof(string), typeof(Character) });
            int Flat(string name) => (int)bonus.Invoke(null, new object[] { name, player.Myself });
            float heroicMana = Flat("Mental Clarity") + sample.MaxMana * Flat("Mind Rejuvenation") / 1000f;
            int native = Mathf.RoundToInt(sample.Multiplier * (sample.WisScale / 140f) * sample.Wis);
            float amount = native * (1f + regenPercent / 100f) + Mathf.RoundToInt(sample.Multiplier * heroicMana);
            int expected = Math.Min(Mathf.RoundToInt(amount), sample.ManaMissing);
            int displayed = Math.Min(Mathf.RoundToInt(sample.ManaListed), sample.ManaMissing);
            RequirePaladinTest(Math.Abs(sample.ManaActual - expected) <= 1 && sample.ManaActual == displayed,
                $"{mode} MANA | sheet {sample.ManaListed:0.##}/tick | actual {sample.ManaActual} | formula {amount:0.##} before max-mana cap | missing {sample.ManaMissing} | multiplier {sample.Multiplier:0.##} | native {native} | Atlas, gear and rebirth {regenPercent:0.##}% | Heroic flat {heroicMana:0.##} before multiplier");
            if (Environment.GetEnvironmentVariable("AR_REGEN_SHEET") == "1")
            {
                string state = mode == "RESTED" ? "Rested" : "Combat";
                string row = mode == "RESTED" ? sample.RestedRow : sample.CombatRow;
                RequirePaladinTest(row == $"{state} · {sample.Listed:N0} HP / {sample.ManaListed:N0} MP"
                    && sample.CombatRow != null && sample.RestedRow != null,
                    $"Both rows remained visible. {sample.CombatRow} | {sample.RestedRow}");
            }
        }
    }
}
#endif
