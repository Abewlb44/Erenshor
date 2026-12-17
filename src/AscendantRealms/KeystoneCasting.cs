using System;
using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class FusionGameplay
    {
        private readonly struct KeystoneCast
        {
            internal readonly int Branch, Node, Rank, Mana, Scene;
            internal readonly Stats Player;
            internal readonly Character Target;
            internal readonly Vector3 Position;
            internal readonly float Start, End;
            internal readonly GameObject Visual;
            internal readonly bool ConvergenceCombo;

            internal KeystoneCast(Stats player, int branch, int node, int rank, int mana, Character target, float seconds,
                bool convergenceCombo)
            {
                Player = player;
                Branch = branch;
                Node = node;
                Rank = rank;
                Mana = mana;
                Target = target;
                Scene = player.gameObject.scene.handle;
                Position = player.transform.position;
                Start = Time.time;
                End = Start + seconds;
                ConvergenceCombo = convergenceCombo;
                Visual = KeystoneVisuals.NamedCharge(branch, node, Position, player.transform.forward, seconds);
                if (Visual)
                    KeystoneSpellEffects.Charge(KeystoneSpellEffects.DruidFamily(branch, node), player.Myself.transform, seconds, Visual.transform);
            }
        }

        private KeystoneCast? pendingKeystoneCast;

        private void ClearPendingKeystoneCast()
        {
            if (pendingKeystoneCast?.Visual != null)
                UnityEngine.Object.Destroy(pendingKeystoneCast.Value.Visual);
            pendingKeystoneCast = null;
        }

        internal static int EffectiveKeystoneMana(int branch, int node, int rank, int level, Stats player)
        {
            if (IsRebirthRescue(branch, node)) return 0;
            var (baseIncrease, rankTenMana) = KeystoneManaProfile(branch, node);
            return WorldrootGameplay.KeystoneMana(Scale(KeystoneBaseMana(branch, node, level), baseIncrease), rank, rankTenMana, level, player);
        }

        private static (int BaseIncrease, int RankTenMana) KeystoneManaProfile(int branch, int node)
        {
            var role = EndStars[branch, node - 18];
            var control = KeystoneControlStyle(branch, node);
            if (KeystoneImpactStyle(branch, node) != ImpactStyle.None
                || control is ControlStyle.Bramble or ControlStyle.Canopy || IsLivingFortress(branch, node))
                return (319, 2500);
            var manaSupport = ManaSupportStyle(branch, node);
            if (manaSupport == ManaSupport.Lucid) return (219, 1400);
            if (manaSupport != ManaSupport.None) return (113, 850);
            if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact || IsMountainHeart(branch, node)) return (148, 1850);
            if (RequiresEnemy(role)) return (236, control == ControlStyle.Prison ? 1700 : 2100);
            if (role == Ability.Summon) return (183, 2300);
            if (role == Ability.Companion && KeystoneCompanionStyle(branch, node) != CompanionStyle.Bond) return (206, 1950);
            if (KeystoneHealingStyle(branch, node) != HealingStyle.None || IsAncientTotem(branch, node) || IsSeedRescue(branch, node))
                return (124, 1900);
            if (IsAncientShell(branch, node) || IsVeil(branch, node)) return (124, 1700);
            return (124, 1250);
        }

        private static int KeystoneBaseMana(int branch, int node, int level)
        {
            var role = EndStars[branch, node - 18];
            if (IsVeil(branch, node) || IsStarlightArrow(branch, node)) return 9 + level;
            if (KeystoneFireStyle(branch, node) == FireStyle.Crown)
                return 10 + level;
            if (KeystoneWoundStyle(branch, node) == WoundStyle.Pact)
                return 8 + level;
            var companion = KeystoneCompanionStyle(branch, node);
            if (companion == CompanionStyle.Alpha || companion == CompanionStyle.Bond || companion == CompanionStyle.Avatar)
                return 10 + level;
            switch (ManaSupportStyle(branch, node))
            {
                case ManaSupport.Lunar: return 8 + level * 2 / 5;
                case ManaSupport.Lucid: return 6 + level / 3;
                case ManaSupport.Cosmic: return 10 + level / 2;
                default: return role == Ability.Ward || role == Ability.Shelter ? 9 + level * 3 / 2 : 12 + level * 2;
            }
        }

        internal static float KeystoneBaseCastTime(int branch, int node)
        {
            if (IsRebirthRescue(branch, node) || ManaSupportStyle(branch, node) == ManaSupport.Lucid) return 0f;
            if (KeystoneImpactStyle(branch, node) == ImpactStyle.Dominion) return 1.65f;
            switch (KeystoneTechniques[branch, node - 18])
            {
                case Technique.Guardian:
                case Technique.SpiritMage: return 1.65f;
                case Technique.Arc:
                case Technique.Spear: return .85f;
                case Technique.Comet:
                case Technique.Cloud:
                case Technique.Hail: return 1.25f;
                case Technique.Volley:
                case Technique.Bramble:
                case Technique.Geyser: return 1f;
                case Technique.Arrow: return .55f;
                case Technique.Briars:
                case Technique.Ash:
                case Technique.Spores: return .90f;
                case Technique.Moonwell:
                case Technique.Cosmic:
                case Technique.Grove: return 1.05f;
                case Technique.Quake: return .65f;
                default: return 0f;
            }
        }

        private static float EffectiveKeystoneCastTime(int branch, int node, int rank, Stats player)
        {
            float time = KeystoneBaseCastTime(branch, node);
            if (EndStars[branch, node - 18] == Ability.Summon) rank = 0;
            float adjusted = time;
            if (RequiresEnemy(EndStars[branch, node - 18]) && active != null)
                adjusted = active.LucidCastTime(time, adjusted, player.Myself, 1f);
            adjusted -= time * (WorldrootGameplay.CastSpeedReduction(player) + RankCastPerk(rank)
                + UtilityKeystoneTiming(player, branch, node)) / 100f;
            return WorldrootGameplay.ApplyTimingCurve(time, adjusted, AtlasStat.CastSpeed, player);
        }

        internal static float KeystoneTargetRange(int branch, int node, Stats player)
        {
            // Vanilla Druid attacks, roots and buffs use 30m. Direct heals use 60m.
            if (IsRebirthRescue(branch, node) || EndStars[branch, node - 18] == Ability.Summon) return 0f;
            bool healing = KeystoneHealingStyle(branch, node) != HealingStyle.None
                || EndStars[branch, node - 18] == Ability.Recovery || IsSeedRescue(branch, node);
            return EnchantRange(healing ? 60f : 30f, player);
        }

        private static float KeystoneEffectReach(Character caster)
        {
            if (active?.keystoneRankSource is ValueTuple<int, int, int> origin)
                return KeystoneTargetRange(origin.Item1, origin.Item2, caster.MyStats);
            return EnchantRange(30f, caster.MyStats);
        }

        private bool TryGetKeystoneTargets(Stats player, int branch, int node, Character selected,
            out Character hostile, out Character ally, out Character pet)
        {
            var role = EndStars[branch, node - 18];
            float range = KeystoneTargetRange(branch, node, player);
            hostile = CanOpenAgainst(selected, player.Myself) && Near(player.Myself, selected, range) && Visible(selected) ? selected : null;
            ally = Friendly(selected, player.Myself) && Near(player.Myself, selected, range) ? selected : player.Myself;
            pet = SelectedCompanion(player.Myself, selected);
            var technique = KeystoneTechniques[branch, node - 18];
            if (IsSummon(technique))
            {
                string failure = CheckSummon(player, technique);
                if (failure != null) { Status = failure; return false; }
            }
            if (RequiresEnemy(role) && hostile == null)
            { Status = $"Select an enemy within {range:0.#}m and in line of sight."; return false; }
            var companion = KeystoneCompanionStyle(branch, node);
            if (companion != CompanionStyle.None)
            {
                string failure = CheckCompanionCast(companion, player.Myself, pet, hostile, AbilityRank(branch, node));
                if (failure != null) { Status = failure; return false; }
            }
            return true;
        }

        private static bool CanCastKeystone(Stats player) => player != null && player.Myself != null && player.Myself.Alive
            && !player.Stunned && player.Myself.MySpells != null
            && (CastingSpellField?.GetValue(player.Myself.MySpells) as Spell) == null;

        private void UpdateKeystoneCast(Stats player)
        {
            if (!pendingKeystoneCast.HasValue) return;
            var cast = pendingKeystoneCast.Value;
            if (player != cast.Player || !CanCastKeystone(player) || player.gameObject.scene.handle != cast.Scene
                || CastMoved(player, cast.Position) || !OwnAbility(cast.Branch, cast.Node))
            {
                ClearPendingKeystoneCast();
                if (player == cast.Player) ShowCastFailure(GrandAtlas.Name(cast.Branch, cast.Node) + " was interrupted.");
                return;
            }
            if (Time.time < cast.End) return;
            ClearPendingKeystoneCast();
            if (!TryGetKeystoneTargets(player, cast.Branch, cast.Node, cast.Target, out var hostile, out var ally, out var pet))
            { ShowCastFailure(Status); return; }
            if (player.CurrentMana < cast.Mana) { ShowCastFailure($"Requires {cast.Mana} mana."); return; }
            ReleaseKeystone(player, cast.Branch, cast.Node, cast.Rank, cast.Mana, hostile, ally, pet, cast.ConvergenceCombo);
        }

        private void ShowCastFailure(string message)
        {
            Status = message;
            UpdateSocialLog.LogAdd(new ChatLogLine(message, ChatLogLine.LogType.SystemMessages, "lightblue"));
        }

    }
}
