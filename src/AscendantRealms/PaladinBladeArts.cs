using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace AscendantRealms
{
    // Four melee keystones for a hybrid weapon/holy-proc Paladin. They reuse the Atlas slots (and saved ranks)
    // of four caster keystones:
    //   Moon Sentinel  · Moonlit Reach        -> Threefold Dawnblade: three quick slashes on one enemy.
    //   Eclipse Watch  · Eclipse Focus        -> Hallowed Edge: infuse the weapon; melee hits shock with Holy damage.
    //   Astral Litany  · Order of the Stars   -> Bulwark Quake: slam the shield into the ground, damage and stun nearby.
    //   Inquisitor     · Unyielding Sentence  -> Sundering Tide: three two-handed crescent waves that cleave and push back.
    internal sealed partial class FusionGameplay
    {
        private const PaladinArt TripleSlashArt = PaladinArt.MoonlitReach;
        private const PaladinArt HallowedEdgeArt = PaladinArt.EclipseFocus;
        private const PaladinArt ShieldQuakeArt = PaladinArt.AstralOrder;
        private const PaladinArt TideArt = PaladinArt.UnyieldingSentence;

        private static readonly int[] TripleSlashShares = { 30, 30, 40 };
        private (Character Owner, int Rank, float Expires, float NextShock, int Scene, bool Awarded) hallowedEdge;
        private GameObject hallowedEdgeAura;

        internal static bool IsBladeArt(PaladinArt art) =>
            art is TripleSlashArt or HallowedEdgeArt or ShieldQuakeArt or TideArt || IsAuraArt(art);

        private static bool IsBladeAttack(PaladinArt art) => IsBladeArt(art) && art != HallowedEdgeArt && !IsAuraArt(art);

        private static int BladeArtBudget(PaladinArt art) => art switch
        {
            TripleSlashArt => 2600,
            HallowedEdgeArt => 720,
            ShieldQuakeArt => 1900,
            TideArt => 2900,
            _ => 0
        };

        private static int BladeArtRankTenMana(PaladinArt art) => art == HallowedEdgeArt || IsAuraArt(art) ? 700 : 950;

        private static GameData.DamageType BladeArtElement(PaladinArt art) =>
            art == HallowedEdgeArt ? GameData.DamageType.Magic : GameData.DamageType.Physical;

        private static bool HasPaladinMeleeWeapon => PaladinPrimary is Item weapon && weapon.WeaponDmg > 0
            && weapon.ThisWeaponType is Item.WeaponType.OneHandMelee or Item.WeaponType.TwoHandMelee or Item.WeaponType.OneHandDagger;

        private static string BladeWeaponRequirement(PaladinArt art) => art switch
        {
            _ when IsAuraArt(art) => "nothing",
            ShieldQuakeArt => "a shield",
            TideArt => "a two-handed melee weapon",
            _ => "a melee weapon"
        };

        private static bool HasBladeWeapon(PaladinArt art) => art switch
        {
            _ when IsAuraArt(art) => true,
            ShieldQuakeArt => HasPaladinShield,
            TideArt => HasPaladinTwoHander,
            _ => HasPaladinMeleeWeapon
        };

        // ---- tuning -------------------------------------------------------------------------------------------

        private static float QuakeRadius(int tier) => 5f + .3f * tier;
        private static int QuakeTargets(int tier) => tier >= 3 ? 5 : 4;
        private static float QuakeStun(int tier) => 1.4f + .15f * tier;
        private static float TideReach(int tier) => 7.5f + (tier >= 2 ? 1f : 0f);
        private static float TidePush(int tier) => .9f + (tier >= 2 ? .3f : 0f);
        private static int TideTargets(int tier) => tier >= 5 ? 7 : 5;
        private const int TideWaveShare = 34;
        private static float EdgeDuration(int tier) => ExtendBuff(20f + 2f * tier);
        private static float EdgeInterval(int tier) => Mathf.Max(1.5f, 3f - .25f * tier);
        private static int EdgeArcs(int tier) => tier >= 4 ? 2 : tier >= 2 ? 1 : 0;

        // ---- targeting ----------------------------------------------------------------------------------------

        private bool BladeArtTarget(Stats player, PaladinArt art, Character choice, out Character target)
        {
            var caster = player.Myself;
            target = caster;
            if (!HasBladeWeapon(art)) return false;
            if (art == HallowedEdgeArt || IsAuraArt(art)) return true;
            bool chosen = CanOpenAgainst(choice, caster) && Visible(choice);
            if (art == ShieldQuakeArt)
            {
                if (chosen && Near(caster, choice, QuakeRadius(PaladinTier(PaladinRank(art))))) target = choice;
                return EnemiesNear(caster, caster.transform.position, QuakeRadius(PaladinTier(PaladinRank(art)))).Any();
            }
            if (art == TideArt)
            {
                if (chosen && Near(caster, choice, TideReach(PaladinTier(PaladinRank(art))))) target = choice;
                return target != caster || TideVictims(caster, caster.transform.forward, PaladinTier(PaladinRank(art))).Any();
            }
            target = choice;
            return chosen && Near(caster, choice, PaladinRange(art, player));
        }

        // ---- release ------------------------------------------------------------------------------------------

        private void ReleaseBladeArt(Stats player, Character target, PaladinArt art, int rank, int mana)
        {
            switch (art)
            {
                case TripleSlashArt: ReleaseTripleSlash(player, target, rank); break;
                case HallowedEdgeArt: ReleaseHallowedEdge(player, rank); break;
                case ShieldQuakeArt: ReleaseShieldQuake(player, target, rank); break;
                case TideArt: ReleaseTide(player, target, rank); break;
                default: if (IsAuraArt(art)) ReleaseAura(player, art, rank); break;
            }
        }

        private void ReleaseTripleSlash(Stats player, Character target, int rank)
        {
            const PaladinArt art = TripleSlashArt;
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            int total = ExpansionDamage(player, art, rank);
            float reach = PaladinRange(art, player) + 1.5f;
            bool awarded = false;

            for (int index = 0; index < TripleSlashShares.Length; index++)
            {
                int slash = index;
                void Strike()
                {
                    if (!caster.Alive || !OwnPaladinArt(art) || !HasBladeWeapon(art) || !PaladinTargetSurvives(target)
                        || !Near(caster, target, reach) || !Visible(target)) return;
                    bool final = slash == TripleSlashShares.Length - 1;
                    if (slash > 0) KeystoneVisuals.BladeFollowThrough(caster, final ? "Stunning Strike" : "Sever", mirror: slash == 1);
                    int amount = Pct(total, TripleSlashShares[slash]);
                    if (final && tier >= 2 && target.MyStats.CurrentHP * 2L < target.MyStats.CurrentMaxHP) amount = Scale(amount, 20);
                    int landed = ExpansionHit(player, target, art, amount, resonance, award: !awarded,
                        bonusCritical: final ? .15f + .05f * tier : 0f);
                    if (landed <= 0) return;
                    awarded = true;
                    PresentAutoImpact(target, caster, AutoImpact.Melee, critical: final, heavy: final);
                    KeystoneVisuals.BladeSlashMark(target.transform, caster.transform, final, slash == 1);
                    CreditWeaponSealStrike(caster, target, landed);
                    TriggerHallowedEdge(caster, target, landed);
                    if (tier >= 4) RestoreMana(player, Mathf.Max(1, Pct(player.GetCurrentMaxMana(), 1)), name);
                    if (!final) return;
                    GainConviction(caster, inCombat: true, CelestialMark.Sun);
                    if (PaladinTargetSurvives(target))
                    {
                        if (tier >= 1) ArmorCrack(target, 5, 6f);
                        if (tier >= 3) ApplyShortSlow(target, 20, 3f);
                    }
                    if (tier >= 5)
                        foreach (var neighbor in EnemiesNear(caster, target.transform.position, 4f).Where(enemy => enemy != target).Take(2))
                            if (ExpansionHit(player, neighbor, art, Pct(landed, 50), resonance, award: false) > 0)
                                PresentAutoImpact(neighbor, caster, AutoImpact.Melee, critical: false, heavy: false);
                }
                if (slash == 0) Strike();
                else Schedule(player, .26f * slash, Strike);
            }
        }

        private void ReleaseHallowedEdge(Stats player, int rank)
        {
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            float duration = EdgeDuration(tier);
            hallowedEdge = (caster, rank, Time.time + duration, 0f, caster.gameObject.scene.handle, false);
            if (hallowedEdgeAura) UnityEngine.Object.Destroy(hallowedEdgeAura);
            hallowedEdgeAura = KeystoneVisuals.HallowedEdgeAura(caster.transform, duration);
            ReportSpellResult(PaladinArtName(HallowedEdgeArt), $"infuses your weapon with Holy light for {duration:0}s.");
        }

        private bool HallowedEdgeActive(Character caster) => caster != null && hallowedEdge.Owner == caster && caster.Alive
            && hallowedEdge.Expires > Time.time && hallowedEdge.Scene == caster.gameObject.scene.handle && OwnPaladinArt(HallowedEdgeArt);

        // Called for every landed player weapon hit, and for blade-art strikes.
        private void TriggerHallowedEdge(Character caster, Character target, int landed)
        {
            if (landed <= 0 || !HallowedEdgeActive(caster) || !PaladinTargetSurvives(target) || Friendly(target, caster)
                || Time.time < hallowedEdge.NextShock) return;
            const PaladinArt art = HallowedEdgeArt;
            int rank = hallowedEdge.Rank, tier = PaladinTier(rank);
            hallowedEdge.NextShock = Time.time + EdgeInterval(tier);
            var player = caster.MyStats;
            int shock = ExpansionDamage(player, art, rank);
            bool award = !hallowedEdge.Awarded;
            KeystoneVisuals.HolyShock(target.transform);
            int dealt = ExpansionHit(player, target, art, shock, award: award);
            if (dealt <= 0) return;
            hallowedEdge.Awarded = true;
            string name = PaladinArtName(art);
            if (tier >= 3) Heal(caster, Mathf.Max(1, Pct(dealt, 15)), masteryKey: PaladinKey(art), damageHealLabel: name);
            if (tier >= 5 && PaladinTargetSurvives(target) && target.BossXp < 1f) Stun(caster, target, .6f);
            var from = target;
            foreach (var neighbor in EnemiesNear(caster, target.transform.position, 6f).Where(enemy => enemy != target).Take(EdgeArcs(tier)))
            {
                KeystoneVisuals.Bolt(Elevated(from), Elevated(neighbor), PaladinGold, .1f);
                KeystoneVisuals.HolyShock(neighbor.transform, arc: true);
                ExpansionHit(player, neighbor, art, Pct(dealt, 50), award: false);
                from = neighbor;
            }
        }

        private void ReleaseShieldQuake(Stats player, Character target, int rank)
        {
            const PaladinArt art = ShieldQuakeArt;
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            // Let the shield come down before the ground breaks.
            Schedule(player, .22f, () =>
            {
                if (!caster.Alive || !OwnPaladinArt(art) || !HasBladeWeapon(art)) return;
                float radius = QuakeRadius(tier);
                var center = caster.transform.position;
                KeystoneVisuals.ShieldQuake(caster.transform, radius);
                GameData.CamControl?.ShakeScreen(.14f, 4f);
                int power = ExpansionDamage(player, art, rank);
                var victims = EnemiesNear(caster, center, radius).ToList();
                if (target != caster && victims.Remove(target)) victims.Insert(0, target);
                bool awarded = false;
                int stunned = 0;
                foreach (var enemy in victims.Take(QuakeTargets(tier)))
                {
                    int landed = ExpansionHit(player, enemy, art, power, resonance, award: !awarded);
                    if (landed <= 0) continue;
                    awarded = true;
                    PresentAutoImpact(enemy, caster, AutoImpact.Shield, critical: false, heavy: true);
                    CreditWeaponSealStrike(caster, enemy, landed);
                    if (!PaladinTargetSurvives(enemy)) continue;
                    if (enemy.BossXp < 1f) { if (Stun(caster, enemy, QuakeStun(tier))) stunned++; }
                    else if (tier >= 5) ApplyShortSlow(enemy, 30, 4f);
                    if (tier >= 1) ArmorCrack(enemy, 5, 6f);
                    if (tier >= 4) enemy.MyNPC?.ManageAggro(Pct(landed, 60), caster);
                }
                if (awarded) GainConviction(caster, inCombat: true, CelestialMark.Sun, tier >= 3 ? Mathf.Clamp(stunned, 1, 2) : 1);
            });
        }

        private IEnumerable<Character> TideVictims(Character caster, Vector3 forward, int tier)
        {
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            float reach = TideReach(tier);
            return EnemiesNear(caster, caster.transform.position, reach).Where(enemy =>
            {
                var offset = Vector3.ProjectOnPlane(enemy.transform.position - caster.transform.position, Vector3.up);
                return offset.sqrMagnitude < 1.2f || Vector3.Angle(forward, offset) <= 40f;
            });
        }

        private void ReleaseTide(Stats player, Character target, int rank)
        {
            const PaladinArt art = TideArt;
            var caster = player.Myself;
            int tier = PaladinTier(rank);
            string key = PaladinKey(art), name = PaladinArtName(art);
            var resonance = BeginKeystoneResonance(player, key, name);
            var direction = target != null && target != caster
                ? Vector3.ProjectOnPlane(target.transform.position - caster.transform.position, Vector3.up)
                : caster.transform.forward;
            if (direction.sqrMagnitude < .01f) direction = caster.transform.forward;
            direction.Normalize();
            caster.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            int power = ExpansionDamage(player, art, rank);
            bool awarded = false;

            for (int index = 0; index < 3; index++)
            {
                int wave = index;
                void Release()
                {
                    if (!caster.Alive || !OwnPaladinArt(art) || !HasBladeWeapon(art)) return;
                    bool final = wave == 2;
                    if (wave > 0) KeystoneVisuals.BladeFollowThrough(caster, "Stunning Strike", mirror: wave == 1);
                    KeystoneVisuals.CrescentWave(caster.transform.position, direction, TideReach(tier), wave == 1);
                    GameData.CamControl?.ShakeScreen(final ? .09f : .05f, 3f);
                    int hits = 0;
                    foreach (var enemy in TideVictims(caster, direction, tier).Take(TideTargets(tier)).ToArray())
                    {
                        float delay = Mathf.Clamp(Vector3.Distance(caster.transform.position, enemy.transform.position) / 26f, 0f, .3f);
                        int landed = ExpansionHit(player, enemy, art, Pct(power, TideWaveShare), resonance, award: !awarded,
                            bonusCritical: final ? .1f : 0f);
                        if (landed <= 0) continue;
                        awarded = true;
                        hits++;
                        PresentAutoImpact(enemy, caster, AutoImpact.Melee, critical: final, heavy: true);
                        CreditWeaponSealStrike(caster, enemy, landed);
                        TriggerHallowedEdge(caster, enemy, landed);
                        if (!PaladinTargetSurvives(enemy)) continue;
                        if (enemy.BossXp < 1f)
                        {
                            BladeKnockback.Push(enemy, enemy.transform.position - caster.transform.position, TidePush(tier), delay);
                            var pushed = enemy;
                            int struck = landed;
                            Schedule(player, delay + .3f, () => CheckPushedIntoConsecration(player, pushed, struck, tier));
                        }
                        if (final && tier >= 1) ArmorCrack(enemy, 6, 6f);
                        if (final && tier >= 3 && enemy.BossXp < 1f) Stun(caster, enemy, .8f);
                    }
                    if (hits > 0 && (wave == 0 || tier >= 4 && hits >= 3))
                        GainConviction(caster, inCombat: true, CelestialMark.Sun);
                }
                if (wave == 0) Release();
                else Schedule(player, .38f * wave, Release);
            }
        }

        private void ResetBladeArts()
        {
            hallowedEdge = default;
            if (hallowedEdgeAura) UnityEngine.Object.Destroy(hallowedEdgeAura);
            hallowedEdgeAura = null;
        }

        // ---- text ---------------------------------------------------------------------------------------------

        private string BladeArtDescription(PaladinArt art, int rank, Stats player)
        {
            if (IsAuraArt(art)) return AuraDescription(art, rank);
            int t = PaladinTier(rank);
            int damage = ExpansionDamage(player, art, rank);
            string text = art switch
            {
                TripleSlashArt => $"Requires {BladeWeaponRequirement(art)}. Slash the enemy three times in quick succession for "
                    + $"{Pct(damage, 30):N0}, {Pct(damage, 30):N0} and {Pct(damage, 40):N0} physical damage before armor. "
                    + $"The final slash gains +{.15f + .05f * t:0.00}× critical damage and builds one Sun orb. Every slash can trigger seals and Hallowed Edge."
                    + (t >= 1 ? "\nThe final slash reduces armor by 5% for 6s." : "")
                    + (t >= 2 ? "\nThe final slash deals 20% more damage to enemies below 50% health." : "")
                    + (t >= 3 ? "\nThe final slash slows the enemy by 20% for 3s." : "")
                    + (t >= 4 ? "\nEach landed slash restores 1% of your maximum mana." : "")
                    + (t >= 5 ? "\nThe final slash cleaves up to two nearby enemies for 50% of its damage." : ""),
                HallowedEdgeArt => $"Requires {BladeWeaponRequirement(art)}. Infuse your weapon with Holy light for {EdgeDuration(t):0}s. "
                    + $"A landed melee hit releases a Holy shock for {damage:N0} damage before resistance, at most once every {EdgeInterval(t):0.##}s. "
                    + "Works alongside your seal."
                    + (EdgeArcs(t) > 0 ? $"\nShocks arc to {EdgeArcs(t)} nearby {(EdgeArcs(t) == 1 ? "enemy" : "enemies")} for 50% damage." : "")
                    + (t >= 3 ? "\nEach shock heals you for 15% of its damage." : "")
                    + (t >= 5 ? "\nShocks stun eligible non-boss enemies for 0.6s." : ""),
                ShieldQuakeArt => $"Requires {BladeWeaponRequirement(art)}. Slam your shield into the ground, dealing {damage:N0} physical damage before armor "
                    + $"to up to {QuakeTargets(t)} enemies within {QuakeRadius(t):0.#}m and stunning eligible non-boss enemies for {QuakeStun(t):0.##}s. "
                    + "Damage scales with shield AC and Endurance. Builds one Sun orb."
                    + (t >= 1 ? "\nStruck enemies lose 5% armor for 6s." : "")
                    + (t >= 3 ? "\nBuilds one Sun orb per stunned enemy, up to two." : "")
                    + (t >= 4 ? "\nStruck enemies turn their attention to you." : "")
                    + (t >= 5 ? "\nBosses are slowed by 30% for 4s instead." : ""),
                _ => $"Requires {BladeWeaponRequirement(art)}. Swing three crescent waves of force, {.38f:0.##}s apart. Each wave hits up to {TideTargets(t)} enemies "
                    + $"in front of you within {TideReach(t):0.#}m for {Pct(damage, TideWaveShare):N0} physical damage before armor and pushes non-boss enemies back {TidePush(t):0.#}m. "
                    + "The first wave builds one Sun orb."
                    + (t >= 1 ? "\nThe third wave reduces armor by 6% for 6s." : "")
                    + (t >= 3 ? "\nThe third wave stuns eligible non-boss enemies for 0.8s." : "")
                    + (t >= 4 ? "\nA wave that hits three or more enemies builds another Sun orb." : "")
            };
            return text;
        }

        private static string[] BladeArtMilestones(PaladinArt art) => IsAuraArt(art) ? AuraMilestones(art) : art switch
        {
            TripleSlashArt => new[] { "The final slash reduces armor by 5% for 6s.", "The final slash deals 20% more to enemies below half health.", "The final slash slows by 20% for 3s.", "Each landed slash restores 1% maximum mana.", "The final slash cleaves two nearby enemies for 50%." },
            HallowedEdgeArt => new[] { "Shocks every 2.75s and the infusion lasts 22s.", "Shocks arc to one nearby enemy for 50% damage.", "Each shock heals you for 15% of its damage.", "Shocks arc to a second enemy.", "Shocks stun eligible non-boss enemies for 0.6s." },
            ShieldQuakeArt => new[] { "Struck enemies lose 5% armor for 6s.", "The stun lasts longer.", "Hit a fifth enemy; gain an orb per stunned enemy, up to two.", "Struck enemies turn their attention to you.", "Bosses are slowed by 30% for 4s." },
            _ => new[] { "The third wave reduces armor by 6% for 6s.", "Waves reach 1m farther and push 0.3m harder.", "The third wave stuns eligible non-boss enemies for 0.8s.", "A wave hitting three or more enemies builds a Sun orb.", "Waves strike up to seven enemies." }
        };

        private Sprite BladeArtIcon(PaladinArt art)
        {
            string skillName = art switch
            {
                TripleSlashArt => "Sever",
                ShieldQuakeArt => "Shield Bash",
                TideArt => "Stunning Strike",
                _ => null
            };
            if (IsAuraArt(art))
            {
                string spellName = art == DawnAuraArt ? "Soluna's Solar Blessing" : art == VigilAuraArt ? "Protection" : "Gladiator's Blessing";
                return GameData.SpellDatabase?.SpellDatabase?.FirstOrDefault(spell => spell && spell.SpellName == spellName)?.SpellIcon;
            }
            if (skillName != null)
                return GameData.SkillDatabase?.SkillDatabase?.FirstOrDefault(skill => skill && skill.SkillName == skillName)?.SkillIcon;
            return GameData.SpellDatabase?.SpellDatabase?.FirstOrDefault(spell => spell && spell.SpellName == "Smite")?.SpellIcon;
        }

        // Short eased shove along the ground. NavMeshAgent.Move keeps the enemy on the walkable surface.
        private sealed class BladeKnockback : MonoBehaviour
        {
            private Vector3 offset;
            private float start, travelled;
            private const float Duration = .2f;

            internal static void Push(Character enemy, Vector3 direction, float distance, float delay)
            {
                direction = Vector3.ProjectOnPlane(direction, Vector3.up);
                if (enemy == null || distance <= 0f || direction.sqrMagnitude < .0001f) return;
                var push = enemy.gameObject.AddComponent<BladeKnockback>();
                push.offset = direction.normalized * distance;
                push.start = Time.time + delay;
            }

            private void Update()
            {
                if (Time.time < start) return;
                float t = Mathf.Clamp01((Time.time - start) / Duration);
                float eased = 1f - (1f - t) * (1f - t);
                var step = offset * (eased - travelled);
                travelled = eased;
                var agent = GetComponent<NavMeshAgent>();
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Move(step);
                else if (NavMesh.SamplePosition(transform.position + step, out var hit, .6f, NavMesh.AllAreas)) transform.position = hit.position;
                if (t >= 1f) Destroy(this);
            }
        }
    }

    internal static partial class KeystoneVisuals
    {
        private static readonly Color HolyGold = new Color(1f, .82f, .4f);

        internal static void BladeFollowThrough(Character caster, string skillName, bool mirror)
        {
            PaladinWeaponFollowThrough(caster, skillName);
            if (mirror)
                DrawPaladinEffect(PaladinNativePrefab("FX_SwordSlash_01"), Chest(caster.transform),
                    caster.transform.rotation * Quaternion.Euler(0f, 0f, 180f), .95f, .5f);
        }

        internal static void BladeSlashMark(Transform target, Transform caster, bool final, bool mirrored)
        {
            var facing = Vector3.ProjectOnPlane(target.position - caster.position, Vector3.up);
            var rotation = (facing.sqrMagnitude > .01f ? Quaternion.LookRotation(facing.normalized) : target.rotation)
                * Quaternion.Euler(0f, 0f, mirrored ? 150f : final ? 90f : 30f);
            DrawPaladinEffect(PaladinNativePrefab("FX_SwordSlash_01"), Chest(target), rotation, final ? 1.15f : .85f, .45f);
            if (final) PaladinImpact(FusionGameplay.PaladinArt.MoonlitReach, target.position, .8f, sound: true, secondary: false);
        }

        internal static GameObject HallowedEdgeAura(Transform caster, float duration)
        {
            PaladinImpact(FusionGameplay.PaladinArt.EclipseFocus, caster.position, .85f);
            KeystoneParticles.Emit(Chest(caster), HolyGold, KeystoneParticles.Motion.Stars, 18, .8f, .7f, caster);
            return DrawPaladinEffect(PaladinNativePrefab("Fire_Swirls_FX"), caster.position + Vector3.up * .9f, caster.rotation,
                .45f, duration, caster);
        }

        internal static void HolyShock(Transform target, bool arc = false)
        {
            var top = target.position + Vector3.up * (arc ? 2.2f : 5.5f);
            Bolt(top, Chest(target), HolyGold, arc ? .08f : .14f);
            KeystoneParticles.Emit(Chest(target), HolyGold, KeystoneParticles.Motion.Impact, arc ? 8 : 14, .5f, .25f);
            PaladinImpact(FusionGameplay.PaladinArt.EclipseFocus, target.position, arc ? .55f : .75f, sound: !arc, secondary: false);
        }

        internal static void ShieldQuake(Transform caster, float radius)
        {
            var ground = caster.position + Vector3.up * .1f;
            PaladinImpact(FusionGameplay.PaladinArt.AstralOrder, ground, Mathf.Clamp(radius / 4f, 1f, 1.6f));
            DrawPaladinEffect(PaladinNativePrefab("FX_ArtilleryStrike_01"), ground, Quaternion.identity, Mathf.Clamp(radius / 4.6f, .9f, 1.5f), 1.2f);
            for (int i = 0; i < 16; i++)
            {
                float angle = i * Mathf.PI * 2f / 16f;
                var point = ground + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius * .75f;
                KeystoneParticles.Emit(point, new Color(.78f, .7f, .58f), KeystoneParticles.Motion.Dust, 4, .5f, .5f);
            }
            KeystoneParticles.Emit(ground + Vector3.up * .3f, new Color(.84f, .9f, 1f), KeystoneParticles.Motion.Impact, 24, radius * .4f, .35f);
        }

        internal static void CrescentWave(Vector3 origin, Vector3 direction, float reach, bool mirrored)
        {
            var wave = new GameObject("Paladin crescent wave") { hideFlags = HideFlags.DontSave };
            wave.transform.position = origin + Vector3.up * 1f;
            wave.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            var slash = DrawPaladinEffect(PaladinNativePrefab("FX_SwordSlash_01"), wave.transform.position,
                wave.transform.rotation * Quaternion.Euler(0f, 0f, mirrored ? 180f : 0f), 1.6f, .45f, wave.transform);
            wave.AddComponent<CrescentWaveMotion>().Launch(direction, reach);
        }
    }

    internal sealed class CrescentWaveMotion : MonoBehaviour
    {
        private Vector3 velocity;
        private float end, nextPuff;
        private static readonly Color Tint = new Color(1f, .86f, .5f);

        internal void Launch(Vector3 direction, float reach)
        {
            const float travel = .32f;
            velocity = direction * (reach / travel);
            end = Time.time + travel;
            Destroy(gameObject, travel + .2f);
        }

        private void Update()
        {
            if (Time.time > end) return;
            transform.position += velocity * Time.deltaTime;
            if (Time.time < nextPuff) return;
            nextPuff = Time.time + .03f;
            var side = transform.right;
            for (int i = -2; i <= 2; i++)
            {
                var point = transform.position + side * (i * .45f) - transform.forward * (Mathf.Abs(i) * .18f);
                KeystoneParticles.Emit(point, Tint, KeystoneParticles.Motion.Impact, 2, .12f, .22f);
            }
        }
    }
}
