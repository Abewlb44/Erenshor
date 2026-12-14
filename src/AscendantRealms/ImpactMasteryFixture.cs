#if KRAKENGARD_FIXTURE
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
        internal static (int Branch, int Node) VerifyKeystoneMasteryDisplay(Stats player, string path, Action<string> log)
        {
            var game = active;
            if (game?.GetLedger(player) == null) throw new InvalidOperationException("The test Druid has no mastery ledger.");
            var original = game.currentMastery;
            try
            {
                game.currentMastery = new SpellMasteryBook(path + ".impact-mastery-scratch");
                var (branch, node) = AllKeystones().Single(entry => game.KeystoneSpell(entry.Branch, entry.Node).SpellName == "Endless Blight");
                var blight = game.KeystoneSpell(branch, node);
                var book = game.currentMastery;
                string key = MasteryKey(blight);
                book.AwardPrecise(key, book.ExperienceToNextLevel(key, 49));
                if (!book.RebirthSkill(key, useScroll: false))
                    throw new InvalidOperationException("Could not bank the isolated keystone's level-50 mastery.");
                book.AwardPrecise(key, book.ExperienceToNextLevel(key, 9));
                var (current, permanent) = MasteryBreakdown(blight, player);
                if (current.Length < 2 || permanent.Length < 2 || current.SequenceEqual(permanent))
                    throw new InvalidOperationException("Endless Blight did not separate the current-run and permanent damage.");
                foreach (var (testBranch, testNode) in AllKeystones())
                {
                    var spell = game.KeystoneSpell(testBranch, testNode);
                    var panels = KeystoneMasteryPanels(spell, player);
                    game.UpdateKeystoneCard(spell, testBranch, testNode, player.Level, againstTarget: true);
                    var masterySection = MasterySection(spell, player);
                    if (panels.Length != 2 || panels[0].Title != "Current mastery" || panels[1].Title != "Permanent rebirths"
                        || !spell.SpellDesc.Contains("Current mastery ·") || !spell.SpellDesc.Contains("Permanent rebirths ·")
                        || !masterySection.Lines.Any(line => line.StartsWith("Current mastery ·", StringComparison.Ordinal))
                        || !masterySection.Lines.Any(line => line.StartsWith("Permanent rebirths ·", StringComparison.Ordinal)))
                        throw new InvalidOperationException($"{spell.SpellName} is missing one of its mastery fields.");
                }
                log($"PASS All {AllKeystones().Count()} Druid keystones show both fields in the Atlas, book, and hover text.");
                log($"PASS Endless Blight · Current mastery {string.Join(", ", current)} · Permanent rebirths {string.Join(", ", permanent)}.");
                return (branch, node);
            }
            finally { game.currentMastery = original; }
        }

        internal static void VerifyAutoImpactSounds(Action<string> log)
        {
            var sounds = Enum.GetValues(typeof(AutoImpact)).Cast<AutoImpact>().Select(RenderAutoImpact).ToArray();
            if (sounds.Any(sound => sound.Length / (float)SoundSampleRate > .18f || sound.Max(sample => Math.Abs(sample)) < .3f
                || Math.Abs(sound[0]) > .001f || Math.Abs(sound[sound.Length - 1]) > .001f)
                || sounds[0].SequenceEqual(sounds[1]) || sounds[0].SequenceEqual(sounds[2]) || sounds[1].SequenceEqual(sounds[2]))
                throw new InvalidOperationException("A contact sound is silent, too long, or repeats another weapon's waveform.");
            log("PASS Melee, arrow, and wand use three distinct 145 ms impact sounds.");
        }
    }

    internal static partial class KrakengardFixture
    {
        private static IEnumerable<object> VerifyAutoImpacts(Stats player, NPC[] enemies, Action<string> log)
        {
            var inventory = player.MyInv;
            var main = inventory.MH;
            var off = inventory.OH;
            var originalMain = (main.MyItem, main.Quantity);
            var originalOff = (off.MyItem, off.Quantity);
            var control = GameData.PlayerControl;
            var originalTarget = control.CurrentTarget;
            var caster = player.Myself;
            var playerCombat = GameData.PlayerCombat;
            playerCombat.ForceAttackOff();
            var attack = AccessTools.DeclaredMethod(typeof(PlayerCombat), "PerformAttacks");
            var hits = new List<string>();
            var weapons = new[]
            {
                (Kind: "Melee", Item: DungeonLoot.DropBonepits(0, 1, 0)),
                (Kind: "Wand", Item: DungeonLoot.DropBonepits(6, 1, 0)),
                (Kind: "Arrow", Item: DungeonLoot.DropBonepits(4, 1, 0))
            };
            var usedTargets = new HashSet<Character>();
            Character LiveEnemy() => enemies.Where(npc => npc && npc.NPCName == "A Brittle Skeleton")
                .Select(npc => npc.GetComponent<Character>())
                .First(character => character && character.Alive && character.MyStats.CurrentHP > 0 && usedTargets.Add(character));
            bool originalInvulnerable = caster.Invulnerable;
            try
            {
                caster.Invulnerable = true;
                off.MyItem = inventory.Empty;
                foreach (var (kind, item) in weapons)
                {
                    var target = LiveEnemy();
                    FusionGameplay.AutoImpactObserved = (style, observed) => { if (observed == target) hits.Add(style); };
                    (main.MyItem, main.Quantity) = (item, 1);
                    inventory.UpdatePlayerInventory();
                    player.CalcStats();
                    control.CurrentTarget = target;
                    int hp = target.MyStats.CurrentHP;
                    float range = kind == "Melee" ? 1.4f : 3.5f;
                    hits.Clear();
                    for (int attempt = 0; attempt < 12 && hits.Count == 0; attempt++)
                    {
                        if (!PartyStand(caster, target.transform.position, target, range))
                            throw new InvalidOperationException("Could not reach an auto-attack target.");
                        var forward = Vector3.ProjectOnPlane(target.transform.position - playerCombat.transform.position, Vector3.up);
                        if (forward.sqrMagnitude > .01f) playerCombat.transform.rotation = Quaternion.LookRotation(forward);
                        // The native parameter counts extra attacks beyond the first swing.
                        attack.Invoke(playerCombat, new object[] { target, 0, true });
                        yield return new WaitForSecondsRealtime(1.05f);
                    }
                    if (!hits.SequenceEqual(new[] { kind }) || target.MyStats.CurrentHP >= hp)
                        throw new InvalidOperationException($"{kind} native auto-attack produced [{string.Join(", ", hits)}] cues and {hp - target.MyStats.CurrentHP} health lost.");
                    log($"PASS {kind} native auto-attack dealt {hp - target.MyStats.CurrentHP} damage with one {kind.ToLowerInvariant()} impact cue.");
                }
                var dummy = LiveEnemy();
                FusionGameplay.AutoImpactObserved = (style, _) => hits.Add(style);
                bool immune = dummy.Invulnerable;
                try
                {
                    dummy.Invulnerable = true;
                    (main.MyItem, main.Quantity) = (weapons[1].Item, 1);
                    inventory.UpdatePlayerInventory();
                    player.CalcStats();
                    control.CurrentTarget = dummy;
                    hits.Clear();
                    PartyStand(caster, dummy.transform.position, dummy, 3.5f);
                    int hp = dummy.MyStats.CurrentHP;
                    attack.Invoke(playerCombat, new object[] { dummy, 0, true });
                    yield return new WaitForSecondsRealtime(.8f);
                    if (hits.Count > 0 || dummy.MyStats.CurrentHP != hp)
                        throw new InvalidOperationException("An invulnerable target produced a contact cue.");
                    log("PASS A blocked auto-attack created no contact cue.");
                }
                finally { dummy.Invulnerable = immune; }
                dummy.MagicDamageMe(10, true, GameData.DamageType.Magic, caster, 0f, 10);
                if (hits.Count > 0) throw new InvalidOperationException("Unrelated magic damage created an auto-attack cue.");
                log("PASS Non-weapon magic damage created no auto-attack cue.");
                FusionGameplay.VerifyAutoImpactSounds(log);
            }
            finally
            {
                FusionGameplay.AutoImpactObserved = null;
                (main.MyItem, main.Quantity) = originalMain;
                (off.MyItem, off.Quantity) = originalOff;
                caster.Invulnerable = originalInvulnerable;
                control.CurrentTarget = originalTarget;
                inventory.UpdatePlayerInventory();
                player.CalcStats();
            }
        }
    }
}
#endif
