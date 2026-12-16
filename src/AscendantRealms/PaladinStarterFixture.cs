#if PALADIN_FIXTURE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private IEnumerable<object> VerifyPaladinStarterStars(Stats player, Character preferred = null)
        {
            File.WriteAllText(PaladinFixtureOutput, "START Paladin starter stars" + Environment.NewLine);
            var previous = GetLedger(player);
            var previousMastery = currentMastery;
            int level = player.Level;
            string scratch = PaladinFixtureOutput + ".starter-stars";
            var owner = player.Myself;
            Vector3 home = owner.transform.position;
            var inventory = GameData.PlayerInv;
            var primary = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Primary);
            var secondary = inventory.EquipmentSlots.First(slot => EquipmentSlotType(slot) == Item.SlotType.Secondary);
            var savedGear = new[] { primary, secondary }.Select(slot => (slot, slot.MyItem, slot.Quantity)).ToArray();
            int mana = player.CurrentMana;
            var target = preferred ?? UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                .FirstOrDefault(candidate => candidate != null && candidate.IsAliveForFixture(owner)
                    && candidate.MyStats.CurrentHP > 250 && Visible(candidate)
                    && Vector3.Distance(candidate.transform.position, owner.transform.position) < 70f);
            if (target == null)
                target = UnityEngine.Object.FindObjectsOfType<NPC>().Select(AsCharacter)
                    .Where(candidate => candidate != null && candidate.IsAliveForFixture(owner) && candidate.MyStats.CurrentHP > 250)
                    .OrderBy(candidate => (candidate.transform.position - home).sqrMagnitude)
                    .FirstOrDefault(candidate => PositionForManaTest(owner, candidate));
            RequirePaladinTest(target != null, "Loaded testpaladin and a native hostile target in ErenTest");
            int enemyHp = target.MyStats.CurrentHP;
            var oldAggro = target.MyNPC.CurrentAggroTarget;
            var originalAtlas = UsePaladinFixtureAtlas(scratch + ".atlas");
            try
            {
                ledger = new FusionLedger(scratch);
                currentMastery = new SpellMasteryBook(scratch + ".mastery");
                player.Level = 2;
                RequirePaladinTest(UnlockPaladinStar(PaladinArt.Rampart) && OwnPaladinStar(PaladinArt.Rampart)
                    && PaladinPointsAvailable() == 1 && !UnlockPaladinStar(PaladinArt.Rampart)
                    && !UnlockPaladinArt(PaladinArt.Rampart), "One point unlocks one starter without allowing a duplicate purchase or premature keystone");
                player.Level = 6;
                RequirePaladinTest(PaladinArtPointsRequired(PaladinArt.Rampart) == 9 && UnlockPaladinArt(PaladinArt.Rampart)
                    && OwnPaladinArt(PaladinArt.Rampart) && PaladinPointsAvailable() == 0,
                    "Bash and Brace credit reduced Last Rampart's remaining cost to nine points");
                ledger = new FusionLedger(scratch);
                RequirePaladinTest(OwnPaladinArt(PaladinArt.Rampart), "Starter and keystone spend survived reloading the progression file");
                player.Level = 21;
                foreach (var art in PaladinPrototypeArts.Skip(1))
                    RequirePaladinTest(UnlockPaladinStar(art) && PaladinArtPointsRequired(art) == 9, $"Allocated {PaladinStarName(art)}");
                RequirePaladinTest(UnlockPaladinArt(PaladinArt.Syzygy) && PaladinPointsAvailable() == 18,
                    "Starter and keystone costs share one point budget across the four branches");
                player.Level = level;

                var usable = Resources.FindObjectsOfTypeAll<Item>().Where(item => item && item.ItemLevel <= player.Level
                    && (item.Classes == null || item.Classes.Count == 0 || item.Classes.Contains(player.CharacterClass))).ToArray();
                var shield = usable.First(item => item.Shield && item.RequiredSlot == Item.SlotType.Secondary);
                var sword = usable.First(item => item.ThisWeaponType == Item.WeaponType.TwoHandMelee && item.WeaponDmg > 0);
                var bash = Resources.FindObjectsOfTypeAll<Skill>().First(skill => skill.SkillName == "Shield Bash");
                var smite = Resources.FindObjectsOfTypeAll<Skill>().First(IsCelestialSmite);
                secondary.MyItem = shield;
                secondary.Quantity = 1;
                inventory.UpdatePlayerInventory();
                target.MyStats.CurrentHP = enemyHp - 100;
                AfterPaladinSkill(bash, target, true, new PaladinSkillState(enemyHp, null, false));
                RequirePaladinTest(barriers.TryGetValue(owner, out var ward) && ward.Amount == StrengthenBuff(Math.Min(Pct(player.CurrentMaxHP, 3), 50)),
                    $"A landed Shield Bash granted a capped {ward.Amount} HP ward");
                AfterPaladinSkill(bash, target, true, new PaladinSkillState(enemyHp, null, false));
                RequirePaladinTest(barriers[owner].Expires == ward.Expires && !PaladinStarReady(PaladinArt.Rampart), "Repeat Bash respected its 12-second cooldown");

                primary.MyItem = sword;
                primary.Quantity = 1;
                secondary.MyItem = inventory.Empty;
                inventory.UpdatePlayerInventory();
                target.MyNPC.CurrentAggroTarget = owner;
                int before = target.MyStats.CurrentHP;
                for (int attempt = 0; attempt < 8 && target.MyStats.CurrentHP == before; attempt++)
                    AfterPaladinSkill(smite, target, true, new PaladinSkillState(before + 1600, null, false));
                RequirePaladinTest(target.MyStats.CurrentHP < before && !PaladinStarReady(PaladinArt.Verdict),
                    $"A two-handed Celestial Smite landed a separate {before - target.MyStats.CurrentHP} Magic damage follow-up");
                int after = target.MyStats.CurrentHP;
                AfterPaladinSkill(smite, target, true, new PaladinSkillState(after + 1600, null, false));
                RequirePaladinTest(target.MyStats.CurrentHP == after, "Repeat Smite respected its 8-second cooldown");

                var moon = Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell.SpellName == "Moon Bolt");
                var moonFrame = new ResolveFrame(null, moon, owner, target.MyStats) { IsPlayerCast = true, UsesMana = true };
                player.CurrentMana = player.GetCurrentMaxMana() / 2;
                before = player.CurrentMana;
                ObservePaladinNativeHit(moonFrame, target, 1000);
                RequirePaladinTest(player.CurrentMana - before == Math.Min(Pct(player.GetCurrentMaxMana(), 1), 40)
                    && paladinMarks.TryGetValue(target, out var mark) && mark.Lunar && mark.Until - Time.time >= 10.9f,
                    "Moon Bolt restored capped mana and extended Syzygy's Base mark from 8 to 11 seconds");

                var heal = Resources.FindObjectsOfTypeAll<Spell>().First(spell => spell.SpellName == "Minor Healing");
                var healFrame = new ResolveFrame(null, heal, owner, player) { IsPlayerCast = true, UsesMana = true };
                ObservePaladinStarterHeal(healFrame, owner, 0);
                RequirePaladinTest(!paladinGraceReady.ContainsKey(owner), "Overhealing did not trigger Sheltering Grace");
                ObservePaladinStarterHeal(healFrame, owner, 25);
                RequirePaladinTest(rankResists.TryGetValue(player, out var resist)
                    && resist.Magic == StrengthenBuff(4) && resist.Elemental == resist.Magic && resist.Poison == resist.Magic,
                    "Effective Minor Healing granted all three Sheltering Grace resistances");
                ObservePaladinStarterHeal(healFrame, owner, 25);
                RequirePaladinTest(rankResists[player].End == resist.End, "Sheltering Grace did not refresh inside its per-recipient cooldown");
                PaladinLog("COMPLETE");
            }
            finally
            {
                ledger = previous;
                PaladinFixtureAtlasStore.SetValue(worldroot, originalAtlas);
                currentMastery = previousMastery;
                player.Level = level;
                foreach (var (slot, item, amount) in savedGear) { slot.MyItem = item; slot.Quantity = amount; }
                inventory.UpdatePlayerInventory();
                player.CalcStats();
                player.CurrentMana = mana;
                owner.transform.position = home;
                if (target != null && target.Alive)
                {
                    target.MyStats.CurrentHP = enemyHp;
                    target.MyNPC.CurrentAggroTarget = oldAggro;
                }
                rankResists.Remove(player);
                barriers.Remove(owner);
                ResetPaladinRuntime();
                File.Delete(scratch);
                File.Delete(scratch + ".lock");
                File.Delete(scratch + ".atlas");
                File.Delete(scratch + ".atlas.lock");
            }
            yield break;
        }
    }
}
#endif
