using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace AscendantRealms
{
    // gear=1 in the live test: enchanting this mod's own gear, two-handed enchantments, cast speed and Resonance on keystones.
    internal static class GearTest
    {
        private static readonly List<string> said = new List<string>();
        private static void Hear(object __0)
        {
            if (__0 is string text) said.Add(text);
            else if (__0 != null) said.Add(string.Join(" ", AccessTools.GetDeclaredFields(__0.GetType()).Where(field => field.FieldType == typeof(string)).Select(field => field.GetValue(__0))));
        }

        internal static IEnumerable<object> Steps(string scene, int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            var bags = GameData.PlayerInv;
            var caster = player.Myself;
            Champions.Paused = ZoneEvents.Paused = true;
            GameData.InCombat = false;
            var slot = bags.StoredSlots.Last(one => one != null && !one.TrashSlot);
            var (heldItem, heldCount) = (slot.MyItem, slot.Quantity);
            var essence = bags.StoredSlots.Where(one => one != null && !one.TrashSlot && one != slot).Reverse().Take(3).ToArray();
            var kept = essence.Select(one => (one.MyItem, one.Quantity)).ToArray();
            int gold = bags.Gold;
            void Stock()
            {
                bags.Gold = 1000000;
                essence[0].MyItem = EquipmentEnchantments.Essence(); essence[0].Quantity = 5000;
                essence[1].MyItem = EquipmentEnchantments.Material(EquipmentEnchantments.RunedGemId); essence[1].Quantity = 50;
                essence[2].MyItem = EquipmentEnchantments.Material(EquipmentEnchantments.PrismaticGemId); essence[2].Quantity = 50;
            }

            // --- Enchanting this mod's gear ---------------------------------------------------------------------------------
            var pieces = DungeonLoot.SamplePieces(1).Concat(DungeonLoot.SamplePieces(5)).Concat(DungeonLoot.SamplePieces(10)).Concat(DungeonLoot.AllLevelPieces(scene))
                .Concat(new[] { 0, 1, 5, 10 }.Select(at => DungeonLoot.SecretRelic(scene, at)))
                .Where(item => item != null).GroupBy(item => item.Id).Select(group => group.First()).ToList();
            int able = 0, odd = 0;
            var refused = new List<string>();
            foreach (var item in pieces)
            {
                if (!EquipmentEnchantments.Eligible(item)) { refused.Add($"{item.ItemName} ({item.RequiredSlot})"); continue; }
                able++;
                var kind = EquipmentEnchantments.Options(item).First(one => one != EquipmentEnchantments.Kind.Plated && one != EquipmentEnchantments.Kind.Resonant);
                string id = EquipmentEnchantments.AffixId(item.Id, kind, 3, EquipmentEnchantments.Primary.Wisdom, "");
                var made = GameData.ItemDB.GetItemByID(id);
                bool fine = made != null && made.Id == id && EquipmentEnchantments.OriginalId(made) == item.Id && DungeonLoot.IsDungeonGear(made)
                    && DungeonLoot.ItemTier(made) == DungeonLoot.ItemTier(item) && DungeonLoot.ItemAffixes(made).SequenceEqual(DungeonLoot.ItemAffixes(item))
                    && made.Wis == item.Wis + 6 * EquipmentEnchantments.Hands(item) && made.WeaponDmg == item.WeaponDmg && made.HP == item.HP && made.WeaponProcOnHit == item.WeaponProcOnHit
                    && made.WornEffect == item.WornEffect && made.ItemIcon == item.ItemIcon;
                if (!fine && odd++ < 5) log($"  wrong: {item.ItemName} {item.Id} -> {made?.Id}");
            }
            log($"{pieces.Count} pieces, {able} can be enchanted; not: {string.Join(", ", refused.Take(12))}");
            Check(able > 100 && odd == 0, $"every enchanted piece keeps its stats, affixes, proc, look and tier ({odd} wrong)");
            Check(refused.All(name => name.EndsWith("(Charm)") || name.EndsWith("(Aura)")), "only charms and auras cannot be enchanted");
            yield return null;

            foreach (var item in new[] { pieces.First(one => one.WeaponDmg > 0 && EquipmentEnchantments.Hands(one) == 1 && DungeonLoot.ItemTier(one) == 5), pieces.First(one => one.RequiredSlot == Item.SlotType.Chest),
                pieces.First(one => DungeonLoot.IsLevelId(one.Id) && EquipmentEnchantments.Eligible(one)), pieces.FirstOrDefault(one => DungeonLoot.IsSecretId(one.Id) && EquipmentEnchantments.Eligible(one)) }.Where(one => one != null))
            {
                Stock();
                slot.MyItem = item; slot.Quantity = 16;
                Check(EquipmentEnchantments.Gear(bags).Contains(slot), $"the altar lists {item.ItemName}");
                var kind = EquipmentEnchantments.Options(item).First();
                bool ok = true;
                string message = "";
                for (int step = 1; step <= 5 && ok; step++) ok = EquipmentEnchantments.Change(bags, slot, kind, step, out message);
                Check(ok && EquipmentEnchantments.Decode(slot.MyItem.Id, out string from, out _, out int reached) && from == item.Id && reached == 5 && slot.Quantity == 16, $"enchanted to tier V: {slot.MyItem.ItemName} · {message} ({slot.MyItem.Id} ×{slot.Quantity})");
                // Another effect costs all that the tier took: 31 essence, 1,875 gold and the two gems.
                var other = EquipmentEnchantments.Options(item).First(one => one != kind);
                Stock();
                int Owned(string id) => EquipmentEnchantments.CountMaterial(bags, id);
                int hadEssence = Owned(EquipmentEnchantments.EssenceId), runed = Owned(EquipmentEnchantments.RunedGemId), prismatic = Owned(EquipmentEnchantments.PrismaticGemId), hadGold = bags.Gold;
                bags.Gold = 1874;
                Check(!EquipmentEnchantments.Change(bags, slot, other, 5, out message) && Owned(EquipmentEnchantments.EssenceId) == hadEssence, "one gold short: " + message);
                bags.Gold = hadGold;
                ok = EquipmentEnchantments.Change(bags, slot, other, 5, out message);
                Check(ok && hadEssence - Owned(EquipmentEnchantments.EssenceId) == 31 && hadGold - bags.Gold == 1875 && runed - Owned(EquipmentEnchantments.RunedGemId) == 1 && prismatic - Owned(EquipmentEnchantments.PrismaticGemId) == 1,
                    $"replacing costs everything spent so far ({hadEssence - Owned(EquipmentEnchantments.EssenceId)} essence, {hadGold - bags.Gold} gold, {runed - Owned(EquipmentEnchantments.RunedGemId)} and {prismatic - Owned(EquipmentEnchantments.PrismaticGemId)} gems): {message}");
                ok = EquipmentEnchantments.Change(bags, slot, kind, 0, out message);
                Check(ok && slot.MyItem.Id == item.Id, "and back: " + message);
            }

            // --- Two hands --------------------------------------------------------------------------------------------------
            var primary = bags.EquipmentSlots.First(one => one != null && one.ThisSlotType == Item.SlotType.Primary);
            var (worn, wornCount) = (primary.MyItem, primary.Quantity);
            void Wear(ItemIcon where, Item item) { where.MyItem = item; where.Quantity = 1; EquipmentEnchantments.Invalidate(); bags.UpdatePlayerInventory(); player.CalcStats(); EquipmentEnchantments.Invalidate(); }
            Item Enchanted(Item item, EquipmentEnchantments.Kind kind, int at, string spell = "") => GameData.ItemDB.GetItemByID(EquipmentEnchantments.AffixId(item.Id, kind, at, EquipmentEnchantments.Primary.Strength, spell));
            var single = pieces.First(one => one.ThisWeaponType == Item.WeaponType.OneHandMelee && one.WeaponDmg > 0 && EquipmentEnchantments.Eligible(one));
            string tertiary = EquipmentEnchantments.TertiaryOptions(null).FirstOrDefault() ?? "";
            foreach (var type in new[] { Item.WeaponType.TwoHandMelee, Item.WeaponType.TwoHandStaff, Item.WeaponType.TwoHandBow })
            {
                var big = pieces.Concat(GameData.ItemDB.ItemDB).FirstOrDefault(one => one != null && one.ThisWeaponType == type && EquipmentEnchantments.Eligible(one) && EquipmentEnchantments.Options(one).Contains(EquipmentEnchantments.Kind.Arcane));
                if (big == null) { log($"  no {type} here"); continue; }
                float Gain(Item item, out int strength, out float spell)
                {
                    Wear(primary, item);
                    float before = EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Arcane), power = EquipmentEnchantments.SpellDamage(player, tertiary);
                    var better = Enchanted(item, EquipmentEnchantments.Kind.Arcane, 5, tertiary);
                    Wear(primary, better);
                    strength = better.Str - item.Str;
                    spell = EquipmentEnchantments.SpellDamage(player, tertiary) - power;
                    return EquipmentEnchantments.RawBonus(player, EquipmentEnchantments.Kind.Arcane) - before;
                }
                float one1 = Gain(single, out int str1, out float spell1), two = Gain(big, out int str2, out float spell2);
                log($"  {type} {big.ItemName}: effect {one1} -> {two}, strength {str1} -> {str2}, spell {spell1} -> {spell2}; {EquipmentEnchantments.DescribeItemSecondary(primary.MyItem, 1, EquipmentEnchantments.Kind.Arcane, 5)}");
                Check(one1 > 0 && Mathf.Abs(two - 2 * one1) < .01f && str2 == 2 * str1 && Mathf.Abs(spell2 - 2 * spell1) < .01f, $"{type}: all three enchantments count double");
                Check(EquipmentEnchantments.DescribeItemSecondary(primary.MyItem, 1, EquipmentEnchantments.Kind.Arcane, 5).Contains($"+{two:0.##}%"), $"{type}: and say so");
            }

            // --- Every enchantment ------------------------------------------------------------------------------------------
            foreach (var step in EnchantmentTest.Steps(player, Wear, pieces.Concat(GameData.ItemDB.ItemDB.Where(item => item != null)).ToList(), home, log, Check)) yield return step;

            // --- Cast speed -------------------------------------------------------------------------------------------------
            var castTime = AccessTools.Field(typeof(CastSpell), "castTime");
            var target = player;
            var spellToCast = GameData.SpellDatabase.SpellDatabase.Where(one => one != null && one.Type == Spell.SpellType.Heal && one.SpellChargeTime >= 60f && one.SpellChargeTime <= 300f && one.RequiredLevel <= player.Level && SpellConstellations.IsForClass(one, player.CharacterClass))
                .OrderBy(one => one.SpellChargeTime).FirstOrDefault()
                ?? GameData.SpellDatabase.SpellDatabase.Where(one => one != null && one.TargetDamage > 0 && one.SpellChargeTime >= 60f && one.SpellChargeTime <= 300f && one.RequiredLevel <= player.Level
                    && SpellConstellations.IsForClass(one, player.CharacterClass)).OrderByDescending(one => one.SpellChargeTime).First();
            if (spellToCast.Type != Spell.SpellType.Heal)
                target = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc)).Select(npc => npc.GetComponent<Character>())
                    .Where(one => one.Alive && one.MyStats.CurrentMaxHP > 0 && !one.Invulnerable).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).First().MyStats;
            var charging = AccessTools.Field(typeof(SpellVessel), "EffectLife");
            var times = new List<float>();
            var shown = new List<float>();
            var hero = GameData.PlayerInv.InvWindow;
            foreach (var hook in HarmonyLib.Harmony.GetPatchInfo(AccessTools.GetDeclaredMethods(typeof(CastSpell)).First(one => one.Name == "StartSpell" && one.GetParameters().Length == 2)).Prefixes)
                log($"  cast hook {hook.PatchMethod.DeclaringType?.Name}.{hook.PatchMethod.Name}");
            var combatLog = AccessTools.GetDeclaredMethods(typeof(UpdateSocialLog)).First(one => one.Name == "CombatLogAdd");
            said.Clear();
            var listener = new HarmonyLib.Harmony("ascendant.geartest");
            listener.Patch(combatLog, prefix: new HarmonyMethod(typeof(GearTest), nameof(Hear)));
            foreach (var weapon in new[] { single, Enchanted(single, EquipmentEnchantments.Kind.Swiftcast, 10) })
            {
                Wear(primary, weapon);
                yield return new WaitForSecondsRealtime(.6f);
                float total = 0f;
                for (int turn = 0; turn < 2; turn++)
                {
                    float quiet = Time.realtimeSinceStartup + 6f;
                    while (caster.MySpells.isCasting() && Time.realtimeSinceStartup < quiet) yield return null;
                    player.CurrentMana = player.GetCurrentMaxMana();
                    GameData.InCombat = false;
                    if (target != player)
                    {
                        var at = caster.transform.position + caster.transform.forward * 4f;
                        var agent = target.GetComponent<UnityEngine.AI.NavMeshAgent>();
                        if (agent == null || !agent.enabled || !agent.Warp(at)) target.transform.position = at;
                        target.CurrentHP = target.CurrentMaxHP;
                        player.CurrentHP = player.CurrentMaxHP;
                        GameData.PlayerControl.CurrentTarget = target.Myself;
                        Physics.SyncTransforms();
                    }
                    bool started = caster.MySpells.StartSpell(spellToCast, target);
                    float from = Time.time;
                    if (!started) log($"  not cast: busy with {(AccessTools.Field(typeof(CastSpell), "CurrentlyCasting").GetValue(caster.MySpells) as Spell)?.SpellName ?? "nothing"}, alive {caster.Alive}, stunned {player.Stunned}, feared {player.Feared}, mana {player.CurrentMana}/{WorldrootGameplay.EffectiveCastingMana(spellToCast, player)}, type {spellToCast.Type}, self only {spellToCast.SelfOnly}, range {spellToCast.SpellRange}, for {string.Join("/", spellToCast.UsedBy.Select(one => one.name))}");
                    if (turn == 0) Check(started, $"casting {spellToCast.SpellName} ({spellToCast.SpellChargeTime / 60f:0.0#} s)");
                    while (caster.MySpells.isCasting() && Time.time - from < 12f) yield return null;
                    total += Time.time - from;
                    yield return new WaitForSecondsRealtime(.4f);
                }
                times.Add(total / 2f);
                shown.Add(WorldrootGameplay.CastSpeed(player));
            }
            listener.UnpatchSelf();
            log("  combat log: " + string.Join(" | ", said.Distinct().Take(8)));
            float expected = (1f - shown[1] / 100f) / (1f - shown[0] / 100f);
            log($"  cast speed {shown[0]:0.#}% -> {shown[1]:0.#}%, cast {times[0]:0.00} s -> {times[1]:0.00} s (x{times[1] / times[0]:0.00}, expected x{expected:0.00})");
            Check(shown[1] > shown[0] + 5f && times[0] > .5f && Mathf.Abs(times[1] / times[0] - expected) < .06f, "a real cast is as much faster as the sheet says");
            hero.SetActive(true);
            yield return new WaitForSecondsRealtime(1f);
            UnityEngine.Object.FindObjectOfType<CalcStats>()?.UpdateDisplayStats();
            yield return null;
            var label = hero.GetComponentsInChildren<TMP_Text>().FirstOrDefault(text => text.name == "Atlas Cast Speed");
            Check(label != null && label.text == $"{shown[1]:0.#}%", $"the sheet shows it under Haste ({label?.text})");
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-gear-sheet-{player.CharacterClass.ClassName}.png"));
            yield return new WaitForSecondsRealtime(.7f);
            hero.SetActive(false);
            Wear(primary, worn);
            primary.Quantity = wornCount;

            // --- Resonance --------------------------------------------------------------------------------------------------
            foreach (var step in FusionGameplay.ResonanceSteps(player, scene, log, Check)) yield return step;

            slot.MyItem = heldItem; slot.Quantity = heldCount;
            for (int i = 0; i < essence.Length; i++) (essence[i].MyItem, essence[i].Quantity) = kept[i];
            bags.Gold = gold;
            bags.UpdatePlayerInventory();
        }
    }

    internal sealed partial class FusionGameplay
    {
        // Casts every keystone of this class with a certain echo, then with none.
        internal static IEnumerable<object> ResonanceSteps(Stats player, string scene, Action<string> log, Action<bool, string> Check)
        {
            var game = active;
            var caster = player.Myself;
            Check(Mathf.Abs(KeystoneResonanceChance(10) - .05f) < .0001f && Mathf.Abs(KeystoneResonanceChance(200) - .15f) < .0001f, "each point of Resonance is half a percent, up to 15%");
            var foe = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => npc.gameObject.scene.name == scene && DungeonClear.Combatant(npc) && !DungeonClear.Boss(npc, scene)).Select(npc => npc.GetComponent<Character>())
                .Where(one => one != null && one.Alive && !one.Invulnerable && one.MyStats.CurrentMaxHP > 0).OrderBy(one => Vector3.Distance(one.transform.position, caster.transform.position)).FirstOrDefault();
            if (foe == null) { Check(false, "an enemy to test on"); yield break; }
            int resonance = CurrentResonance(player), most = foe.MyStats.CurrentMaxHP;
            var agent = foe.GetComponent<UnityEngine.AI.NavMeshAgent>();
            void Ready()
            {
                var at = caster.transform.position + caster.transform.forward * 3f;
                if (agent == null || !agent.enabled || !agent.Warp(at)) foe.transform.position = at;
                foe.MyStats.CurrentMaxHP = foe.MyStats.CurrentHP = 5000000;
                foe.MyStats.SpellShield = 0;
                foreach (string resist in new[] { "CurrentMR", "CurrentER", "CurrentPR", "CurrentVR" }) AccessTools.Field(typeof(Stats), resist).SetValue(foe.MyStats, 0); // the echo is tested here, not the resist roll
                player.CurrentHP = Mathf.Max(1, player.CurrentMaxHP / 3);
                player.CurrentMana = player.GetCurrentMaxMana();
                CurrentResonance(player) = 30;
                GameData.PlayerControl.CurrentTarget = foe;
                Physics.SyncTransforms();
            }
            bool safe = caster.Invulnerable;
            caster.Invulnerable = true;
            var echoes = new List<string>();
            ResonanceEcho = (name, amount, heal) => echoes.Add($"{name} {(heal ? "heals" : "hits")} {amount}");
            var casts = new List<(string Name, Action Cast)>();
            if (ReaverActive)
                foreach (ReaverArt art in Enum.GetValues(typeof(ReaverArt)))
                    casts.Add((game.ReaverSpell(art).SpellName, () =>
                    {
                        Array.Clear(reaverCooldownsOf(game), 0, reaverCooldownsOf(game).Length);
                        game.reaverSouls = 10;
                        game.reaverGlobalUntil = 0f;
                        Corrupted(game, foe);
                        var info = ReaverArts[(int)art];
                        var owned = game.worldroot.CurrentAtlas.Owned;
                        bool had = owned[info.Branch, info.Node];
                        owned[info.Branch, info.Node] = true;
                        try { if (!game.CastReaverArt(art)) log($"  {game.ReaverSpell(art).SpellName}: {game.Status}"); }
                        finally { owned[info.Branch, info.Node] = had; }
                    }));
            else
                for (int branch = 0; branch < GrandAtlas.Specs.Length; branch++)
                    for (int node = 18; node <= 19; node++)
                    {
                        int b = branch, n = node;
                        if (IsRebirthRescue(b, n) || KeystoneCompanionStyle(b, n) != CompanionStyle.None || EndStars[b, n - 18] == Ability.Summon) continue;
                        casts.Add((GrandAtlas.Name(b, n), () => game.ReleaseKeystone(player, b, n, 0, 0, foe, caster, null)));
                    }
            var silent = new List<string>();
            var working = new List<string>();
            bool alone = true;
            foreach (var (name, cast) in casts)
            {
                Ready();
                echoes.Clear();
                FixtureResonanceRoll = () => 0f;
                try { cast(); }
                catch (Exception error) { log($"  {name}: {error.GetType().Name} {error.Message}"); }
                float until = Time.realtimeSinceStartup + 3.5f;
                while (Time.realtimeSinceStartup < until && !echoes.Any(one => one.StartsWith(name + " "))) { if (player.CurrentHP > player.CurrentMaxHP / 2) player.CurrentHP = player.CurrentMaxHP / 3; yield return null; }
                yield return null;
                var own = echoes.Where(one => one.StartsWith(name + " ")).ToArray();
                alone &= own.Length <= 1;
                (own.Length > 0 ? working : silent).Add((own.Length > 0 ? own[0] : name) + $" ({5000000 - foe.MyStats.CurrentHP} damage)");
            }
            log($"  enemy {foe.MyStats.MyName} level {foe.MyStats.Level}, resists {foe.MyStats.GetCurrentMR()}/{foe.MyStats.GetCurrentER()}/{foe.MyStats.GetCurrentPR()}/{foe.MyStats.GetCurrentVR()}, player level {player.Level}");
            log($"  {working.Count} of {casts.Count} resonate: {string.Join("; ", working)}");
            log($"  without: {string.Join("; ", silent)}");
            Check(working.Count >= casts.Count / 3 && working.Count > 5, $"damage keystones resonate ({working.Count})");
            Check(alone, "at most once per cast");
            if (!ReaverActive) Check(working.Any(one => one.Contains(" heals ")), "healing keystones too");
            // Never without Resonance.
            yield return new WaitForSecondsRealtime(1f);
            echoes.Clear();
            foreach (var (name, cast) in casts.Take(8))
            {
                Ready();
                CurrentResonance(player) = 0;
                try { cast(); } catch (Exception) { }
                yield return new WaitForSecondsRealtime(.2f);
            }
            // Damage over time from the casts above rolled when they began.
            Check(echoes.Count == 0, $"and never without Resonance ({string.Join("; ", echoes)})");
            FixtureResonanceRoll = null;
            ResonanceEcho = null;
            CurrentResonance(player) = resonance;
            caster.Invulnerable = safe;
            foe.MyStats.CurrentMaxHP = most;
        }

        private static readonly AccessTools.FieldRef<Stats, int> CurrentResonance = AccessTools.FieldRefAccess<Stats, int>("CurrentRes");
        private static void Corrupted(FusionGameplay game, Character foe) => game.Corrupt(foe, 3);
        private static float[] reaverCooldownsOf(FusionGameplay game) => game.reaverCooldowns;
    }
}
