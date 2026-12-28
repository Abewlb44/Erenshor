using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // tiertrial=1 in the live test: the trial of a tier from its conditions to its victory. rebirth=1: a whole rebirth, on a
    // copy of a character, which it leaves at level 1.
    internal static class RebirthTest
    {
        private static IEnumerable<object> Picture(string home, string name)
        {
            yield return new WaitForSecondsRealtime(1f);
            ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-{name}.png"));
            yield return new WaitForSecondsRealtime(.6f);
        }

        private static bool measuring;
        private static long hurt;
        private static int hits, hardest;
        private static void Measure(Stats __instance, ref int __0)
        {
            if (!measuring || __instance != GameData.PlayerStats || __0 <= 0) return;
            hurt += __0; hits++; hardest = Math.Max(hardest, __0);
            __0 = 0;
        }

        // The hardest blow as it was thrown, before anything of the player or of this mod has changed it.
        private static int thrown, blows;
        private static string thrower = "";
        private static void Thrown(Character __instance, int __0, Character __3)
        {
            if (!measuring || GameData.PlayerStats == null || __instance != GameData.PlayerStats.Myself) return;
            blows++;
            if (__0 <= thrown) return;
            thrown = __0;
            thrower = __3 == null ? "nobody" : __3 == __instance ? "the player" : $"{__3.MyNPC?.NPCName} (attack ability {__3.MyStats?.AttackAbility}, strength {__3.MyStats?.GetCurrentStr()})";
        }
        private static void Fresh() { hurt = 0; hits = hardest = thrown = blows = 0; thrower = ""; }
        private static string State(Stats player) => $"thrown {blows}, the hardest {thrown:N0} by {thrower}; taken {hits}, the hardest {hardest:N0}; player amplify {player.AmplifyDmg}, armor {player.CurrentAC}, effects: "
            + string.Join(", ", player.StatusEffects.Where(one => one?.Effect != null).Select(one => one.Effect.SpellName));

        private static void Page(AscendantRealmsPlugin plugin, int section)
        {
            plugin.ShowHeroicForTest(section >= 0);
            if (section >= 0) AccessTools.Field(typeof(AscendantRealmsPlugin), "heroicSection").SetValue(plugin, section);
        }

        private static IEnumerable<object> Loaded(Action<bool, string> Check)
        {
            float until = Time.realtimeSinceStartup + 15f;
            while (!(TierLadder.Ready && Rebirth.Ready) && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.25f);
            Check(TierLadder.Ready && Rebirth.Ready, "tier progress and the life are loaded");
        }

        internal static IEnumerable<object> Trial(int tier, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            BossBoons.HoldForTest();
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var me = player.Myself;
            foreach (var step in Loaded(Check)) yield return step;
            TierLadder.Set(tier);
            Check(TierTrial.Begin()?.Contains("Clear every dungeon") == true && !TierTrial.Going, "no trial before every dungeon is cleared");
            Page(plugin, 2);
            foreach (var step in Picture(home, "trial-page")) yield return step;
            Page(plugin, -1);
            TierLadder.Set(tier, true);
            var foes = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc)).ToArray();
            if (foes.Length > 0)
            {
                string near = foes.Any(npc => Vector3.Distance(npc.transform.position, me.transform.position) < TierTrial.Quiet) ? TierTrial.Blocked(player) : "near";
                Check(near?.Contains("near") == true, $"not beside other enemies ({near})");
            }
            // The area's own, to compare with.
            foreach (var npc in foes.Where(npc => !DungeonClear.Boss(npc, npc.gameObject.scene.name) && npc.GetComponent<Stats>().CurrentMaxHP > 0).OrderByDescending(npc => npc.GetComponent<Stats>().Level).Take(4))
                log($"  here lives {npc.NPCName}: level {npc.GetComponent<Stats>().Level}, health {npc.GetComponent<Stats>().CurrentMaxHP:N0}, attack {npc.BaseAtkDmg}/{npc.MinAtkDmg}/{npc.OHAtkDmg} x{npc.DamageMult}, power {npc.PowerAttackBaseDmg}, armor {npc.HardSetAC}");
            var harmony = new Harmony("ascendant.rebirthtest");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Stats), nameof(Stats.ReduceHP)), prefix: new HarmonyMethod(typeof(RebirthTest), nameof(Measure)) { priority = Priority.First });
            foreach (string method in new[] { nameof(Character.DamageMe), nameof(Character.MagicDamageMe) })
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), method), prefix: new HarmonyMethod(typeof(RebirthTest), nameof(Thrown)) { priority = Priority.First });
            measuring = true;
            me.Invulnerable = false;
            int pack = Mathf.Clamp(TierWorlds.At(tier).Size, 3, 5);
            var locals = foes.Where(npc => npc != null && npc.gameObject.activeInHierarchy && !DungeonClear.Boss(npc, npc.gameObject.scene.name) && npc.GetComponent<Character>().Alive).OrderByDescending(npc => npc.GetComponent<Stats>().Level).Take(pack).ToArray();
            foreach (var npc in locals) { npc.GetComponent<NavMeshAgent>()?.Warp(ZoneEvents.Around(me.transform.position, UnityEngine.Random.Range(0f, 360f), 5f)); npc.ForceAggroOn(me); }
            yield return new WaitForSecondsRealtime(3f);
            float usual = 0f;
            for (int window = 1; window <= 3; window++)
            {
                Fresh();
                yield return new WaitForSecondsRealtime(9f);
                if (window == 1) usual = hurt / 9f / player.CurrentMaxHP;
                log($"  area window {window}: {hurt / 9f / player.CurrentMaxHP:P0} a second; {State(player)}");
            }
            log($"  {locals.Length} of the area: {hits} hits, the hardest {hardest:N0} of {player.CurrentMaxHP:N0} health, {usual:P0} a second");
            for (int host = 1; host < TierLadder.Highest; host++)
                foreach (var entry in TierWorlds.At(host).Family)
                {
                    var prefab = TierLayout.Load(entry.Prefab);
                    if (prefab == null) continue;
                    var one = prefab.GetComponent<NPC>();
                    var extra = prefab.GetComponents<MonoBehaviour>().Where(script => script != null && script.GetType().Name.Contains("Event") || script is NPCSpawnEnvDmg).Select(script => script.GetType().Name).ToList();
                    if (one.MyPetSpell != null) extra.Add($"summons {one.MyPetSpell.SpellName} ({one.MyPetSpell.PetToSummon?.name})");
                    if (extra.Count > 0) log($"  host {host}: {entry.Prefab} carries {string.Join(", ", extra)}");
                }
            void Quiet()
            {
                foreach (var spawn in SpawnPointManager.SpawnPointsInScene) if (spawn != null) spawn.canSpawn = false;
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>()) if (DungeonClear.Combatant(npc)) { NPCTable.LiveNPCs?.Remove(npc); UnityEngine.Object.Destroy(npc.gameObject); }
            }
            Quiet();
            yield return new WaitForSecondsRealtime(1f);
            GameData.InCombat = false;
            string blocked = TierTrial.Blocked(player);
            Check(blocked == null, $"it can begin here ({blocked})");
            int seals = DungeonContracts.SealsAt(tier), gold = GameData.PlayerInv.Gold, bosses = ZoneJournal.LifeBosses, experience = player.CurrentExperience, level = player.Level;
            Check(TierTrial.Begin() == null && TierTrial.Going, "it begins");
            me.Invulnerable = false;
            for (int wave = 1; wave <= TierTrial.Squads + 1; wave++)
            {
                bool last = wave > TierTrial.Squads;
                float until = Time.time + 25f;
                while (Time.time < until && !(TierTrial.Wave == wave && TierTrial.Enemies.Any())) { yield return null; }
                for (float rest = Time.time + 1.5f; Time.time < rest;) { yield return null; }
                var enemies = TierTrial.Enemies.ToArray();
                Check(last ? enemies.Length == 1 : enemies.Length >= 3, $"{(last ? "the lord" : "squad " + wave)}: {string.Join(", ", enemies.Select(one => $"{one.MyNPC.NPCName} {one.MyStats.Level} {one.MyStats.CurrentMaxHP:N0} {TierSquads.RoleOf(one)}"))}");
                if (enemies.Length == 0) break;
                Check(enemies.All(one => one.MyStats.Level >= player.Level && one.MyStats.Level <= player.Level + 2), "of the player's level");
                Check(enemies.All(one => one.MyNPC.CurrentAggroTarget != null && !enemies.Contains(one.MyNPC.CurrentAggroTarget)), "all come for the player or a pet, none for each other");
                if (!last) Check(enemies.Any(one => TierSquads.RoleOf(one) != TierSquads.Role.None), "with a job among them");
                foreach (var one in enemies) log($"  {one.MyNPC.name} as {one.MyNPC.NPCName}: level {one.MyStats.Level}, health {one.MyStats.CurrentMaxHP:N0}, attack {one.MyNPC.BaseAtkDmg}/{one.MyNPC.MinAtkDmg}/{one.MyNPC.OHAtkDmg} x{one.MyNPC.DamageMult}, power {one.MyNPC.PowerAttackBaseDmg}, armor {one.MyNPC.HardSetAC}, {TierSquads.RoleOf(one)}");
                Fresh();
                float began = Time.time, watch = last ? 16f : wave == 1 ? 12f : 4f;
                bool moved = false;
                int shots = 0;
                while (Time.time - began < watch && TierTrial.Going)
                {
                    moved |= TierBossMechanics.WarningForTest;
                    if (shots == 0 && Time.time - began > (last ? 7f : 3f)) { shots = 1; ScreenCapture.CaptureScreenshot(Path.Combine(home, $"ascendant-trial-{wave}.png")); }
                    yield return null;
                }
                log("  " + State(player));
                var strangers = UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => !TierTrial.Owns(npc) && npc.CurrentAggroTarget == me && !npc.SimPlayer).Select(npc => npc.NPCName).ToArray();
                Check(strangers.Length == 0, $"nobody else joins the fight ({string.Join(", ", strangers)})");
                log($"  hurt {hurt / Math.Max(1f, Time.time - began) / player.CurrentMaxHP:P1} of health a second, standing still");
                if (!last && wave == 1 && usual > 0f) Check(hurt / Math.Max(1f, Time.time - began) / player.CurrentMaxHP < usual * 3f + .05f, "about as hard as a squad of the area");
                if (last) { Check(moved, "the lord uses boss moves"); Check(enemies[0].MyNPC.NPCName == TierTrial.LordOf(tier), $"its name is {TierTrial.LordOf(tier)}"); }
                for (int i = 0; i < 400 && TierTrial.Going && TierTrial.Wave == wave && TierTrial.Enemies.Any(); i++)
                {
                    foreach (var one in TierTrial.Enemies.ToArray())
                    {
                        one.MyStats.CurrentHP = Math.Min(one.MyStats.CurrentHP, 1);
                        one.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000);
                    }
                    yield return null;
                }
                player.CurrentHP = player.CurrentMaxHP;
            }
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!TierTrial.Going && TierTrial.Result == "won" && TierLadder.Unlocked == tier + 1 && TierLadder.Done == 0, $"won: Tier {TierLadder.Unlocked} is open, with its own dungeons to clear ({TierTrial.Result})");
            Check(DungeonContracts.SealsAt(tier) == seals + TierTrial.Seals(tier) && GameData.PlayerInv.Gold == gold + TierTrial.Gold(tier, level), "it pays its seals and gold");
            Check(ZoneJournal.LifeBosses == bosses && player.Level == level && player.CurrentExperience - experience <= 5, $"its enemies pay nothing else ({player.CurrentExperience - experience} experience)");
            foreach (var step in Picture(home, "trial-won")) yield return step;

            // Lost by walking away; then nothing stays behind.
            TierLadder.Set(tier, true);
            Quiet();
            yield return new WaitForSecondsRealtime(.5f);
            GameData.InCombat = false;
            blocked = TierTrial.Begin();
            Check(blocked == null, $"a second trial begins ({blocked})");
            float wait = Time.time + 12f;
            while (Time.time < wait && !TierTrial.Enemies.Any()) { player.CurrentHP = player.CurrentMaxHP; yield return null; }
            var left = TierTrial.Enemies.Select(one => one.MyNPC).ToArray();
            var body = me.GetComponent<CharacterController>();
            var home0 = me.transform.position;
            if (body != null) body.enabled = false;
            me.transform.position += Vector3.up * (TierTrial.Far + 10f);
            yield return null; yield return null;
            Check(left.Length > 0 && !TierTrial.Going && TierTrial.Result.Contains("too far") && TierLadder.TrialOpen, $"going away ends it, and it can be tried again ({TierTrial.Result})");
            me.transform.position = home0;
            if (body != null) body.enabled = true;
            yield return new WaitForSecondsRealtime(.5f);
            Check(left.All(npc => npc == null), "its enemies are gone");
            Check(TierWorlds.Here || TierSquads.Living == 0, $"no squad of the trial is left behind ({TierSquads.Living})");
        }

        // dungeonclear=1, in a dungeon: kills everything in it and looks whether the clear is noticed and counts for the tier.
        internal static IEnumerable<object> Clear(string scene, int tier, Stats player, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            BossBoons.HoldForTest();
            var me = player.Myself;
            foreach (var step in Loaded(Check)) yield return step;
            TierLadder.Set(tier);
            float until = Time.realtimeSinceStartup + 12f;
            while (DungeonClear.Size.Bosses + DungeonClear.Size.Trash == 0 && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.5f);
            var size = DungeonClear.Size;
            Check(size.Bosses + size.Trash > 0, $"{scene} asks for {size.Bosses} bosses and {size.Trash} others");
            float began = Time.realtimeSinceStartup;
            int killed = 0;
            while (!DungeonClear.CompletedHere(scene) && Time.realtimeSinceStartup - began < 50f)
            {
                foreach (var npc in UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>() is Character one && one.Alive && one.MyStats != null && one.MyStats.CurrentMaxHP > 0).Take(8).ToArray())
                {
                    var one = npc.GetComponent<Character>();
                    one.Invulnerable = false;
                    one.MyStats.CurrentHP = Math.Min(one.MyStats.CurrentHP, 1);
                    // Some resist every spell on the higher tiers.
                    one.MagicDamageMe(100000, true, GameData.DamageType.Magic, me, 0f, 100000);
                    if (one.Alive) one.DamageMe(100000, true, GameData.DamageType.Physical, me, false, false, 100000);
                    if (!one.Alive) killed++;
                }
                player.CurrentHP = player.CurrentMaxHP;
                yield return null;
            }
            Check(DungeonClear.CompletedHere(scene), $"cleared after {killed} kills in {Time.realtimeSinceStartup - began:0} s ({DungeonClear.PercentDone}%)");
            if (!DungeonClear.CompletedHere(scene))
                log("  still alive: " + string.Join(", ", UnityEngine.Object.FindObjectsOfType<NPC>().Where(npc => DungeonClear.Combatant(npc) && npc.GetComponent<Character>().Alive).Select(npc => npc.NPCName).Take(12)));
            yield return new WaitForSecondsRealtime(1.5f);
            bool near = TierLadder.NearLevel(scene, player) || LevelSync.WholeVisit;
            Check(TierLadder.Cleared(scene) == near, near ? $"it counts for Tier {tier + 1} ({TierLadder.Done}/{TierLadder.Dungeons.Length})" : "far below the character it does not count without level sync");
        }

        internal static IEnumerable<object> Life(string scene, Stats player, string home, Action<string> log, Action<bool, string> Check)
        {
            Champions.Paused = ZoneEvents.Paused = true;
            var plugin = UnityEngine.Object.FindObjectOfType<AscendantRealmsPlugin>();
            var fusion = (FusionGameplay)AccessTools.Field(typeof(AscendantRealmsPlugin), "fusion").GetValue(plugin);
            var inventory = GameData.PlayerInv;
            string profile = FusionTestSession.StoragePath(player);
            foreach (var step in Loaded(Check)) yield return step;
            int own = player.Level;
            GameData.InCombat = false;
            player.Level = 20;
            Check(Rebirth.Blocked(player)?.Contains("level 35") == true, $"not before level 35: {Rebirth.Blocked(player)}");
            player.Level = 35;
            yield return new WaitForSecondsRealtime(3f);
            TierLadder.Set(4, false);
            GameData.InCombat = false;
            inventory.Gold = 123456;
            DungeonContracts.AddSeals(50, 2);
            ZoneJournal.Finish(scene);
            Rebirth.ContractDone();
            var weapon = inventory.StoredSlots.FirstOrDefault(slot => slot != null && !slot.TrashSlot && slot.MyItem == inventory.Empty);
            var strong = GameData.ItemDB.ItemDB.Where(item => item != null && item.WeaponDmg > 0 && item.RequiredSlot == Item.SlotType.Primary && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))).OrderByDescending(item => item.ItemLevel).First();
            weapon.MyItem = strong; weapon.Quantity = 1; weapon.UpdateSlotImage();
            inventory.UpdatePlayerInventory();
            var parts = Rebirth.Score(inventory, out int total);
            log($"  score: {string.Join(", ", parts.Select(part => $"{part.Name} {part.Points}"))} = {total}");
            Check(parts.Sum(part => part.Points) == total && parts[1].Points == 246 && parts[2].Points >= 25 && parts[3].Points >= 30, "the score adds up");
            var gear = Rebirth.Worn(inventory).ToArray();
            var kept = inventory.CosmeticSlots.Where(slot => slot != null).Select(slot => slot.MyItem).ToArray();
            string blocked = Rebirth.Blocked(player);
            Check(blocked == null, $"ready at level 35 ({blocked})");
            Page(plugin, 4);
            foreach (var step in Picture(home, "rebirth-page")) yield return step;
            Page(plugin, -1);
            Check(Rebirth.Begin(fusion, 5, Rebirth.Vow.None, null) != null && player.Level == 35, "not into a world tier that is not open");
            int points = player.Myself.MySkills.AscensionPoints, materials = inventory.StoredSlots.Count(slot => slot != null && slot.MyItem != inventory.Empty && InventoryBags.KeptOnCharacterReset(slot.MyItem, inventory.Empty));
            long resets = FusionGameplay.CompletedRebirths(player);
            string said = Rebirth.Begin(fusion, 3, Rebirth.Vow.Life | Rebirth.Vow.Poverty, weapon);
            Check(said == null, $"reborn ({said})");
            yield return new WaitForSecondsRealtime(1.5f);
            Check(player.Level == 1 && player.CurrentExperience == 0 && !Rebirth.Pending, $"level {player.Level}");
            Check(inventory.Gold == 0 && DungeonContracts.SealsAt(2) == 0 && DungeonContracts.Active.Count == 0, "no gold, seals or contracts");
            Check(!Rebirth.Worn(inventory).Any(), $"nothing worn of {gear.Length} pieces ({string.Join(", ", Rebirth.Worn(inventory).Select(slot => slot.MyItem.ItemName))})");
            var gearLeft = Rebirth.Heirlooms(inventory).Select(slot => slot.MyItem).ToArray();
            Check(gearLeft.Length == 1 && gearLeft[0] == strong, $"the heirloom is the only gear left: {string.Join(", ", gearLeft.Select(item => item.ItemName))}");
            Check(inventory.CosmeticSlots.Where(slot => slot != null).Select(slot => slot.MyItem).SequenceEqual(kept) && inventory.StoredSlots.Count(slot => slot != null && slot.MyItem != inventory.Empty && InventoryBags.KeptOnCharacterReset(slot.MyItem, inventory.Empty)) == materials, $"looks and {materials} stacks of materials, scrolls and tools stay");
            Check(player.Myself.MySkills.AscensionPoints == points + total / Rebirth.PointsPerAscension, $"{total / Rebirth.PointsPerAscension} ascension points paid");
            Check(ZoneJournal.LifeBosses == 0 && ZoneJournal.LifeClears == 0 && Rebirth.Contracts == 0, "an empty journal");
            var world = AccessTools.Field(typeof(AscendantRealmsPlugin), "worldroot").GetValue(plugin) as WorldrootGameplay;
            Check(world.AtlasExperience == 0 && FusionGameplay.AtlasProgressionLevel(player) == 1, $"constellation points start over ({world.CurrentAtlas.Earned} earned)");
            Check(FusionGameplay.CompletedRebirths(player) == resets + 1, "the spells were reborn with the character");
            Check(Rebirth.Lives == 1 && Rebirth.WorldTier == 3 && HeroicRewards.SelectedTier >= 3 && TierLadder.Unlocked == 4, $"World Tier {Rebirth.WorldTier}, playing Tier {HeroicRewards.SelectedTier}, Tier {TierLadder.Unlocked} still open");
            string backups = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(profile)), "Rebirth backups");
            var copy = Directory.Exists(backups) ? Directory.GetDirectories(backups).OrderBy(folder => folder).Last() : null;
            var files = copy == null ? new string[0] : Directory.GetFiles(copy).Select(Path.GetFileName).ToArray();
            Check(files.Any(file => file.StartsWith("charSlot")) && files.Length >= 5 && File.ReadAllText(Directory.GetFiles(copy, "charSlot*")[0]).Contains("\"CharLevel\":35".Replace(":", ": ")) | File.ReadAllText(Directory.GetFiles(copy, "charSlot*")[0]).Contains("\"CharLevel\":35"), $"the character as it was is kept in {files.Length} files");
            string slotFile = Path.Combine(Application.persistentDataPath, "ESSaveData", "charSlot" + GameData.CurrentCharacterSlot.index);
            string saved = File.ReadAllText(slotFile).Replace(" ", "");
            Check(saved.Contains("\"CharLevel\":1,"), "the game saved level 1");

            // The new life.
            TierLadder.TestOpen = false;
            var heroic = HeroicProgression.Connect(out _);
            Check(!TierLadder.Allowed(2) && TierLadder.Allowed(3) && TierLadder.Allowed(4) && !TierLadder.Allowed(5), "Tiers 3 and 4 can be played");
            Check(plugin.FinderTierBlockedForTest(player, -(HeroicRewards.SelectedTier - 2)) != null, $"below it: {plugin.FinderTierBlockedForTest(player, -(HeroicRewards.SelectedTier - 2))}");
            heroic.ChangeTier(player, 1);
            yield return new WaitForSecondsRealtime(4f);
            Check(HeroicRewards.SelectedTier == 3, $"a lower tier goes back to the world tier ({HeroicRewards.SelectedTier})");
            Check(Mathf.Abs(Rebirth.ExperienceBonus - .3f) < .001f && Mathf.Abs(Rebirth.LootFactor - 1.15f) < .001f, "30% more experience and 15% better gear chances");
            Rebirth.Bought();
            Check(Rebirth.Broken == Rebirth.Vow.Poverty, "buying with seals breaks the Vow of Poverty");
            var past = (HashSet<string>)AccessTools.Field(typeof(Rebirth), "past").GetValue(null);
            Check(!past.Contains(strong.Id) && !Rebirth.TooStrong(strong, 1), "the heirloom can be worn at once");
            past.Add(strong.Id);
            Check(Rebirth.TooStrong(strong, 1) && !Rebirth.TooStrong(strong, Math.Min(35, strong.ItemLevel)), $"the same from the bank could not ({strong.ItemName}, level {strong.ItemLevel})");
            Rebirth.ReloadForTest();
            Check(Rebirth.Lives == 1 && Rebirth.WorldTier == 3 && Rebirth.Sworn == (Rebirth.Vow.Life | Rebirth.Vow.Poverty) && Rebirth.Broken == Rebirth.Vow.Poverty, "the life is saved and loaded");
            Page(plugin, 4);
            foreach (var step in Picture(home, "rebirth-after")) yield return step;
            Page(plugin, -1);

            // Interrupted before the game had saved anything, and after it had.
            player.Level = 35;
            Rebirth.PlanForTest(4, 0);
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!Rebirth.Pending && Rebirth.Lives == 1 && player.Level == 35, "interrupted before it began: nothing happened");
            player.Level = 1;
            DungeonContracts.AddSeals(9, 2);
            Rebirth.PlanForTest(4, 0);
            Rebirth.ReloadForTest();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!Rebirth.Pending && Rebirth.Lives == 2 && Rebirth.WorldTier == 4 && DungeonContracts.SealsAt(2) == 0, "interrupted after the save: finished at the next start");
            TierLadder.TestOpen = true;
            log($"  the character was level {own} before the test");
        }
    }
}
