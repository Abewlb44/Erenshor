using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // spellxp=1 in the live test: really cast every spell that trades health for mana, and every Reaver
    // keystone, and see that each earns spell XP and can be rebirthed.
    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<object> SpellExperienceSteps(Stats player, string scene, Action<string> log, Action<bool, string> Check)
        {
            var game = active;
            var caster = player.Myself;
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && !one.Invulnerable && one.MyStats.CurrentMaxHP > 0).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).FirstOrDefault();
            Check(foe != null && game?.currentMastery != null, "an enemy and spell XP to test with");
            if (foe == null || game?.currentMastery == null) yield break;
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
            if (atlas) yield break;
            // The real thing, on Event Horizon.
            var horizon = ReaverArt.EventHorizon;
            string horizonKey = ReaverMasteryKey(horizon);
            var spot = ReaverArts[(int)horizon];
            bool learned = game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node];
            game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node] = true;
            GameData.InCombat = false;
            float bankBefore = game.currentMastery.BankedPower(horizonKey);
            long times = game.currentMastery.SkillRebirths(horizonKey);
            log("  Event Horizon banks: " + string.Join(" · ", SkillRebirthGains(game.ReaverSpell(horizon), player)));
            Check(RebirthSkills(player).Any(entry => entry.Key == horizonKey), "Event Horizon is on the page");
            Check(ReadyForSkillRebirth(player), "out of combat with an empty cursor");
            bool reborn = game.RebirthSkill(player, horizonKey, times, out string answer);
            log($"  {answer} Bank {bankBefore} -> {game.currentMastery.BankedPower(horizonKey)}; {string.Join(" · ", MasteryBreakdown(game.ReaverSpell(horizon), player).Banked)}");
            Check(reborn && game.MasteryLevel(horizonKey) == 1 && game.currentMastery.SkillRebirths(horizonKey) == times + 1 && game.currentMastery.BankedPower(horizonKey) > bankBefore + 10f, "Event Horizon rebirths to level 1 and keeps its bank");
            game.worldroot.CurrentAtlas.Owned[spot.Branch, spot.Node] = learned;
        }
    }
}
