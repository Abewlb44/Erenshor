using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private Character bonusSummon;
        private Character bonusSummonOwner;
        private int bonusOwnerScene;

        private Character ActiveBonusSummon(Character owner)
        {
            if (owner == null || !owner.Alive || owner != bonusSummonOwner || bonusSummon == null
                || !bonusSummon.Alive || !bonusSummon.gameObject.activeInHierarchy || bonusSummon.Master != owner
                || bonusOwnerScene != owner.gameObject.scene.handle) return null;
            return bonusSummon;
        }

        private bool CanAddBonusSummon(Character owner) => owner == GameData.PlayerStats?.Myself
            && worldroot.CurrentAtlas?.BonusSummonUnlocked == true && ActiveBonusSummon(owner) == null
            && ActiveCompanion(owner)?.MyNPC.SummonedByPlayer == true;

        private void SetBonusSummon(Character owner, Character pet)
        {
            bonusSummonOwner = owner;
            bonusSummon = pet;
            bonusOwnerScene = owner.gameObject.scene.handle;
        }

        private void ClearBonusSummon(bool dismiss)
        {
            var pet = bonusSummon;
            bonusSummon = bonusSummonOwner = null;
            if (pet == null || !dismiss) return;
            pet.Master = null;
            pet.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(pet.gameObject);
        }

        private void UpdateBonusSummon(Stats player)
        {
            if (ReferenceEquals(bonusSummonOwner, null)) return;
            var owner = player?.Myself;
            if (worldroot.CurrentAtlas?.BonusSummonUnlocked != true || ActiveBonusSummon(owner) == null)
            {
                ClearBonusSummon(dismiss: true);
                return;
            }
            if (ActiveCompanion(owner) == null)
            {
                owner.MyCharmedNPC = bonusSummon.MyNPC;
                ClearBonusSummon(dismiss: false);
            }
        }

        private Character SelectedCompanion(Character owner, Character selected) =>
            CurrentCompanion(selected, owner) ? selected : ActiveCompanion(owner) ?? ActiveBonusSummon(owner);

        private void AssignBonusSummonTarget(Character owner, Character enemy)
        {
            var pet = ActiveBonusSummon(owner);
            if (pet == null || pet.MyNPC.CurrentAggroTarget != null || !CanOpenAgainst(enemy, owner)
                || !Near(pet, enemy, 20f)) return;
            pet.MyNPC.AggroOn(enemy);
        }

        internal bool CanSwapSummons => ActiveBonusSummon(GameData.PlayerStats?.Myself) != null
            && ActiveCompanion(GameData.PlayerStats?.Myself) != null;

        internal void SwapSummons()
        {
            if (!CanSwapSummons) return;
            var owner = GameData.PlayerStats.Myself;
            var primary = ActiveCompanion(owner);
            owner.MyCharmedNPC = bonusSummon.MyNPC;
            SetBonusSummon(owner, primary);
        }
    }
}
