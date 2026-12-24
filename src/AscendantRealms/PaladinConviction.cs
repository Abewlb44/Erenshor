using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AscendantRealms
{
    // The Sun and Moon orbs: how many the Paladin holds and how they are gained. PaladinRotation decides who builds and who spends.
    internal sealed partial class FusionGameplay
    {
        internal const int MaxConviction = 5;
        private const float ConvictionLifetime = 30f;
        private enum CelestialMark { None, Sun, Moon }
        private (Character Owner, int Scene, int Sun, int Moon, float Expires) conviction;

        private bool CurrentConvictionOwner(Character owner) => conviction.Owner == owner && owner != null
            && owner.Alive && conviction.Scene == SceneManager.GetActiveScene().handle;

        internal (int Sun, int Moon) ConvictionOrbs => CurrentConvictionOwner(GameData.PlayerStats?.Myself) && conviction.Expires > Time.time
            ? (conviction.Sun, conviction.Moon) : (0, 0);

        internal int ConvictionStacks => ConvictionOrbs.Sun + ConvictionOrbs.Moon;

        // Without a colour, each orb takes the one you hold fewer of. Sun and Moon each cap at MaxConviction.
        private void GainConviction(Character owner, bool inCombat, CelestialMark aspect = CelestialMark.None, int gained = 1)
        {
            if (!inCombat || gained <= 0 || owner != GameData.PlayerStats?.Myself || owner == null || !owner.Alive
                || GameData.Zoning || !PaladinPrototypeActive) return;
            var (sun, moon) = ConvictionOrbs;
            bool ready = EclipseWith(sun, moon);
            var (hadSun, hadMoon) = (sun, moon);
            for (int i = 0; i < gained; i++)
                if (aspect == CelestialMark.Moon || aspect == CelestialMark.None && moon < sun) moon = Math.Min(MaxConviction, moon + 1);
                else sun = Math.Min(MaxConviction, sun + 1);
            conviction = (owner, SceneManager.GetActiveScene().handle, sun, moon, Time.time + ConvictionLifetime);
            BossBoons.OrbsGained(sun - hadSun, moon - hadMoon);
            if (ready || !EclipseWith(sun, moon)) return;
            KeystoneVisuals.EclipseReady(owner.transform);
            ReportSpellResult("Eclipse", "is ready: your next Finisher costs no mana and adds a Holy burst.");
        }
    }
}
