#if PALADIN_FIXTURE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private string PaladinReadyOutput => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "paladin-ready.txt");

        private IEnumerator PaladinReadyDriver()
        {
            if (!FusionTestSession.IsIsolatedProfile) yield break;
            Application.runInBackground = true;
            bool starterStars = Environment.GetEnvironmentVariable("AR_PALADIN_STARTER_STARS") == "1";
            bool balance = Environment.GetEnvironmentVariable("AR_PALADIN_PARITY") == "1"
                || Environment.GetEnvironmentVariable("AR_PALADIN_CLASS_PROGRESSION") == "1";
            bool mana = Environment.GetEnvironmentVariable("AR_PALADIN_LIVE_MANA") == "1";
            bool map = Environment.GetEnvironmentVariable("AR_PALADIN_MAP") == "1";
            bool mapHotbar = Environment.GetEnvironmentVariable("AR_PALADIN_MAP_HOTBAR") == "1";
            bool expansion = Environment.GetEnvironmentVariable("AR_PALADIN_EXPANSION") == "1";
            bool capstones = Environment.GetEnvironmentVariable("AR_PALADIN_CAPSTONES") == "1"
                || Environment.GetEnvironmentVariable("AR_PALADIN_HOLY") == "1";
            if (Environment.GetEnvironmentVariable("AR_PALADIN_TRIAL") == "1" || starterStars || balance || mana || mapHotbar || expansion || capstones) PatchMissingSimNotice();
            float priorVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            File.WriteAllText(PaladinReadyOutput, "ErenTest Paladin setup" + Environment.NewLine);
            using (var steps = PaladinReadySteps())
            {
                while (true)
                {
                    bool next;
                    try { next = steps.MoveNext(); }
                    catch (Exception exception)
                    {
                        File.AppendAllText(PaladinReadyOutput, "FAIL " + exception + Environment.NewLine);
                        AudioListener.volume = priorVolume;
                        if (starterStars || balance || mana || map || mapHotbar || expansion || capstones) Application.Quit(1);
                        yield break;
                    }
                    if (!next) break;
                    yield return steps.Current;
                }
            }
            AudioListener.volume = priorVolume;
            File.AppendAllText(PaladinReadyOutput, "READY" + Environment.NewLine);
            if (starterStars || balance || mana || map || mapHotbar || expansion || capstones) Application.Quit(0);
        }

        private IEnumerator<object> PaladinReadySteps()
        {
            const BindingFlags methods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const int slot = 4;
            float deadline = Time.realtimeSinceStartup + 45f;
            MainMenu menu = null;
            while ((menu = UnityEngine.Object.FindObjectOfType<MainMenu>()) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            if (menu == null) throw new InvalidOperationException("ErenTest title menu did not arrive.");
            typeof(MainMenu).GetMethod("LaunchGame", methods).Invoke(menu, null);
            CharSelectManager select = null;
            deadline = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < deadline)
            {
                select = UnityEngine.Object.FindObjectOfType<CharSelectManager>();
                if (select != null && GameData.SaveSlots != null && GameData.SaveSlots.Count > slot
                    && GameData.SaveSlots[slot]?.CharName == "testpaladin") break;
                yield return null;
            }
            if (select == null || GameData.SaveSlots == null || GameData.SaveSlots.Count <= slot
                || GameData.SaveSlots[slot]?.CharName != "testpaladin" || GameData.SaveSlots[slot].CharClass != "Paladin")
                throw new InvalidOperationException("The level-35 Paladin slot did not appear.");
            typeof(CharSelectManager).GetMethod("SelectSlot", methods).Invoke(select, new object[] { slot });
            bool mapHotbar = Environment.GetEnvironmentVariable("AR_PALADIN_MAP_HOTBAR") == "1";
            bool starterStars = Environment.GetEnvironmentVariable("AR_PALADIN_STARTER_STARS") == "1";
            bool expansion = Environment.GetEnvironmentVariable("AR_PALADIN_EXPANSION") == "1";
            bool capstones = Environment.GetEnvironmentVariable("AR_PALADIN_CAPSTONES") == "1";
            bool holy = Environment.GetEnvironmentVariable("AR_PALADIN_HOLY") == "1";
            if (Environment.GetEnvironmentVariable("AR_PALADIN_LIVE_MANA") == "1" || mapHotbar || starterStars || expansion || capstones || holy)
            {
                var testSlot = GameData.SaveSlots[slot];
                testSlot.CurScene = testSlot.SceneName = "Azynthi";
                testSlot.currentPos = new Vector3(0f, 4f, 0f);
                GameData.SaveSlots[slot] = testSlot;
            }
            typeof(CharSelectManager).GetMethod("Play", methods).Invoke(select, null);
            deadline = Time.realtimeSinceStartup + 65f;
            while ((GameData.PlayerStats == null || GameData.InCharSelect || GameData.ItemDB == null || GameData.PlayerControl == null)
                && Time.realtimeSinceStartup < deadline) yield return null;
            if (Environment.GetEnvironmentVariable("AR_PALADIN_TIER10") == "1" && GameData.PlayerStats?.Myself != null)
                GameData.PlayerStats.Myself.Invulnerable = true;
            yield return new WaitForSecondsRealtime(2.5f);
            var player = GameData.PlayerStats;
            if (player == null || player.MyName != "testpaladin" || player.Level != 35 || !IsPaladin(player) || !PaladinPrototypeActive)
                throw new InvalidOperationException("The loaded character did not match testpaladin, level 35 Paladin.");
            if (Environment.GetEnvironmentVariable("AR_PALADIN_HOLY_PLAYTEST") == "1")
            {
                PrepareHolyPlaytest(player);
                if (Environment.GetEnvironmentVariable("AR_PALADIN_HOLY_FREE_CAST") == "1")
                    foreach (var step in EnableHolyPlaytestFreeCast(player)) yield return step;
                yield break;
            }
            if (holy)
            {
                if (Environment.GetEnvironmentVariable("AR_PALADIN_EFFECT_CATALOG") == "1")
                {
                    WritePaladinEffectCatalog();
                    yield break;
                }
                foreach (var step in VerifyHolyPaladin(player)) yield return step;
                yield break;
            }
            if (capstones)
            {
                foreach (var step in VerifyPaladinCapstones(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PALADIN_CLASS_PROGRESSION") == "1")
            {
                foreach (var step in VerifyPaladinClassProgression(player)) yield return step;
                yield break;
            }
            if (expansion)
            {
                foreach (var step in VerifyPaladinExpansion(player)) yield return step;
                yield break;
            }
            if (mapHotbar)
            {
                foreach (var step in VerifyPaladinMapAndHotbar(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PALADIN_MAP") == "1")
            {
                foreach (var step in CapturePaladinMap(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PALADIN_LIVE_MANA") == "1")
            {
                foreach (var step in CompareLiveDruidMana(player)) yield return step;
                yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PALADIN_PARITY") == "1")
            {
                VerifyPaladinParity(player);
                if (Environment.GetEnvironmentVariable("AR_PALADIN_TRIAL") != "1") yield break;
            }
            if (Environment.GetEnvironmentVariable("AR_PALADIN_STARTER_STARS") == "1")
            {
                foreach (var step in VerifyPaladinStarterStars(player)) yield return step;
                yield break;
            }
            if (!PaladinPrototypeArts.All(art => OwnPaladinArt(art) && PaladinRank(art) == 10))
                throw new InvalidOperationException("Some Paladin keystones are locked or below +10.");

            var hotkeys = Resources.FindObjectsOfTypeAll<Hotkeys>().Where(hotkey => hotkey && hotkey.gameObject.scene.IsValid()
                && hotkey.isActiveAndEnabled && HotbarType(hotkey) == Hotkeys.HKType.Spell).ToArray();
            foreach (var art in PaladinPrototypeArts)
                if (!hotkeys.Any(hotkey => HotbarSpell(hotkey)?.Id == PaladinSpell(art).Id))
                    throw new InvalidOperationException(PaladinArtName(art) + " is missing from the live hotbar.");
            if (Environment.GetEnvironmentVariable("AR_PALADIN_TRIAL") == "1")
            {
                using (var trial = PaladinHotbarTrial(player, hotkeys, methods))
                    while (trial.MoveNext()) yield return trial.Current;
                yield break;
            }
            var inventory = GameData.PlayerInv;
            var usable = Resources.FindObjectsOfTypeAll<Item>().Where(item => item && item != inventory.Empty && item.ItemLevel <= 35
                && item.ItemIcon != null && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))
                && !item.Id.StartsWith("ar_", StringComparison.Ordinal)).ToArray();
            var main = usable.Where(item => item.ThisWeaponType == Item.WeaponType.OneHandMelee && item.WeaponDmg > 0)
                .OrderBy(item => Math.Abs(item.WeaponDmg - 26)).ThenByDescending(item => item.HP).First();
            var sword = usable.Where(item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee && item.WeaponDmg > 0)
                .OrderBy(item => Math.Abs(item.WeaponDmg - 35)).ThenByDescending(item => item.HP).First();
            var shield = usable.Where(item => item.Shield && item.RequiredSlot == Item.SlotType.Secondary)
                .OrderByDescending(item => item.HP + item.Mana).First();
            foreach (var slotItem in inventory.EquipmentSlots)
            {
                if (slotItem == null) continue;
                var type = EquipmentSlotType(slotItem);
                var item = type == Item.SlotType.Primary ? main : type == Item.SlotType.Secondary ? shield
                    : usable.Where(candidate => candidate.RequiredSlot == type && (candidate.HP > 0 || candidate.Mana > 0))
                        .OrderByDescending(candidate => candidate.HP + candidate.Mana + candidate.ItemLevel / 2)
                        .FirstOrDefault();
                if (item == null) continue;
                slotItem.MyItem = item;
                slotItem.Quantity = 1;
                slotItem.UpdateSlotImage();
            }
            if (!inventory.AddItemToInv(sword)) throw new InvalidOperationException("The two-handed melee weapon could not be added.");
            var moonBolt = Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell.SpellName == "Moon Bolt");
            if (!player.Myself.MySpells.KnownSpells.Contains(moonBolt)) player.Myself.MySpells.KnownSpells.Add(moonBolt);
            foreach (string skillName in new[] { "Shield Bash", "Stunning Strike", "Block", "Block II", "Block III", "Block IV" })
            {
                var skill = Resources.FindObjectsOfTypeAll<Skill>().FirstOrDefault(candidate => candidate.SkillName == skillName);
                if (skill != null && !player.Myself.MySkills.KnownSkills.Contains(skill)) player.Myself.MySkills.KnownSkills.Add(skill);
            }
            inventory.UpdatePlayerInventory();
            player.CalcStats();
            player.CurrentHP = player.CurrentMaxHP;
            player.CurrentMana = player.GetCurrentMaxMana();
            RefreshKeystoneBook();
            GameData.GM.SaveGameData(true);
            yield return new WaitForSecondsRealtime(.6f);
            File.AppendAllLines(PaladinReadyOutput, new[]
            {
                "Loaded native Paladin testpaladin at level 35",
                "Hotbar 1 Last Rampart +10",
                "Hotbar 2 Soluna’s Verdict +10",
                "Hotbar 3 Syzygy +10",
                "Hotbar 4 Dawnseal +10",
                "Main hand: " + main.ItemName,
                "Shield: " + shield.ItemName,
                "Backpack two-hander: " + sword.ItemName,
                "Native Moon Bolt, Shield Bash and Stunning Strike available"
            });
        }

        private void PrepareHolyPlaytest(Stats player)
        {
            var arts = new[] { PaladinArt.Verdict, PaladinArt.VowOfSteel, PaladinArt.IronVigil,
                PaladinArt.GuardiansResolve, PaladinArt.FaithAegis, PaladinArt.KeepTheCandle,
                PaladinArt.MeasuredMercy, PaladinArt.RestoringVow, PaladinArt.SealOfDawn, PaladinArt.HallowedChalice };
            var save = GetLedger(player) ?? throw new InvalidOperationException("The test Paladin fusion ledger was unavailable.");
            var atlasStore = (AtlasStore)AccessTools.DeclaredMethod(typeof(WorldrootGameplay), "StoreFor")
                .Invoke(worldroot, new object[] { player });
            atlasStore.GainExperience(GrandAtlas.MaxAtlasXp - atlasStore.Experience);
            foreach (var art in arts)
            {
                int branch = PaladinConstellations.ArtBranch(art);
                int node = PaladinConstellations.ArtNodeOf(art);
                if (!OwnPaladinArt(art) && !worldroot.ChangeAtlas(atlas => atlas.BuyPath(branch, node)))
                    throw new InvalidOperationException("Could not unlock " + PaladinArtName(art));
                if (save.Rank(PaladinKey(art)) < 10) PrepareManaTrialFusion(PaladinKey(art), PaladinArtName(art));
            }

            RefreshKeystoneBook();
            var hotbar = (IList)AccessTools.Field(typeof(HotkeyManager), "FirstHotkeys").GetValue(GameData.GM.HKManager);
            var assign = AccessTools.DeclaredMethod(typeof(Hotkeys), "AssignSpellFromBook", new[] { typeof(Spell) });
            for (int index = 0; index < arts.Length; index++)
            {
                var art = arts[index];
                var key = (Hotkeys)hotbar[index];
                var spell = PaladinSpell(art);
                assign.Invoke(key, new object[] { spell });
                if (!OwnPaladinArt(art) || PaladinRank(art) != 10 || HotbarSpell(key)?.Id != spell.Id)
                    throw new InvalidOperationException("Could not verify hotbar assignment for " + PaladinArtName(art));
                File.AppendAllText(PaladinReadyOutput, $"{(index + 1) % 10} {PaladinArtName(art)} +10{Environment.NewLine}");
            }

            var inventory = player.MyInv;
            if (!inventory.StoredSlots.Any(slot => slot?.MyItem?.ThisWeaponType == Item.WeaponType.TwoHandMelee)
                && !HasPaladinTwoHander)
            {
                var sword = GameData.ItemDB.ItemDB.First(item => item && item.WeaponDmg > 0 && !item.Template
                    && item.ItemLevel <= player.Level && item.ThisWeaponType == Item.WeaponType.TwoHandMelee
                    && item.Classes?.Contains(player.CharacterClass) == true);
                if (!inventory.AddItemToInv(sword)) throw new InvalidOperationException("The test two-handed weapon did not fit in the backpack.");
            }
            player.CurrentHP = player.CurrentMaxHP;
            player.CurrentMana = player.GetCurrentMaxMana();
            GameData.GM.SaveGameData(true);
            File.AppendAllText(PaladinReadyOutput, $"Loaded {player.MyName}, level {player.Level}, in {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}. Shield equipped: {HasPaladinShield}.{Environment.NewLine}");
        }

        private static bool IsHolyPlaytestPaladin(Stats stats) => FusionTestSession.IsIsolatedProfile
            && stats != null && stats == GameData.PlayerStats && stats.MyName == "testpaladin";

        private static void FreeHolyNativeCost(Stats __1, ref int __result)
        { if (IsHolyPlaytestPaladin(__1)) __result = 0; }

        private static void FreeHolyArtCost(Stats __2, ref int __result)
        { if (IsHolyPlaytestPaladin(__2)) __result = 0; }

        private static void FreeHolyNativeRecovery(CastSpell __2, ref float __result)
        { if (IsHolyPlaytestPaladin(__2?.MyChar?.MyStats)) __result = 0f; }

        private static void FreeHolyArtRecovery(Stats __1, ref float __result)
        { if (IsHolyPlaytestPaladin(__1)) __result = 0f; }

        private static void FreeHolySharedRecovery(Stats __0, ref float __result)
        { if (IsHolyPlaytestPaladin(__0)) __result = 0f; }

        private static void FreeHolyRemainingRecovery(ref float __result)
        { if (IsHolyPlaytestPaladin(GameData.PlayerStats)) __result = 0f; }

        private IEnumerable<object> EnableHolyPlaytestFreeCast(Stats player)
        {
            var hooks = new Harmony("local.erentest.testpaladin.free-casting");
            MethodInfo Add(Type type, string target, string postfix)
            {
                var method = AccessTools.DeclaredMethod(type, target) ?? throw new MissingMethodException(type.FullName, target);
                hooks.Patch(method, postfix: new HarmonyMethod(AccessTools.DeclaredMethod(typeof(FusionGameplay), postfix)));
                return method;
            }
            var nativeCost = Add(typeof(WorldrootGameplay), "CastingManaAtRank", nameof(FreeHolyNativeCost));
            var nativeRecharge = Add(typeof(WorldrootGameplay), "ApplyIndividualRecovery", nameof(FreeHolyNativeRecovery));
            var nativeShared = Add(typeof(WorldrootGameplay), "ApplySharedRecovery", nameof(FreeHolyNativeRecovery));
            Add(typeof(WorldrootGameplay), "KeystoneSharedRecovery", nameof(FreeHolySharedRecovery));
            Add(typeof(FusionGameplay), nameof(PaladinMana), nameof(FreeHolyArtCost));
            Add(typeof(FusionGameplay), nameof(PaladinRecharge), nameof(FreeHolyArtRecovery));
            Add(typeof(FusionGameplay), nameof(PaladinCooldownRemaining), nameof(FreeHolyRemainingRecovery));
            RefreshKeystoneBook();

            var spell = player.Myself.MySpells.KnownSpells.First(known => known && known.ManaCost > 0
                && known.Id?.StartsWith("ar_paladin_", StringComparison.Ordinal) != true);
            object[] recovery = { 20f, spell, player.Myself.MySpells };
            if ((int)nativeCost.Invoke(null, new object[] { spell, player, 0 }) != 0
                || (float)nativeRecharge.Invoke(null, recovery) != 0 || (float)nativeShared.Invoke(null, recovery) != 0
                || PaladinAvailableArts.Any(art => PaladinMana(art, PaladinRank(art), player) != 0 || PaladinRecharge(art, player) != 0f))
                throw new InvalidOperationException("Free casting values did not apply to the test Paladin.");

            int mana = player.CurrentMana;
            try
            {
                foreach (var seal in new[] { PaladinArt.SealOfDawn, PaladinArt.HallowedChalice, PaladinArt.HallowedChalice })
                {
                    player.CurrentMana = 0;
                    if (!CastPaladinArt(seal)) throw new InvalidOperationException(PaladinArtName(seal) + ": " + Status);
                    float deadline = Time.realtimeSinceStartup + 4f;
                    while (paladinCast.HasValue && Time.realtimeSinceStartup < deadline) yield return null;
                    if (paladinCast.HasValue || !PaladinSealActive(player.Myself) || paladinSeal.Art != seal
                        || PaladinCooldownRemaining(seal) != 0f || player.CurrentMana != 0)
                        throw new InvalidOperationException("The zero-mana seal cast failed: " + PaladinArtName(seal));
                }
            }
            finally
            {
                ResetPaladinSeals();
                player.CurrentMana = mana;
            }
            File.AppendAllText(PaladinReadyOutput, "PASS free casting for native spells and all Paladin keystones. Consecutive seal casts succeeded with zero mana.\n");
            var view = (AscendantRealmsPlugin)AccessTools.Field(typeof(AscendantRealmsPlugin), "activeAtlas").GetValue(null);
            var atlasOpen = AccessTools.Field(typeof(AscendantRealmsPlugin), "open");
            view.StartCoroutine(ObserveHolyPlaytestF8(view, atlasOpen));
        }

        private IEnumerator ObserveHolyPlaytestF8(AscendantRealmsPlugin view, FieldInfo atlasOpen)
        {
            for (int presses = 0; presses < 2;)
            {
                yield return null;
                if (!Input.GetKeyDown(KeyCode.F8)) continue;
                yield return new WaitForEndOfFrame();
                bool open = (bool)atlasOpen.GetValue(view);
                File.AppendAllText(PaladinReadyOutput, $"F8 Atlas {open}{Environment.NewLine}");
                string capture = Environment.GetEnvironmentVariable("AR_PALADIN_ATLAS_CAPTURE");
                if (open && !string.IsNullOrEmpty(capture)) ScreenCapture.CaptureScreenshot(capture);
                presses++;
            }
        }

        private void VerifyPaladinParity(Stats player)
        {
            void Write(string line) => File.AppendAllText(PaladinReadyOutput, line + Environment.NewLine);
            var heroic = HeroicProgression.Connect(out string status);
            if (heroic == null || !heroic.EnsureProfile(player))
                throw new InvalidOperationException("Could not load the Paladin Heroic profile. " + status);
            var abilities = heroic.Abilities(player, false).Concat(heroic.Abilities(player, true)).ToArray();
            if (!abilities.Any(aa => aa.Category == "Class") || !abilities.Any(aa => aa.Activated)
                || !abilities.Any(aa => aa.Name == "Armor Mastery")
                || !abilities.Any(aa => aa.Name == "Crystal Attunement" && aa.Description.Contains("spell mastery XP")))
                throw new InvalidOperationException("The Paladin roster is missing the shared or class AA definitions.");
            foreach (var group in abilities.GroupBy(aa => aa.Category))
                Write("AA " + group.Key + " | " + string.Join(", ", group.Select(aa => $"{aa.Name} ({aa.MaxRank})")));

            var spells = SpellConstellations.CatalogForClass(player.CharacterClass).Where(spell => spell.ManaCost > 0
                && !spell.WornEffect && !string.IsNullOrEmpty(spell.Id) && spell.Id.All(char.IsDigit)).ToArray();
            if (spells.Length == 0) throw new InvalidOperationException("No native Paladin spells were loaded.");
            foreach (var spell in spells)
            {
                var costs = Enumerable.Range(0, 11).Select(rank => WorldrootGameplay.CastingManaAtRank(spell, player, rank)).ToArray();
                if (costs[0] <= 0 || costs[10] <= costs[0] || costs.Skip(1).Where((cost, index) => cost < costs[index]).Any())
                    throw new InvalidOperationException("Mana rank curve failed for " + spell.SpellName);
                Write($"NATIVE | {spell.SpellName} | lv {spell.RequiredLevel} | {costs[0]}–{costs[10]} mana");
            }
            foreach (var art in PaladinPrototypeArts)
            {
                var spell = PaladinSpell(art);
                var (hit, dots, healing, hots) = MasteryEffects(spell, false, 0, 0);
                if (hit != IsPaladinAttack(art) || healing != (art == PaladinArt.Dawnseal) || dots || hots)
                    throw new InvalidOperationException("Mastery role failed for " + spell.SpellName);
                int previousMana = 0, previousPower = 0;
                for (int rank = 0; rank <= 10; rank++)
                {
                    int mana = PaladinMana(art, rank, player);
                    int power = hit ? PaladinDamage(player, art, rank, false) : art == PaladinArt.Dawnseal
                        ? DawnsealHealing(player, player.Myself, rank) : RampartBudget(player.CurrentMaxHP, rank);
                    if (mana <= previousMana || power < previousPower || hit && power == previousPower)
                        throw new InvalidOperationException($"Rank curve failed for {spell.SpellName} +{rank}.");
                    previousMana = mana;
                    previousPower = power;
                    Write($"KEYSTONE | {spell.SpellName} | +{rank} | {mana} mana | {power} role value");
                }
                var cadence = GetMasteryCadence(PaladinKey(art), player);
                int award = MasteryWindowBudget(player.Myself, cadence);
                if (award <= 0 || Math.Abs(cadence.Seconds - (PaladinCastTime(art, player) + PaladinRecharge(art, player))) > .01f)
                    throw new InvalidOperationException("Mastery cadence failed for " + spell.SpellName);
                Write($"MASTERY | {spell.SpellName} | {cadence.Seconds:0.##}s | {award / (double)SpellMasteryBook.ExperiencePrecision:0.##} XP");
            }
            for (int tier = 0; tier <= 10; tier++)
            {
                float multiplier = HeroicRewards.SpellExperienceMultiplier(tier, player) / HeroicRewards.SpellExperienceMultiplier(0, player);
                if (Math.Abs(multiplier - (1f + .2f * tier)) > .001f)
                    throw new InvalidOperationException($"Heroic Tier {tier} mastery multiplier was {multiplier}.");
                Write($"TIER | {tier} | {multiplier:0.##}× mastery XP");
            }

            var originalMastery = currentMastery;
            string scratch = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".paladin-mastery");
            try
            {
                currentMastery = new SpellMasteryBook(scratch);
                foreach (var art in PaladinPrototypeArts)
                {
                    string key = PaladinKey(art);
                    int before = art == PaladinArt.Dawnseal ? DawnsealShield(player.Myself)
                        : IsPaladinAttack(art) ? PaladinDamage(player, art, 10, true) : FlatArmorWithMastery(16, key);
                    currentMastery.Award(key, int.MaxValue);
                    int atFifty = art == PaladinArt.Dawnseal ? DawnsealShield(player.Myself)
                        : IsPaladinAttack(art) ? PaladinDamage(player, art, 10, true) : FlatArmorWithMastery(16, key);
                    if (currentMastery.Progress(key).Level != 50 || atFifty <= before || !currentMastery.RebirthSkill(key, false))
                        throw new InvalidOperationException("Level 50 scaling or rebirth failed for " + PaladinArtName(art));
                    int reborn = art == PaladinArt.Dawnseal ? DawnsealShield(player.Myself)
                        : IsPaladinAttack(art) ? PaladinDamage(player, art, 10, true) : FlatArmorWithMastery(16, key);
                    if (currentMastery.Progress(key).Level != 1 || reborn <= before || reborn >= atFifty)
                        throw new InvalidOperationException("Permanent mastery scaling failed for " + PaladinArtName(art));
                    Write($"REBIRTH | {PaladinArtName(art)} | {before} → {atFifty} → {reborn}");
                }
            }
            finally
            {
                currentMastery = originalMastery;
                foreach (string file in Directory.EnumerateFiles(Path.GetTempPath(), Path.GetFileName(scratch) + "*"))
                    File.Delete(file);
            }
        }
    }
}
#endif
