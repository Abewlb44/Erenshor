using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // hotbar=1 in the live test: every spell's hotbar text, and how the weapon timer and casting go together.
    internal static class HotbarTest
    {
        private static readonly List<(float At, float Delay, bool Casting)> swings = new List<(float, float, bool)>();
        private static readonly AccessTools.FieldRef<Stats, float> Timer = AccessTools.FieldRefAccess<Stats, float>("ActualMHAtkDelay");
        private static void Swing() => swings.Add((Time.time, Timer(GameData.PlayerStats) / 60f, GameData.PlayerStats.Myself.MySpells.isCasting()));

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var caster = player.Myself;
            float until = Time.realtimeSinceStartup + 20f;
            while (!DungeonClear.Ready(SceneManager.GetActiveScene()) && Time.realtimeSinceStartup < until) yield return null;
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one.Alive && one.MyStats.CurrentMaxHP > 0 && !one.Invulnerable).OrderBy(one => FusionGameplay.VoidReachesForTest(one) ? 0 : 1).ThenBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).First();

            // --- Hotbar text ------------------------------------------------------------------------------------------------
            foreach (var line in FusionGameplay.HotbarTextsForTest(player)) log($"  [{line.Kind}] {line.Name} ({line.Id}): {line.Text.Replace("\n", " | ")}");
            var texts = FusionGameplay.HotbarTextsForTest(player);
            var bare = texts.Where(line => line.Damages && !((line.Text.Contains("rit: ") && line.Text.Contains("% chance") || line.Text.Contains("cannot crit") || line.Text.Contains("cannot strike critically")) && System.Text.RegularExpressions.Regex.IsMatch(line.Text, @"\d{2,}"))).Select(line => line.Name).ToArray();
            Check(texts.Any(line => line.Damages) && bare.Length == 0, $"all {texts.Count(line => line.Damages)} damaging spells show damage and crit damage " + string.Join(", ", bare));

            // --- Weapon timer and casting -----------------------------------------------------------------------------------
            var harmony = new Harmony("ascendant.hotbartest");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PlayerCombat), "PerformAttacks"), prefix: new HarmonyMethod(typeof(HotbarTest), nameof(Swing)));
            void Hold()
            {
                var at = caster.transform.position + caster.transform.forward * 1.6f;
                var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
                if (Vector3.Distance(foe.transform.position, at) > .7f && (agent == null || !agent.enabled || !agent.Warp(at))) foe.transform.position = at;
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                player.CurrentHP = player.CurrentMaxHP;
                player.CurrentMana = player.GetCurrentMaxMana();
                GameData.PlayerControl.CurrentTarget = foe;
            }
            var combat = GameData.PlayerCombat;
            Hold();
            yield return new WaitForSecondsRealtime(.3f);
            combat.ForceAttackOn();
            float end = Time.time + 9f;
            while (Time.time < end) { Hold(); yield return null; }
            log("  plain swings: " + string.Join(", ", swings.Zip(swings.Skip(1), (a, b) => $"{b.At - a.At:0.00}")) + $"; weapon delay {(float)AccessTools.Field(typeof(Stats), "CurrentMHAtkDelay").GetValue(player) / 60f:0.00} s");

            foreach (float want in new[] { .8f, 1.5f, 2.5f, 4f })
            {
                var spell = GameData.SpellDatabase.SpellDatabase.Where(one => one != null && one.Type == Spell.SpellType.Damage && one.TargetDamage > 0 && one.RequiredLevel <= player.Level && one.SpellChargeTime > 0f)
                    .OrderBy(one => Mathf.Abs(one.SpellChargeTime / 60f - want)).First();
                for (int turn = 0; turn < 2; turn++)
                {
                    // Start right after a swing.
                    swings.Clear();
                    end = Time.time + 6f;
                    while (swings.Count == 0 && Time.time < end) { Hold(); yield return null; }
                    yield return null;
                    float left = Timer(player) / 60f;
                    bool started = caster.MySpells.StartSpell(spell, foe.MyStats);
                    float from = Time.time;
                    swings.Clear();
                    while (caster.MySpells.isCasting() && Time.time - from < 8f) { Hold(); yield return null; }
                    float done = Time.time, after = Timer(player) / 60f;
                    end = done + 6f;
                    while (!swings.Any(swing => swing.At >= done) && Time.time < end) { Hold(); yield return null; }
                    float next = swings.Where(swing => swing.At >= done).Select(swing => swing.At - done).DefaultIfEmpty(-1f).First();
                    float expected = Mathf.Max(0f, left - (done - from));
                    log($"  {spell.SpellName} ({spell.SpellChargeTime / 60f:0.00} s) started {started}: cast {done - from:0.00} s, timer {left:0.00} -> {after:0.00}, auto {GameData.Autoattacking}, swings during {swings.Count(swing => swing.At < done)}, next swing after {next:0.00} s, expected {expected:0.00}");
                    if (turn == 1) Check(started && next >= 0f && Mathf.Abs(next - expected) < .12f, $"a {done - from:0.0} s cast lets the weapon swing after {next:0.00} s (expected {expected:0.00})");
                }
            }
            // --- How the longest texts look --------------------------------------------------------------------------------
            bool dumped = false;
            foreach (var line in texts.Where(one => one.Damages).OrderByDescending(one => one.Text.Length).Take(2).Concat(texts.Where(one => one.Kind == "native damage" && one.Damages).Take(1)))
            {
                var restore = FusionGameplay.ShowHotbarTextForTest(player, line.Id);
                yield return null;
                yield return null;
                var box = GameData.Misc.SpellDesc;
                box.ForceMeshUpdate();
                if (!dumped)
                {
                    dumped = true;
                    var top = GameData.Misc.SpellTT.transform;
                    var corners = new Vector3[4];
                    foreach (var part in top.GetComponentsInChildren<RectTransform>(true))
                    {
                        part.GetWorldCorners(corners);
                        log($"  box {part.parent?.name}/{part.name}: anchors {part.anchorMin}-{part.anchorMax} pivot {part.pivot} at {part.anchoredPosition} size {part.rect.size} screen {corners[0]}-{corners[2]} [{string.Join(",", part.GetComponents<Component>().Select(one => one.GetType().Name))}]");
                    }
                    log($"  box screen {Screen.width}x{Screen.height}, scale {top.lossyScale}, canvas {top.GetComponentInParent<Canvas>()?.renderMode}, wanted height {box.preferredHeight}");
                }
                Check(!box.isTextOverflowing, $"{line.Name}: {line.Text.Length} letters fit the box at size {box.fontSize:0.0} of {box.fontSizeMax:0.0}");
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(home, $"ascendant-hotbar-{line.Id}.png"));
                yield return new WaitForSecondsRealtime(.4f);
                restore();
            }

            // --- A swing that is ready while the target is out of reach -----------------------------------------------------
            end = Time.time + 6f;
            swings.Clear();
            while (swings.Count == 0 && Time.time < end) { Hold(); yield return null; }
            var far = caster.transform.position + caster.transform.forward * FusionGameplay.OutOfReachForTest(player);
            var walker = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
            end = Time.time + (float)AccessTools.Field(typeof(Stats), "CurrentMHAtkDelay").GetValue(player) / 60f + 1f;
            while (Time.time < end)
            {
                if (walker == null || !walker.enabled || !walker.Warp(far)) foe.transform.position = far;
                player.CurrentHP = player.CurrentMaxHP;
                GameData.PlayerControl.CurrentTarget = foe;
                yield return null;
            }
            int wasted = swings.Count - 1;
            swings.Clear();
            float back = Time.time;
            end = back + 5f;
            while (swings.Count == 0 && Time.time < end) { Hold(); yield return null; }
            float reached = swings.Count == 0 ? -1f : swings[0].At - back;
            Check(wasted == 0 && reached >= 0f && reached < .4f, $"a swing that was ready out of reach lands {reached:0.00} s after the target is back ({wasted} wasted)");

            // --- Keystones with a cast time ------------------------------------------------------------------------------------
            foreach (float seconds in new[] { 1f, 4f })
            {
                swings.Clear();
                end = Time.time + 6f;
                while (swings.Count == 0 && Time.time < end) { Hold(); yield return null; }
                yield return null;
                float left = Timer(player) / 60f, from = Time.time;
                swings.Clear();
                bool begun = FusionGameplay.KeystoneCastForTest(player, seconds);
                if (!begun) break;
                while (FusionGameplay.CastingKeystoneForTest && Time.time - from < 8f) { Hold(); yield return null; }
                float done = Time.time;
                int during = swings.Count(swing => swing.At < done - .05f);
                end = done + 6f;
                while (!swings.Any(swing => swing.At >= done - .05f) && Time.time < end) { Hold(); yield return null; }
                float next = swings.Where(swing => swing.At >= done - .05f).Select(swing => swing.At - done).DefaultIfEmpty(-1f).First(), expected = Mathf.Max(0f, left - (done - from));
                Check(during == 0 && Mathf.Abs(next - expected) < .15f, $"a {done - from:0.0} s keystone cast: next swing after {next:0.00} s (expected {expected:0.00}), {during} during it");
            }
            if (FusionGameplay.IsReaver(player))
            {
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                foreach (bool periodic in new[] { false, true })
                {
                    var (rate, low, high, shown) = FusionGameplay.ReaverCritsForTest(player, foe, periodic);
                    float gear = FusionGameplay.SpellCritChance(player, periodic);
                    log($"  Void Lance {(periodic ? "ticks" : "hits")}: {rate:0.0}% crits (shown {gear:0.0}%), x{low:0.00} to x{high:0.00}; text {shown}");
                    Check(Mathf.Abs(rate - gear) < 4f, "Reaver arts crit as often as the text says");
                }
            }
            harmony.UnpatchSelf();
            combat.ForceAttackOff();
            Champions.Paused = ZoneEvents.Paused = false;
        }
    }

    internal sealed partial class FusionGameplay
    {
        internal static float OutOfReachForTest(Stats player)
        {
            var weapon = player.MyInv.MH?.MyItem;
            return weapon != null && weapon.IsWand ? weapon.WandRange + 6f : weapon != null && weapon.IsBow ? weapon.BowRange + 6f : 9f;
        }
        // An enemy can be immune to a school.
        internal static bool VoidReachesForTest(Character foe) => PreviewKeystoneDamage(1000, foe, VoidSchool) > 0;
        internal static bool CastingKeystoneForTest => active.CastingKeystone;
        internal static bool KeystoneCastForTest(Stats player, float seconds)
        {
            if (ReaverActive || PaladinPrototypeActive) return false;
            active.worldroot.CurrentAtlas.Owned[12, 19] = true;
            active.pendingKeystoneCast = new KeystoneCast(player, 12, 19, 0, 0, AsCharacter(GameData.PlayerControl.CurrentTarget), seconds, false);
            return true;
        }

        internal static (float Rate, float Low, float High, string Text) ReaverCritsForTest(Stats player, Character foe, bool periodic)
        {
            GameData.PlayerControl.CurrentTarget = foe;
            var at = player.transform.position + player.transform.forward * 1.6f;
            var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent == null || !agent.enabled || !agent.Warp(at)) foe.transform.position = at;
            Physics.SyncTransforms();
            var dealt = new List<int>();
            for (int i = 0; i < 900; i++)
            {
                foe.MyStats.CurrentHP = foe.MyStats.CurrentMaxHP;
                int hit = active.ReaverStrike(player, ReaverArt.VoidLance, foe, ReaverArts[(int)ReaverArt.VoidLance].Power * .05f, periodic: periodic);
                if (hit > 0) dealt.Add(hit);
            }
            if (dealt.Count == 0) return (-1f, 0f, 0f, $"no hits: seen {Visible(foe)}, open {CanOpenAgainst(foe, player.Myself)}, busy {active.addedDamage}, alive {foe.Alive}, invulnerable {foe.Invulnerable}, health {foe.MyStats.CurrentHP}/{foe.MyStats.CurrentMaxHP}, faction {foe.MyFaction}, distance {Vector3.Distance(foe.transform.position, player.transform.position):0.0}");
            float usual = dealt.GroupBy(hit => hit).OrderByDescending(group => group.Count()).First().Key;
            var strong = dealt.Where(hit => hit > usual * 1.05f).ToArray();
            return (100f * strong.Length / dealt.Count, strong.Length == 0 ? 0f : strong.Min() / usual, strong.Length == 0 ? 0f : strong.Max() / usual, active.ReaverDamageLine(ReaverArt.VoidLance, player).Replace("\n", " | "));
        }

        internal static Action ShowHotbarTextForTest(Stats player, string id)
        {
            var slot = UnityEngine.Object.FindObjectsOfType<Hotkeys>().First();
            var spell = GameData.SpellDatabase.GetSpellByID(id);
            var was = (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot));
            HotbarSpell(slot) = spell; HotbarSkill(slot) = null; HotbarType(slot) = Hotkeys.HKType.Spell; HotbarName(slot) = spell.SpellName;
            slot.OnPointerEnter(null);
            return () => { slot.OnPointerExit(null); (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot)) = was; };
        }

        internal static List<(string Kind, string Id, string Name, string Text, bool Damages)> HotbarTextsForTest(Stats player)
        {
            var found = new List<(string, string, string, string, bool)>();
            var slot = Resources.FindObjectsOfTypeAll<Hotkeys>().First(one => one.isActiveAndEnabled);
            var was = (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot));
            string Hover()
            {
                slot.OnPointerEnter(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
                string text = GameData.Misc.SpellLvl.text + "\n" + GameData.Misc.SpellDesc.text;
                slot.OnPointerExit(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
                return text;
            }
            try
            {
                var ids = GameData.SpellDatabase.SpellDatabase.Where(one => one != null && !one.WornEffect && SpellConstellations.IsForClass(one, player.CharacterClass)).Select(one => one.Id)
                    .Concat(EquipmentEnchantments.TertiaryOptions(null)).Distinct().ToArray();
                foreach (string id in ids)
                {
                    var spell = SavedHotbarSpell(id);
                    if (spell == null) continue;
                    HotbarSpell(slot) = spell; HotbarSkill(slot) = null; HotbarType(slot) = Hotkeys.HKType.Spell; HotbarName(slot) = spell.SpellName;
                    string kind = DecodeReaver(id, out _) ? "reaver" : DecodePaladin(id, PaladinSpellPrefix, out _) ? "paladin" : Decode(id, KeystonePrefix, out _, out _) ? "keystone" : IsDamageSpell(spell) ? "native damage" : "native";
                    string text = Hover();
                    bool damages = kind == "native damage" ? spell.TargetDamage > 0 && spell.Type != Spell.SpellType.StatusEffect || AttachedEffect(spell)?.TargetDamage > 0
                        : kind == "reaver" ? DecodeReaver(id, out var reaverArt) && ReaverArts[(int)reaverArt].Power > 0
                        : kind == "paladin" ? System.Text.RegularExpressions.Regex.IsMatch(text, @"\d (physical|Holy|magic|void|elemental|fire)[^.]* damage") && !text.Contains("Each landed melee hit")
                        : kind == "keystone" && System.Text.RegularExpressions.Regex.IsMatch(text, @"\d [a-z ]*damage") && !text.Contains("% companion damage");
                    found.Add((kind, id, spell.SpellName, text, damages));
                }
                foreach (var skill in player.Myself.MySkills.KnownSkills.Where(one => one != null && one.TypeOfSkill != Skill.SkillType.Innate).Distinct())
                {
                    HotbarSpell(slot) = null; HotbarSkill(slot) = skill; HotbarType(slot) = Hotkeys.HKType.Skill; HotbarName(slot) = skill.SkillName;
                    found.Add((RebirthableSkill(skill) ? "skill damage" : "skill", skill.Id, skill.SkillName, Hover(), false));
                }
            }
            finally { (HotbarSpell(slot), HotbarSkill(slot), HotbarType(slot), HotbarName(slot)) = was; }
            return found;
        }
    }
}
