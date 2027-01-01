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
        private readonly Dictionary<string, SpellMasteryBook> masteryBooks = new Dictionary<string, SpellMasteryBook>(StringComparer.OrdinalIgnoreCase);
        private SpellMasteryBook currentMastery;
        private float nextMasteryFlush;
        private bool warnedMastery;
        private bool masteryChimePending;
        private Stats resetAppliedFor;
        private long appliedReset;
        private float nextCharacterResetAttempt;
        private bool savingCharacterReset, characterResetSaved;
        private float nextMasteryChime;
        private AudioClip masteryChime;

        private void InstallMasterySaveHook()
        {
            var method = AccessTools.DeclaredMethod(typeof(GameManager), "SaveGameData", new[] { typeof(bool) });
            harmony.Patch(method, postfix: PatchMethod(nameof(FlushSavedMastery)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameData), nameof(GameData.SaveData)),
                postfix: PatchMethod(nameof(ObserveCharacterResetSave)));
        }

        private static void FlushSavedMastery() => active?.FlushMastery();

        private static void ObserveCharacterResetSave(bool __result)
        {
            if (active?.savingCharacterReset == true) active.characterResetSaved |= __result;
        }

        private void SelectMastery(string profilePath)
        {
            spellExperienceScrollPending = File.Exists(profilePath + ".spell-xp-scroll");
            nextSpellExperienceScrollRetry = 0f;
            warnedMastery = false;
            recentSpellDamage.Clear();
            recentSpellHealing.Clear();
            masteryChimePending = false;
            if (masteryBooks.TryGetValue(profilePath, out currentMastery)) return;
            try
            {
                currentMastery = new SpellMasteryBook(profilePath + ".spellxp");
                masteryBooks.Add(profilePath, currentMastery);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportMasteryFailure(exception);
            }
        }

        internal void FlushMastery()
        {
            foreach (var book in masteryBooks.Values)
            {
                try { book.Flush(); }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
                {
                    ReportMasteryFailure(exception);
                }
            }
        }

        private void ReportMasteryFailure(Exception exception)
        {
            Status = "Could not read or save spell XP. Check the Lunaris log.";
            if (warnedMastery) return;
            warnedMastery = true;
            Debug.LogError("[AscendantRealms] Spell XP storage error. " + exception);
        }

        private static string MasteryKey(Spell spell)
        {
            if (IsPaladinSkillKey(spell?.Id)) return spell.Id;
            return DungeonWornEffects.MasteryKey(spell) ?? DungeonLoot.ProcMasteryKey(spell)
                ?? (spell != null && Decode(spell.Id, KeystonePrefix, out int branch, out int node)
                ? AbilityKey(branch, node) : DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art) ? PaladinKey(art) : SpellKey(spell));
        }

        private int MasteryLevel(string key) => currentMastery?.Progress(key).Level ?? 0;

        private float MasteryPower(string key) =>
            currentMastery == null ? 0f : currentMastery.RunPower(key) + currentMastery.BankedPower(key);

        private float UtilityPower(string key) =>
            currentMastery == null ? 0f : currentMastery.UtilityRunPower(key) + currentMastery.BankedUtilityPower(key);

        internal const int SpellResetCharacterLevel = 35;
        internal static long CompletedRebirths(Stats player)
        {
            var game = active;
            if (!FusionTestSession.IsActive(player) || game?.GetLedger(player) == null || game.currentMastery == null) return 0;
            return game.currentMastery.Resets - (game.currentMastery.CharacterResetPending ? 1 : 0);
        }
        internal static bool HasReachedSpellResetLevel(Stats player) => FusionTestSession.IsActive(player)
            && (player.Level >= SpellResetCharacterLevel
                || (active?.GetLedger(player) != null && active.currentMastery?.ReachedResetLevel == true));

        internal static int AtlasProgressionLevel(Stats player) =>
            !Rebirth.Reborn && HasReachedSpellResetLevel(player) ? Math.Max(player.Level, SpellResetCharacterLevel) : player.Level;

        internal bool CanResetAllSpells(Stats player) =>
            player != null && player.Level >= SpellResetCharacterLevel && !GameData.Zoning
            && player.Myself != null && player.Myself.Alive && GameData.PlayerInv != null && GameData.GM != null
            && GetLedger(player) != null && currentMastery != null && !currentMastery.CharacterResetPending
            && !HasPendingSkillRebirth(player) && !spellExperienceScrollPending;

        internal bool ResetAllSpells(Stats player)
        {
            if (!CanResetAllSpells(player)) return false;
            if (GameData.MouseSlot?.dragging == true || GameData.ItemOnCursor != null
                || GameData.VendorWindowOpen || GameData.AuctionWindowOpen)
            {
                LogSpellProgress("Put down the cursor item and close any vendor or auction window before resetting.");
                return false;
            }
            try
            {
                if (!currentMastery.BeginCharacterReset()) return false;
                CompleteCharacterReset(player);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                ReportMasteryFailure(exception);
                return false;
            }
        }

        private void UpdateCharacterReset(Stats player)
        {
            var book = currentMastery;
            if (book == null || GameData.Zoning || Time.unscaledTime < nextCharacterResetAttempt
                || (!book.CharacterResetPending && (book.ReachedResetLevel || player.Level < SpellResetCharacterLevel))) return;
            try
            {
                if (book.CharacterResetPending && GameData.PlayerInv != null && GameData.GM != null)
                    CompleteCharacterReset(player);
                else if (player.Level >= SpellResetCharacterLevel) book.MarkReachedResetLevel();
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidDataException)
            {
                nextCharacterResetAttempt = Time.unscaledTime + 5f;
                ReportMasteryFailure(exception);
            }
        }

        private void CompleteCharacterReset(Stats player)
        {
            var inventory = GameData.PlayerInv;
            if (resetAppliedFor != player || appliedReset != currentMastery.Resets)
            {
                // A saved level 1 means the native reset completed before the journal was cleared.
                if (player.Level != 1)
                {
                    var removed = inventory.EquipmentSlots.Concat(inventory.CosmeticSlots).Concat(inventory.StoredSlots)
                        .Where(slot => slot != null && !slot.TrashSlot && slot.MyItem != null && slot.MyItem != inventory.Empty
                            && !InventoryBags.KeptOnCharacterReset(slot.MyItem, inventory.Empty) && !Rebirth.Keeps(slot, inventory)).Distinct().ToArray();
                    foreach (var slot in removed)
                    {
                        slot.MyItem = inventory.Empty;
                        slot.Quantity = 1;
                        slot.UpdateSlotImage();
                    }
                    Rebirth.Apply(player, inventory);
                    player.Level = 1;
                    player.CurrentExperience = 0;
                    player.SetXpForLevelUp();
                    EquipmentEnchantments.Invalidate();
                    inventory.UpdatePlayerInventory();
                    player.CurrentHP = Mathf.Min(player.CurrentHP, player.CurrentMaxHP);
                    player.CurrentMana = Mathf.Min(player.CurrentMana, player.GetCurrentMaxMana());
                }
                resetAppliedFor = player;
                appliedReset = currentMastery.Resets;
                characterResetSaved = false;
                foreach (var bar in spellbookBars.Values)
                    if (bar.Key != null) changedSpellbookExperience.Add(bar.Key);
                nextHotbarRefresh = 0f;
                masteryChimePending = false;
            }

            if (!characterResetSaved)
            {
                savingCharacterReset = true;
                try { GameData.GM.SaveGameData(false); }
                finally { savingCharacterReset = false; }
                if (!characterResetSaved) throw new IOException("The game did not confirm the character reset save.");
            }
            currentMastery.FinishCharacterReset();
            player.CalcStats();
            LogSpellProgress($"Character reset to level 1 and spells to level 0. Banked {SpellMasteryBook.RebirthRetention}% of regular mastery gains. Summons kept their flat damage and gained original-base pet stats.");
        }

        private static void AddMasteryExperience(Character caster, string key, int successfulEvents = 1)
        {
            var game = active;
            if (successfulEvents <= 0 || key == null || game == null || caster == null
                || caster != GameData.PlayerStats?.Myself || game.GetLedger(caster.MyStats) == null) return;
            if (game.currentMastery == null || game.spellExperienceScrollPending) return;
            int experience = game.ClaimMasteryExperience(caster, key);
            if (experience == 0) return;
            int reached = game.MasteryLevel(key);
            if (game.currentMastery.AwardPrecise(key, experience))
            {
                if (DungeonWornEffects.IsMasteryKey(key))
                    DungeonWornEffects.Refresh(caster.MyStats.MyInv);
                game.masteryChimePending = true;
                string spell = MasterySpellName(key);
                if (!string.IsNullOrEmpty(spell))
                {
                    LogSpellProgress($"{spell} reached mastery level {game.MasteryLevel(key)}.");
                    SpellForms.Levelled(key, spell, reached, game.MasteryLevel(key));
                }
            }
            game.changedSpellbookExperience.Add(key);
        }

        private static bool TryKeystoneMasteryKey(string key, out int branch, out int node)
        {
            branch = node = -1;
            if (key == null || !key.StartsWith("ability_", StringComparison.Ordinal)) return false;
            int separator = key.IndexOf('_', "ability_".Length);
            return separator >= 0 && int.TryParse(key.Substring("ability_".Length, separator - "ability_".Length), out branch)
                && branch >= 0 && branch < GrandAtlas.Specs.Length
                && int.TryParse(key.Substring(separator + 1), out node) && GrandAtlas.IsKeystone(node);
        }

        private static string MasterySpellName(string key)
        {
            if (TryReaverMasteryKey(key, out var reaver)) return ReaverArtName(reaver);
            if (key.StartsWith("spell_", StringComparison.Ordinal))
                return SpellConstellations.FromKey(key)?.SpellName
                    ?? EquippedProcMasterySpells(GameData.PlayerStats).FirstOrDefault(spell => MasteryKey(spell) == key)?.SpellName
                ?? (WorldrootGameplay.EquippedAura(GameData.PlayerStats) is Spell aura && aura != null && MasteryKey(aura) == key ? aura.SpellName : null);

            return PaladinMasteryName(key) ?? PaladinNativeSkillFromKey(key)?.SkillName
                ?? (TryKeystoneMasteryKey(key, out int branch, out int node) ? GrandAtlas.Name(branch, node) : null);
        }

        private static void LogSpellProgress(string message) =>
            UpdateSocialLog.LogAdd(new ChatLogLine(message, ChatLogLine.LogType.SystemMessages, "yellow"));

        private void PlayMasteryChime()
        {
            if (!masteryChimePending || Time.unscaledTime < nextMasteryChime) return;
            masteryChimePending = false;
            nextMasteryChime = Time.unscaledTime + .45f;
            float volume = Mathf.Clamp01(GameData.MasterVol * GameData.SFXVol * .65f);
            if (GameData.PlayerAud == null || volume <= .001f) return;

            if (masteryChime == null)
            {
                var samples = RenderMasteryChime();
                masteryChime = AudioClip.Create("Spell level chime", samples.Length, 1, SoundSampleRate, false);
                masteryChime.hideFlags = HideFlags.HideAndDontSave;
                masteryChime.SetData(samples, 0);
            }
            GameData.PlayerAud.PlayOneShot(masteryChime, volume);
        }

        private static float[] RenderMasteryChime()
        {
            const double duration = .56;
            var samples = new float[(int)(duration * SoundSampleRate)];
            for (int i = 0; i < samples.Length; i++)
            {
                double time = (double)i / SoundSampleRate;
                double fade = Math.Min(1, (duration - time) / .04);
                samples[i] = (float)(fade * (Bell(time, 659.25) * .32 + Bell(time - .075, 987.77) * .46));
            }
            return samples;
        }

        private static double Bell(double time, double frequency)
        {
            if (time <= 0) return 0;
            double phase = 2 * Math.PI * frequency * time;
            return Math.Min(1, time / .005) * (Math.Sin(phase) * Math.Exp(-8 * time)
                + .23 * Math.Sin(phase * 2.01) * Math.Exp(-17 * time)
                + .12 * Math.Sin(phase * 3.17) * Math.Exp(-28 * time));
        }

        private static string MasteryAwardKey(ResolveFrame frame, Character caster, Spell spell)
        {
            if (frame != null && frame.Caster == caster &&
                (frame.Spell == spell || frame.Spell.StatusEffectToApply == spell || SpellKey(frame.Spell) == SpellKey(spell)))
                return MasteryKey(frame.Spell);
            return MasteryKey(spell);
        }

        private static float MasteryBonus(float power, bool healing, bool periodic, bool summon = false) =>
            power * (periodic ? 1 : healing ? 2 : summon ? 1 : 3);

        private static float UtilityMasteryPercent(float power) => power * .25f;

        private static bool IsUtilitySpell(Spell spell) => spell != null && !spell.WornEffect
            && (!IsDamageSpell(spell) || DealsNoDamage(spell)) && !IsHealingSpell(spell) && !IsNativeSummon(spell)
            && !DecodePaladin(spell.Id, PaladinSpellPrefix, out _);

        private static bool IsUtilityKeystone(int branch, int node) =>
            !IsLivingFortress(branch, node) && !OffensiveTier(KeystoneTierStyle(branch, node)) && !KeystoneUsesHealingExperience(branch, node)
                && ManaSupportStyle(branch, node) != ManaSupport.Lucid && EndStars[branch, node - 18] != Ability.Summon;

        private static float UtilitySpellTiming(Stats caster, Spell spell)
        {
            var game = active;
            return IsUtilitySpell(spell) && game?.GetLedger(caster) != null ? UtilityMasteryPercent(game.UtilityPower(MasteryKey(spell))) : 0f;
        }

        private static float UtilityKeystoneTiming(Stats caster, int branch, int node)
        {
            var game = active;
            return IsUtilityKeystone(branch, node) && game?.GetLedger(caster) != null
                ? UtilityMasteryPercent(game.UtilityPower(AbilityKey(branch, node))) : 0f;
        }

        internal static float UtilityIndividualRecovery(float time, Spell spell, Stats caster)
        {
            float reduction = UtilitySpellTiming(caster, spell);
            if (IsUtilitySpell(spell)) reduction += CastingRank(spell, caster);
            return WorldrootGameplay.ApplyTimingCurve(time, time * (1f - reduction / 100f), AtlasStat.Recovery, caster);
        }

        internal static int RankedNativeManaRestore(int amount, int rank) =>
            rank <= 0 || amount <= 0 ? amount : amount + Math.Max(rank, Mathf.RoundToInt(amount * rank * .02f));

        // Mana restoring spells gain as much mana from mastery as healing spells gain health.
        internal static int ManaMasteryBonus(Stats caster, Spell spell)
        {
            var game = active;
            return game == null || !RestoresMana(spell) || game.GetLedger(caster) == null ? 0
                : Mathf.RoundToInt(MasteryBonus(game.MasteryPower(MasteryKey(spell)), healing: true, periodic: false));
        }

        // Dark Ritual restores a share of maximum mana, and never less than the game's own amount.
        internal const int DarkRitualManaPercent = 10;
        internal static int NativeManaRestore(Spell spell, Stats recipient, int amount) =>
            spell != null && recipient != null && spell.SpellName == "Dark Ritual" && RestoresMana(spell)
                ? Math.Max(amount, Pct(recipient.GetCurrentMaxMana(), DarkRitualManaPercent)) : amount;

        // What a Reaver keystone gains from this much mastery.
        private static IEnumerable<string> ReaverMasteryLines(ReaverArt art, float power)
        {
            var info = ReaverArts[(int)art];
            if (info.Power > 0)
            {
                if (art != ReaverArt.MutualTorment) yield return $"+{MasteryBonus(power, false, false):0.###} direct damage";
                yield return $"+{MasteryBonus(power, false, true):0.###} damage/tick";
            }
            if (info.Role == ReaverRole.Warden || info.Power == 0)
                yield return $"+{MasteryBonus(power, true, false):0.###} " + (art == ReaverArt.DarkRitual ? "mana restored" : art == ReaverArt.EmitVitae ? "healing" : "ward strength");
        }

        internal static float DirectHealingMasteryBonus(Stats caster, Spell spell)
        {
            var game = active;
            if (game == null || spell == null || spell.WornEffect || game.GetLedger(caster) == null) return 0;
            var frame = game.resolver;
            string key = MasteryAwardKey(frame, caster.Myself, spell);
            float power = frame != null && frame.Caster == caster.Myself && key == MasteryKey(frame.Spell)
                ? frame.MasteryPower : game.MasteryPower(key);
            return MasteryBonus(power, healing: true, periodic: false);
        }

        internal static float PeriodicMasteryBonus(StatusEffect effect, Stats caster)
        {
            var game = active;
            var save = game?.GetLedger(caster);
            if (save == null) return 0;
            string key = game.CompanionMasteryKey(effect.Owner) ?? MasteryKey(game.OriginOf(effect, save));
            return MasteryBonus(game.MasteryPower(key), healing: false, periodic: true);
        }

        internal static void RecordPeriodicMastery(StatusEffect effect, Character caster, int actual)
        {
            var game = active;
            var save = game?.GetLedger(caster?.MyStats);
            if (save == null || effect?.Effect == null || effect.Effect.WornEffect || actual <= 0) return;
            string key = game.CompanionMasteryKey(effect.Owner) ?? MasteryKey(game.OriginOf(effect, save));
            AddMasteryExperience(caster, key);
        }

        private string CompanionMasteryKey(Character pet)
        {
            if (pet == null || pet.Master == null || pet.Master != GameData.PlayerStats?.Myself) return null;
            if (GroveState(pet) is GroveSummon summon) return AbilityKey(18, summon.Guardian ? 18 : 19);
            return MasteryKey(CompanionFusion(pet.MyStats)?.Spell);
        }

        internal AtlasTextSection KeystoneMasterySection(int branch, int node, Stats player) =>
            MasterySection(KeystoneSpell(branch, node), player);

        internal static AtlasTextSection[] KeystoneMasteryPanels(Spell spell, Stats player)
        {
            if (spell == null || active?.GetLedger(player) == null) return Array.Empty<AtlasTextSection>();
            var (current, banked) = MasteryBreakdown(spell, player);
            return new[]
            {
                new AtlasTextSection("Current mastery", current.Length == 0 ? new[] { "No bonus yet." } : current),
                new AtlasTextSection("Permanent rebirths", banked.Length == 0 ? new[] { "No bonus banked." } : banked)
            };
        }

        private static AtlasTextSection[] WithMastery(AtlasTextSection[] sections, Spell spell, Stats player)
        {
            var mastery = MasterySection(spell, player);
            if (mastery == null) return sections;
            var combined = new AtlasTextSection[sections.Length + 1];
            combined[0] = mastery;
            Array.Copy(sections, 0, combined, 1, sections.Length);
            return combined;
        }

        private static bool KeystoneUsesHealingExperience(int branch, int node) =>
            KeystoneHealingStyle(branch, node) != HealingStyle.None
            || IsAncientTotem(branch, node)
            || KeystoneCompanionStyle(branch, node) == CompanionStyle.Bond
            || KeystoneWoundStyle(branch, node) == WoundStyle.Pact || IsSeedRescue(branch, node);

        private static Spell AttachedEffect(Spell spell) => spell.StatusEffectToApply != spell ? spell.StatusEffectToApply : null;

        private static bool IsNativeAreaDamage(Spell spell) => spell.Type == Spell.SpellType.AE || spell.Type == Spell.SpellType.PBAE;

        private static bool TargetDamageTicks(Spell spell) => spell.SpellDurationInTicks > 0
            && (spell.Type == Spell.SpellType.StatusEffect || IsNativeAreaDamage(spell));

        internal static int NativeDirectHealing(Spell spell) => spell.Type == Spell.SpellType.Heal
            && spell.MyDamageType == GameData.DamageType.Physical ? Math.Max(0, spell.HP) : 0;

        private static IEnumerable<int> NativeHealingTicks(Spell spell)
        {
            if (spell.SpellDurationInTicks > 0 && spell.TargetHealing > 0 && spell.MyDamageType == GameData.DamageType.Physical)
                yield return spell.TargetHealing;
            var attached = AttachedEffect(spell);
            if (attached != null && attached.SpellDurationInTicks > 0 && attached.TargetHealing > 0
                && attached.MyDamageType == GameData.DamageType.Physical)
                yield return attached.TargetHealing;
        }

        private static (bool DirectDamage, bool DamageTicks, bool DirectHeal, bool HealTicks) MasteryEffects(
            Spell spell, bool keystone, int branch, int node)
        {
            if (DecodePaladin(spell?.Id, PaladinSpellPrefix, out var art))
                return (art is PaladinArt.VowOfSteel or PaladinArt.GuardiansResolve or PaladinArt.SealOfTheWellspring || IsPaladinAttack(art) && !PaladinTicks(art),
                    PaladinTicks(art), PaladinHeals(art) || art == PaladinArt.HallowedChalice, PaladinHealTicks(art));
            if (keystone)
            {
                var storm = KeystoneStormStyle(branch, node);
                var wound = KeystoneWoundStyle(branch, node);
                bool healTicks = KeystoneHealingStyle(branch, node) == HealingStyle.Spring || IsAncientTotem(branch, node)
                    || IsRebirthRescue(branch, node)
                    || KeystoneCompanionStyle(branch, node) == CompanionStyle.Bond;
                bool hit = wound == WoundStyle.Pact || ManaSupportStyle(branch, node) == ManaSupport.Lucid
                    || KeystoneControlStyle(branch, node) == ControlStyle.Prison
                    || storm is StormStyle.Sweep or StormStyle.Spear
                    || OffensiveTier(KeystoneTierStyle(branch, node)) || EndStars[branch, node - 18] == Ability.Summon;
                bool damageTicks = storm is StormStyle.Sweep or StormStyle.Spear or StormStyle.Venom
                    || IsLivingFortress(branch, node) || IsMountainHeart(branch, node)
                    || KeystoneFireStyle(branch, node) == FireStyle.Solar
                    || KeystoneImpactStyle(branch, node) == ImpactStyle.Phoenix
                    || wound == WoundStyle.Blight || wound == WoundStyle.Twin || wound == WoundStyle.Harvest;
                return (hit, damageTicks, !healTicks
                    && KeystoneUsesHealingExperience(branch, node), healTicks);
            }

            var attached = AttachedEffect(spell);
            bool damageOverTime = TargetDamageTicks(spell);
            bool timedEffect = attached?.SpellDurationInTicks > 0;
            return (IsNativeSummon(spell) || IsGlareOfSoluna(spell) || spell.Lifetap || spell.TargetDamage > 0 && spell.Type != Spell.SpellType.StatusEffect,
                spell.BleedDamagePercent > 0 || spell.TargetDamage > 0 && damageOverTime
                    || timedEffect && (attached.TargetDamage > 0 || attached.BleedDamagePercent > 0),
                NativeDirectHealing(spell) > 0,
                NativeHealingTicks(spell).Any());
        }

        internal static AtlasTextSection MasterySection(Spell spell, Stats player)
        {
            var game = active;
            if (spell == null || game?.GetLedger(player) == null) return null;
            string key = MasteryKey(spell);
            var (level, progress, next) = game.currentMastery?.Progress(key) ?? SpellMasteryBook.ProgressAt(0);
            var effects = new List<string>
            {
                level == SpellMasteryBook.MaxLevel ? $"Level {level} / 50 · Max level" : $"Level {level} / 50 · {progress:N0} / {next:N0} XP"
            };
            bool keystone = Decode(spell.Id, KeystonePrefix, out int branch, out int node);
            bool summon = IsMasterySummon(spell, keystone, branch, node);
            bool bond = key == PackBondMasteryKey;
            bool mountain = keystone && IsMountainHeart(branch, node);
            bool fortress = keystone && IsLivingFortress(branch, node);
            bool rescue = keystone && IsRebirthRescue(branch, node);
            bool spiritReturn = keystone && KeystoneHealingStyle(branch, node) == HealingStyle.Spirit;
            bool pact = key == BloodPactKey;
            bool defensive = !bond && (keystone ? IsDefensiveKeystone(branch, node) : IsDefensiveSpell(spell));
            if (LunarMadnessMasteryLine(spell, level) is string lunar)
            {
                effects.Add(lunar);
                effects.Add("Earn XP each time the debuff lands on an enemy. Each mastery level adds −1 armor; every 5 levels add −1 attack.");
            }
            effects.AddRange(MasteryBreakdownLabels(spell, MasteryBreakdown(spell, player)));
            effects.AddRange(SpellForms.Lines(key));
            if (summon)
            {
                var prefab = keystone ? SummonPrefab(node == 18) : spell.PetToSummon;
                effects.Add(UsesSummonMana(prefab?.GetComponent<NPC>())
                    ? "Pet stats cover max HP, armor, resistances, and max mana."
                    : "Pet stats cover max HP, armor, and resistances.");
            }
            if (key == SeedMasteryKey)
                effects.Add("A rescue earns mastery XP when it restores HP. Ordinary mastery levels add 2 flat HP to the rescue before modifiers.");
            if (next > 0)
            {
                var cadence = game.GetMasteryCadence(key, player);
                double budget = MasteryWindowBudget(player.Myself, cadence) / (double)SpellMasteryBook.ExperiencePrecision;
                effects.Add($"Up to {budget:0.##} mastery XP each {cadence.Seconds:0.##}s through successful effects.");
                if (cadence.Credits > 1) effects.Add($"Up to {cadence.Credits} hits, ticks, or pulses share that XP.");
            }
            if (key == CosmicBalanceMasteryKey)
                effects.Add("Each earned mastery level adds 1 flat mana per cast, split across the pulses.");
            if (defensive && GainsMasteryWard(key))
                effects.Add("Earn XP when a protected target takes an enemy hit. Each earned mastery level adds 5 HP of overshield.");
            if (HasFlatArmorEffect(spell, keystone, branch, node))
            {
                effects.Add(key == VeilMasteryKey
                    ? "Earn XP when a protected target takes an enemy hit. Each earned mastery level adds 1 base AC."
                    : "Every 10 mastery levels adds 10 AC per flat armor effect.");
                if (keystone && IsAncientShell(branch, node))
                    effects.Add("Earn XP when a protected target takes an enemy hit. Mastery does not change the ward HP.");
            }
            if (key == TotemMasteryKey) effects.Add("Effective pulses earn XP. Each earned mastery level adds 1 base HP per pulse.");
            if (bond) effects.Add("Each earned mastery level adds 1 HP per healing tick.");
            else if (mountain) effects.Add("Each earned mastery level adds 1 damage per reflection tick once +4 is unlocked.");
            else if (fortress) effects.Add("Each earned mastery level adds 1 base physical damage per shockwave tick.");
            else if (rescue) effects.Add("Each earned mastery level adds 1 HP to the flat healing total across all four pulses.");
            else if (pact) effects.Add("Each earned mastery level adds 3 base direct damage per enemy hit and 1 flat healing to the burst total.");
            else if (spiritReturn)
                effects.Add("Each earned mastery level adds 1 base HP to both the immediate and delayed heal.");
            return new AtlasTextSection("Spell XP", effects.ToArray());
        }

        private static bool IsMasterySummon(Spell spell, bool keystone, int branch, int node) =>
            keystone ? EndStars[branch, node - 18] == Ability.Summon : IsNativeSummon(spell);

        internal static (string[] Current, string[] Banked) MasteryBreakdown(Spell spell, Stats player)
        {
            var game = active;
            if (spell == null || game?.GetLedger(player) == null || game.currentMastery == null)
                return (Array.Empty<string>(), Array.Empty<string>());
            string key = MasteryKey(spell);
            if (IsPaladinSkillKey(key))
                return (new[] { $"+{MasteryBonus(game.currentMastery.RunPower(key), false, false):0.###} direct damage",
                        $"{Math.Min(5, game.MasteryLevel(key) / 10)}/5 mastery tiers unlocked" },
                    new[] { $"+{MasteryBonus(game.currentMastery.BankedPower(key), false, false):0.###} direct damage" });
            if (TryReaverMasteryKey(key, out var reaverArt))
                return (ReaverMasteryLines(reaverArt, game.currentMastery.RunPower(key)).ToArray(),
                    ReaverMasteryLines(reaverArt, game.currentMastery.BankedPower(key)).ToArray());
            bool keystone = Decode(spell.Id, KeystonePrefix, out int branch, out int node);
            bool summon = IsMasterySummon(spell, keystone, branch, node);
            bool utility = keystone ? IsUtilityKeystone(branch, node) : IsUtilitySpell(spell);
            bool rescue = keystone && IsRebirthRescue(branch, node);
            bool pact = key == BloodPactKey;
            bool spiritReturn = key == SpiritReturnMasteryKey;
            bool linear = key == PackBondMasteryKey || keystone && (IsMountainHeart(branch, node) || IsLivingFortress(branch, node))
                || rescue || pact || spiritReturn || key == TotemMasteryKey;
            var mastery = game.currentMastery;
            var (run, permanent) = linear ? game.LinearSpellMastery(key)
                : utility ? (mastery.UtilityRunPower(key), mastery.BankedUtilityPower(key))
                : (mastery.RunPower(key), mastery.BankedPower(key));
            var current = new List<string>();
            var banked = new List<string>();
            void Pair(float runAmount, float bankedAmount, string label)
            {
                current.Add($"+{runAmount:0.###}{label}");
                banked.Add($"+{bankedAmount:0.###}{label}");
            }
            if (pact)
            {
                Pair(run * PactDamagePerMastery, permanent * PactDamagePerMastery, " burst damage per target");
                Pair(run * PactHealPerMastery, permanent * PactHealPerMastery, " burst healing");
            }
            else if (rescue) Pair(run, permanent, " healing per rescue");
            else if (spiritReturn) Pair(run, permanent, " HP per heal");
            else if (key == TotemMasteryKey) Pair(run, permanent, " HP per pulse");
            else
            {
                var (hit, dots, heal, hots) = MasteryEffects(spell, keystone, branch, node);
                current.AddRange(MasteryGainLines(run, hit, dots, heal, hots, utility, summon));
                banked.AddRange(MasteryGainLines(permanent, hit, dots, heal, hots, utility, summon));
            }
            if (!keystone && RestoresMana(spell))
                Pair(MasteryBonus(run, true, false), MasteryBonus(permanent, true, false), " mana restored");
            if (summon)
            {
                var (runStats, bankedStats) = mastery.SummonStatBonuses(key);
                current.Add($"+{runStats:0.#}% pet stats");
                banked.Add($"+{bankedStats:0.#}% of original pet stats");
            }
            if (key == CosmicBalanceMasteryKey)
            {
                var (mana, bankedMana) = game.CosmicManaMastery();
                Pair(mana, bankedMana, " mana per cast");
            }
            if (GainsMasteryWard(key) && (keystone ? IsDefensiveKeystone(branch, node) : IsDefensiveSpell(spell)))
                Pair(mastery.DefensiveRunShield(key), mastery.DefensiveBankedShield(key), " HP overshield");
            if (HasFlatArmorEffect(spell, keystone, branch, node))
            {
                var (armor, bankedArmor) = game.FlatArmorMastery(key);
                Pair(armor, bankedArmor, " AC per armor effect");
            }
            if (!keystone && !linear && HasMasteryStatBuff(spell))
            {
                var (stat, bankedStat) = game.BuffStatMastery(key, utility);
                Pair(stat, bankedStat, "% buff stats");
            }
            return (current.ToArray(), banked.ToArray());
        }

        private static IEnumerable<string> MasteryBreakdownLabels(Spell spell, (string[] Current, string[] Banked) gains)
        {
            if (gains.Current.Length == 0 && !IsKeystoneSpell(spell) && !DecodePaladin(spell.Id, PaladinSpellPrefix, out _)
                && !DecodeReaver(spell.Id, out _))
                yield break;
            yield return "Current mastery · " + (gains.Current.Length == 0 ? "No bonus yet" : string.Join(" · ", gains.Current));
            yield return "Permanent rebirths · " + (gains.Banked.Length == 0 ? "No bonus banked" : string.Join(" · ", gains.Banked));
        }

        private static IEnumerable<string> MasteryGainLines(float power, bool directDamage, bool damageTicks,
            bool directHeal, bool healTicks, bool utility, bool summon)
        {
            if (directDamage) yield return $"+{MasteryBonus(power, false, false, summon):0.###} direct damage";
            if (damageTicks) yield return $"+{MasteryBonus(power, false, true):0.###} damage/tick";
            if (directHeal) yield return $"+{MasteryBonus(power, true, false):0.###} direct healing";
            if (healTicks) yield return $"+{MasteryBonus(power, true, true):0.###} healing/tick";
            if (utility) yield return $"−{UtilityMasteryPercent(power):0.###}% cast time and recovery";
        }

        private static IEnumerable<string> MasteryHoverLines(Spell spell, Stats player)
        {
            var game = active;
            if (spell == null || game?.GetLedger(player) == null) yield break;
            string key = MasteryKey(spell);
            var (level, progress, next) = game.currentMastery?.Progress(key) ?? SpellMasteryBook.ProgressAt(0);
            yield return next > 0 ? $"Spell Lv {level}/50 · {progress:N0}/{next:N0} XP" : $"Spell Lv {level}/50";
            if (LunarMadnessMasteryLine(spell, level) is string lunar) yield return lunar;
            if (IsNativePaladinSpell(spell) && game.NativeSpellRotationLine(spell) is string role) yield return role;
            if (WorldrootGameplay.IsDruid(player) && !spell.WornEffect && NativeDruidResource(spell) is { } resource)
                yield return game.ResourceUnlocked(resource)
                    ? $"Builds {ResourceName(resource)} on a successful cast · {NativeGeneratorInterval:0}s shared per resource"
                    : $"Builds {ResourceName(resource)} once unlocked in the Atlas";
            foreach (string line in MasteryBreakdownLabels(spell, MasteryBreakdown(spell, player))) yield return line;
            foreach (string line in SpellForms.Lines(key)) yield return line;
        }
    }
}
