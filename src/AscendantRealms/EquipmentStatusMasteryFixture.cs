#if KRAKENGARD_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        internal static IEnumerable<object> VerifyEquipmentStatusMastery(Stats player, NPC[] enemies, Action<string> log)
        {
            var game = active ?? throw new InvalidOperationException("Fusion is unavailable.");
            game.GetLedger(player);
            var caster = player.Myself;
            var target = enemies.First(npc => npc && npc.enabled && npc.NPCName == "Molorai Militia Warrior"
                && npc.GetComponent<Character>().Alive).GetComponent<Character>();
            var originals = (game.currentMastery, caster.Invulnerable, target.Invulnerable, target.MyNPC.enabled, caster.transform.position);
            var inventory = player.MyInv;
            var slot = inventory.StoredSlots.First(icon => icon && !icon.DisplayOnly);
            var item = (slot.MyItem, slot.Quantity);
            var book = new SpellMasteryBook(Path.Combine(Directory.GetParent(Application.dataPath).FullName,
                "equipment-status-fixture-" + Guid.NewGuid().ToString("N")));
            var use = AccessTools.DeclaredMethod(typeof(ItemIcon), "UseConsumable");
            var resolve = AccessTools.DeclaredMethod(typeof(SpellVessel), "ResolveSpell");
            var vesselSpell = AccessTools.Field(typeof(SpellVessel), "spell");
            var startProc = AccessTools.DeclaredMethod(typeof(CastSpell), "StartSpellFromProc",
                new[] { typeof(Spell), typeof(Stats), typeof(float), typeof(bool), typeof(float) });

            void Check(bool success, string detail)
            {
                if (!success) throw new InvalidOperationException(detail);
                log("PASS " + detail);
            }

            void Clear(Stats recipient, Spell spell)
            {
                for (int i = recipient.StatusEffects.Length - 1; i >= 0; i--)
                    if (MatchesCastStatus(recipient.StatusEffects[i]?.Effect, spell))
                        recipient.RemoveStatusEffect(i);
                game.recalculateStatusEffects(recipient);
            }

            StatusEffect Applied(Stats recipient, Spell spell) => recipient.StatusEffects.FirstOrDefault(status =>
                status?.Duration > 0 && MatchesCastStatus(status.Effect, spell));

            void Finish(SpellVessel vessel)
            {
                try { resolve.Invoke(vessel, null); }
                finally
                {
                    caster.MySpells.InterruptCast();
                    if (vessel) UnityEngine.Object.DestroyImmediate(vessel.gameObject);
                }
            }

            void Click(Item source, Character selected, int rank = 0)
            {
                slot.MyItem = source;
                slot.Quantity = EquipmentFusion.StandardQuality(rank);
                GameData.PlayerControl.CurrentTarget = selected;
                use.Invoke(slot, null);
                var vessel = CurrentItemVessel.GetValue(caster.MySpells) as SpellVessel;
                Check(vessel && ReferenceEquals(vesselSpell.GetValue(vessel), source.ItemEffectOnClick)
                    && game.itemClickVessels.TryGetValue(vessel, out var fromItem) && fromItem.Source.Rank == rank,
                    $"{source.ItemEffectOnClick.SpellName} started through native item use at equipment rank {rank}.");
                Finish(vessel);
            }

            int StatusStat(Stats recipient, string field) => (int)AccessTools.Field(typeof(Stats), field).GetValue(recipient);
            var dismay = GameData.ItemDB.ItemDB.First(source => source?.ItemEffectOnClick?.SpellName == "Sivakaya's Dismay");
            var drink = GameData.ItemDB.ItemDB.First(source => source?.ItemEffectOnClick?.SpellName == "Hydrated");
            var rally = DungeonLoot.BossEffectSamples(1).SelectMany(ItemProcSpells)
                .First(spell => spell.SpellName == "Wyland's Lantern Rally");
            try
            {
                game.currentMastery = book;
                game.masteryCreditWindows.Clear();
                caster.Invulnerable = true;
                target.Invulnerable = false;
                target.MyNPC.enabled = false;
                for (int heading = 0; heading < 360; heading += 45)
                {
                    Vector3 close = target.transform.position + Quaternion.Euler(0, heading, 0) * Vector3.forward * 3f;
                    if (!NavMesh.SamplePosition(close, out var point, 2f, NavMesh.AllAreas)) continue;
                    caster.transform.position = point.position + Vector3.up * .15f;
                    Physics.SyncTransforms();
                    if (Visible(target) && Near(caster, target, 5f)) break;
                }
                int baselineArmor = StatusStat(target.MyStats, "seAC");
                int baselineResistance = StatusStat(target.MyStats, "seMR");
                string dismayKey = MasteryKey(dismay.ItemEffectOnClick);
                var dismayStart = book.Progress(dismayKey);
                for (int attempt = 0; attempt < 8 && Applied(target.MyStats, dismay.ItemEffectOnClick) == null; attempt++)
                {
                    Click(dismay, target);
                    yield return null;
                }
                int debuff = StatusStat(target.MyStats, "seAC") - baselineArmor;
                int resistance = StatusStat(target.MyStats, "seMR") - baselineResistance;
                var untrained = Applied(target.MyStats, dismay.ItemEffectOnClick);
                Check(untrained != null && book.Progress(dismayKey) != dismayStart && untrained.Effect.AC == -100
                    && untrained.Effect.MR == -12 && debuff <= -100 && resistance <= -12,
                    $"Dismay applied {debuff} AC / {resistance} magic resist and gained XP from the item cast.");
                Clear(target.MyStats, dismay.ItemEffectOnClick);
                book.AwardPrecise(dismayKey, int.MaxValue);
                for (int attempt = 0; attempt < 8 && Applied(target.MyStats, dismay.ItemEffectOnClick) == null; attempt++)
                {
                    Click(dismay, target, 2);
                    yield return null;
                }
                int trainedArmor = StatusStat(target.MyStats, "seAC") - baselineArmor;
                int trainedResist = StatusStat(target.MyStats, "seMR") - baselineResistance;
                string dismayText = EquipmentUseValues(dismay.ItemEffectOnClick, player, 2);
                Check(trainedArmor < debuff && trainedResist < resistance
                    && dismayText.Contains($"{trainedArmor} AC") && dismayText.Contains($"{trainedResist} magic resist"),
                    $"Dismay mastery and fusion applied {trainedArmor} AC / {trainedResist} magic resist and matched the tooltip.");

                int attack = StatusStat(player, "seAtkMod");
                string rallyKey = MasteryKey(rally);
                book.AwardPrecise(rallyKey, book.ExperienceToNextLevel(rallyKey, 0));
                Check((bool)startProc.Invoke(caster.MySpells, new object[] { rally, target.MyStats, 1f, false, 1f }), "Rally proc started.");
                var rallyVessel = UnityEngine.Object.FindObjectsOfType<SpellVessel>().First(vessel => ReferenceEquals(vesselSpell.GetValue(vessel), rally));
                Finish(rallyVessel);
                int rallyAttack = StatusStat(player, "seAtkMod") - attack;
                Check(rallyAttack >= 2 && ItemProcValues(rally, player, 0).Any(line => line.Contains($"+{rallyAttack} attack")),
                    $"Rally mastery {game.MasteryLevel(rallyKey)} gave +{rallyAttack} actual attack bonus and matched the tooltip.");

                string hydrationKey = MasteryKey(drink.ItemEffectOnClick);
                var dry = book.Progress(hydrationKey);
                Clear(player, drink.ItemEffectOnClick);
                caster.Invulnerable = false;
                Click(drink, caster);
                caster.Invulnerable = true;
                var hydrated = Applied(player, drink.ItemEffectOnClick);
                log($"HYDRATION {drink.ItemName} casts {drink.ItemEffectOnClick.Id} ({drink.ItemEffectOnClick.Type}) with attached {drink.ItemEffectOnClick.StatusEffectToApply?.Id}; "
                    + $"XP {dry} to {book.Progress(hydrationKey)}; active "
                    + string.Join(", ", player.StatusEffects.Where(effect => effect?.Effect != null && effect.Duration > 0)
                        .Select(effect => $"{effect.Effect.SpellName} [{effect.Effect.Id}, {effect.Duration}]")));
                Check(hydrated != null && book.Progress(hydrationKey) == dry,
                    "Hydrated activated without awarding XP for clicking the drink.");
                yield return new WaitForSeconds(PassiveItemInterval + .25f);
                Check(book.Progress(hydrationKey) != dry, "Hydrated earned passive mastery XP while the buff was active.");
                book.AwardPrecise(hydrationKey, book.ExperienceToNextLevel(hydrationKey, 9));
                int hydratedStrength = EquipmentStatusStat(drink.ItemEffectOnClick, player, 0, 5);
                game.recalculateStatusEffects(player);
                Check(hydratedStrength > 5 && StatusStat(player, "seStr") >= hydratedStrength
                    && EquipmentUseValues(drink.ItemEffectOnClick, player, 0).Contains($"+{hydratedStrength} Str"),
                    $"Hydrated gained trained Strength and previewed +{hydratedStrength} Str.");
                Clear(player, drink.ItemEffectOnClick);
                var expired = book.Progress(hydrationKey);
                yield return new WaitForSeconds(PassiveItemInterval + .25f);
                Check(book.Progress(hydrationKey) == expired, "Removing Hydrated stopped passive XP.");
            }
            finally
            {
                Clear(player, rally);
                Clear(player, drink.ItemEffectOnClick);
                Clear(target.MyStats, dismay.ItemEffectOnClick);
                (slot.MyItem, slot.Quantity) = item;
                (game.currentMastery, caster.Invulnerable, target.Invulnerable, target.MyNPC.enabled, caster.transform.position) = originals;
                game.masteryCreditWindows.Clear();
            }
        }
    }
}
#endif
