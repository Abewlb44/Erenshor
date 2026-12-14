using System;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private (int Current, float Permanent) FlatArmorMastery(string key) => key == null || currentMastery == null
            ? (0, 0f) : (currentMastery.ArmorRunBonus(key), currentMastery.ArmorBankedBonus(key));

        private int FlatArmorWithMastery(int amount, string key)
        {
            var (current, permanent) = FlatArmorMastery(key);
            return (int)Math.Min(int.MaxValue, Math.Round((double)amount + current + permanent, MidpointRounding.AwayFromZero));
        }

        private static int ArmorBuffPreview(int amount, string key) =>
            StrengthenBuff(active?.FlatArmorWithMastery(amount, key) ?? amount);

        private static int ArmorBuffPreview(int amount, Spell spell) =>
            ArmorBuffPreview(amount, spell == null ? null : MasteryKey(spell));

        private static bool HasFlatArmorEffect(Spell spell, bool keystone, int branch, int node) => keystone
            ? IsVeil(branch, node) || IsAncientTotem(branch, node) || IsAncientShell(branch, node) || (branch, node) == (18, 18)
                || KeystoneHealingStyle(branch, node) == HealingStyle.Rebirth
            : HasPaladinFlatArmor(spell) || spell.AC > 0 || AttachedEffect(spell)?.AC > 0
                || (IsNativeSummon(spell) ? RankSummonRole(spell, false) == SummonRole.Guardian
                    : GetTierStyle(spell, SpellConstellations.For(spell)) == TierStyle.Ward);

        internal static int NativeFlatArmorMastery(StatusEffect status, Stats recipient, bool equippedAura)
        {
            var game = active;
            var player = GameData.PlayerStats;
            if (game?.ledger == null || !FusionTestSession.IsActive(player) || recipient == null || status?.Effect == null) return 0;
            bool aura = player == recipient && equippedAura;
            if (!aura && (status.Duration <= 0f || status.Owner != player.Myself
                || !WorldrootGameplay.IsTimedStatBuff(status.Effect) || !Friendly(recipient.Myself, player.Myself))) return 0;
            var source = game.resolver?.Caster == player.Myself && (game.resolver.Spell == status.Effect
                || AttachedEffect(game.resolver.Spell) == status.Effect) ? game.resolver.Spell
                : game.periodicCastSources.TryGetValue(status, out var original) ? original
                : SpellConstellations.ForEffect(status.Effect, game.ledger);
            return game.FlatArmorWithMastery(0, MasteryKey(source ?? status.Effect));
        }
    }
}
