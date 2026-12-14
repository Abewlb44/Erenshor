using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private const int SentinelWardPercent = 8;
        private const float SentinelWardDuration = 4f;
        private const float SentinelCoverRange = 6f;
        private const int SentinelCoverThreshold = 6;
        private (Character Pet, Character Enemy, float End) sentinelCover;

        private static int SentinelCoverCap(int rank) => rank >= 8 ? 5 : rank >= 5 ? 4 : 3;

        private bool SentinelCoverReady(Character owner)
        {
            var cover = sentinelCover;
            return cover.End > Time.time && cover.Pet != null && cover.Pet.Alive && cover.Pet.Master == owner
                && CurrentCompanion(cover.Pet, owner) && GroveState(cover.Pet)?.Guardian == true
                && cover.Enemy != null && cover.Enemy.Alive && Near(owner, cover.Pet, SentinelCoverRange)
                && barriers.TryGetValue(cover.Pet, out var ward) && ward.Expires > Time.time && ward.Amount >= 2;
        }

        private int SpendSentinelCover(Stats player, Character enemy, int damage)
        {
            var owner = player.Myself;
            if (enemy != sentinelCover.Enemy || owner.Invulnerable || damage < Pct(player.CurrentMaxHP, SentinelCoverThreshold)
                || !SentinelCoverReady(owner)) return damage;
            var pet = sentinelCover.Pet;
            var ward = barriers[pet];
            int absorbed = Mathf.Min(damage, Mathf.Min(ward.Amount / 2, Pct(player.CurrentMaxHP, SentinelCoverCap(GroveState(pet).Rank))));
            ward.Amount -= absorbed;
            barriers[pet] = ward;
            sentinelCover = default;
            var tint = KeystoneVisuals.ColorFor("Bark");
            KeystoneVisuals.Bolt(Elevated(pet), Elevated(owner), tint, .09f);
            KeystoneVisuals.Ring(owner.transform.position, 1.1f, tint);
            if (absorbed > 0) ReportSpellResult("Briarward Sentinel", $"intercepts {absorbed} damage for {player.MyName}.");
            return damage - absorbed;
        }
    }
}
