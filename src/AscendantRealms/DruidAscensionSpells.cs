using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AscendantRealms
{
    // Ascension keeps the existing branch/node identifiers so saved Atlas layouts and
    // mastery ledgers remain valid. The primary keystone at node 18 gains its signature
    // identity and an additional branch-specific effect; node 19 remains the alternate.
    internal sealed partial class FusionGameplay
    {
        private enum DruidAscensionForm { None, Worldroot, Direwolf, Guardian, Phoenix, Serpent, Titan, EternalGrove, Eclipse }
        private DruidAscensionForm ascensionForm;
        private float ascensionFormEnds;
        private Stats ascensionThornCaster;
        private float ascensionThornEnds;
        private int ascensionThornDamage;
        private Stats ascensionResourceOwner;
        private int primalEssence, solarEnergy, lunarEnergy, predatoryInstinct, ascensionPackBond;
        private int natureMemory;
        private float nextPackBond;
        private readonly Dictionary<GameData.DamageType, (int Stacks, float Expires, float Next)> naturalAdaptation =
            new Dictionary<GameData.DamageType, (int, float, float)>();
        private static readonly string[] DruidAscensionNames =
        {
            "Wrath of the Worldroot", "Nature's Tempest", "Primal Hunt", "Throne of Thorns",
            "Lunar Oblivion", "Solar Extinction", "Ancient Colossus", "Ancestral Awakening",
            "Celestial Cataclysm", "Apex Predator", "Total Eclipse", "Garden of Immortality",
            "Absolute Winter", "Crimson Harvest", "Continental Rupture", "Dream of Eternity",
            "Phoenix Ascension", "Venom of Creation", "Primordial Awakening", "Cosmic Genesis"
        };

        private static readonly string[][] DruidAscensionTiers =
        {
            new[] { "Roots partly pierce nature resistance.", "The root network reaches one additional enemy.", "Rooted enemies share a portion of your eligible nature damage.", "Defeating a rooted enemy restores Primal Essence.", "The network erupts for a final nature burst." },
            new[] { "The storm gains a fourth pulse.", "Lightning arcs to one additional enemy.", "Rooted or burning enemies take an empowered pulse.", "The storm leaves a short-lived charged ground field.", "The final pulse chains through every eligible target in range." },
            new[] { "The hunt grants a brief physical damage increase.", "Attacks apply a light bleed.", "Critical hits build Predatory Instinct.", "A finishing strike spends Instinct for bonus damage.", "The finisher releases a small primal shockwave." },
            new[] { "Eligible incoming hits add Thorn Charges.", "The thorn field stores more damage.", "A portion of stored damage is returned to nearby attackers.", "The retaliation can strike one additional enemy.", "The final retaliation also applies a short bleed." },
            new[] { "The moonfield gains an additional pulse.", "Its pulses slow affected enemies.", "Lunar casts empower the next solar spell.", "The field reaches one additional target.", "The last pulse restores a portion of mana for each enemy hit." },
            new[] { "Burning enemies release a small solar flare.", "The eruption reaches one additional enemy.", "Fire spells strengthen the next solar pulse.", "The eruption consumes eligible burn stacks for added damage.", "The final flare spreads ignition to nearby enemies." },
            new[] { "The guardian gains additional armor and health.", "Taking damage builds Thorn Charges.", "Natural Adaptation strengthens the active resistance.", "Spending charges grants a short absorption ward.", "When the ward breaks, it retaliates against nearby enemies." },
            new[] { "Ancestral spirits improve their healing and damage.", "A spirit answers with an additional attack.", "Companion attacks empower your next eligible spell.", "The spirits share a protective ward with a nearby ally.", "The final spirit pulse heals allies and damages enemies in its path." },
            new[] { "The meteor storm gains another impact.", "Its area expands.", "Lunar and solar casts empower the next meteor.", "Impacts release secondary astral shards.", "The final meteor collapses into a large celestial burst." },
            new[] { "Your active companion gains health and damage.", "The companion unlocks a specialized attack.", "Coordinated attacks build Pack Bond.", "Pack Bond grants a short companion evolution.", "You and your companion strike together in a primal assault." },
            new[] { "Solar and lunar states gain stronger damage bonuses.", "Alternating elements builds extra celestial energy.", "Solar attacks empower lunar spells and vice versa.", "The eclipse field gains an additional pulse.", "A full cycle releases a celestial explosion." },
            new[] { "The garden reaches farther and heals more.", "Excess healing is stored as Nature's Memory.", "Pulses plant protective seeds on allies.", "Low-health allies consume seeds for extra recovery.", "The garden blooms at the end and releases stored healing." },
            new[] { "Freeze lasts longer.", "The shatter deals more of the triggering spell's damage.", "Frozen enemies lose additional armor briefly.", "The cold field reaches another enemy.", "The final shatter sends ice fragments to nearby enemies." },
            new[] { "Harvested wounds restore additional health.", "The harvest reaches one additional enemy.", "Bleeding enemies take an empowered finishing hit.", "A kill spreads a reduced wound to nearby enemies.", "The harvest releases a final burst and recovery pulse." },
            new[] { "The rupture cracks enemy armor.", "Its shockwave reaches another enemy.", "Seismic hits briefly stagger susceptible enemies.", "Fractures spread to enemies near the primary target.", "The last rupture deals a heavy physical shockwave." },
            new[] { "The echo repeats more of the original spell.", "An echo can jump to a nearby target.", "Echoes can repeat eligible nature damage-over-time spells.", "A repeated spell also carries a reduced secondary effect.", "The final echo repeats across up to three valid targets." },
            new[] { "The phoenix form gains fire resistance and damage.", "Solar spells release an additional ember.", "Eligible defeats build solar energy.", "The final eruption consumes stored solar energy.", "Unlocks the long-cooldown conditional rebirth effect." },
            new[] { "Venom gains another tick.", "Venom weakens poison resistance.", "Poisoned enemies spread a reduced venom on defeat.", "A second venom source can stack independently.", "The venom detonates for damage based on its remaining ticks." },
            new[] { "The guardian companion gains health and armor.", "It unlocks a specialized attack.", "Its attacks build Pack Bond.", "Pack Bond grants the guardian a temporary evolution.", "The guardian and Druid release a coordinated primal assault." },
            new[] { "The singularity gains area and resistance penetration.", "Solar and lunar casts empower it.", "It releases astral projectiles between pulses.", "Stored celestial energy strengthens the collapse.", "The singularity ends in a large cosmic explosion." }
        };

        internal static bool IsDruidAscensionPrimary(int branch, int node) => node == 18
            && branch >= 0 && branch < DruidAscensionNames.Length;

        internal static string DruidAscensionName(int branch) => DruidAscensionNames[branch];

        private void ResetDruidAscensionResources(Stats player)
        {
            if (ascensionResourceOwner == player) return;
            ascensionResourceOwner = player;
            primalEssence = solarEnergy = lunarEnergy = predatoryInstinct = ascensionPackBond = 0;
            natureMemory = 0;
            naturalAdaptation.Clear();
            Array.Clear(nextNativeAscensionCharge, 0, nextNativeAscensionCharge.Length);
            ascensionForm = DruidAscensionForm.None;
            ascensionFormEnds = 0f;
            nextPackBond = Time.time;
            ascensionThornCaster = null;
            ascensionThornDamage = 0;
            ascensionThornEnds = 0f;
        }

        private void RecordDruidCompanionHit(Character companion, int dealt)
        {
            var player = GameData.PlayerStats;
            if (dealt <= 0 || !WorldrootGameplay.IsDruid(player) || companion == null
                || companion.Master != player.Myself || Time.time < nextPackBond
                || !ResourceUnlocked(AscensionResource.Bond)) return;
            ResetDruidAscensionResources(player);
            nextPackBond = Time.time + 2f;
            ascensionPackBond = Math.Min(AscensionChargeCap, ascensionPackBond + 1);
        }

        private void StoreNatureMemory(Character recipient, int excess)
        {
            var player = GameData.PlayerStats;
            if (excess <= 0 || !WorldrootGameplay.IsDruid(player) || recipient == null
                || !Friendly(recipient, player.Myself) || !ResourceUnlocked(AscensionResource.Memory)) return;
            ResetDruidAscensionResources(player);
            natureMemory = (int)Math.Min(NatureMemoryCap(player), (long)natureMemory + excess);
        }

        private int NaturalAdaptationGuard(Character recipient, GameData.DamageType damageType)
        {
            var player = GameData.PlayerStats;
            if (recipient == null || !WorldrootGameplay.IsDruid(player) || recipient != player.Myself
                || worldroot?.CurrentAtlas?.Owned[6, 0] != true) return 0;
            ResetDruidAscensionResources(player);
            naturalAdaptation.TryGetValue(damageType, out var current);
            if (current.Expires <= Time.time) current = (0, 0f, 0f);
            int stacks = current.Stacks;
            if (Time.time >= current.Next && stacks < 5) stacks++;
            naturalAdaptation[damageType] = (stacks, Time.time + 12f, Time.time + 1f);
            return stacks * 2;
        }

        private void StartAscensionForm(Stats player, DruidAscensionForm form, int rank)
        {
            if (!WorldrootGameplay.IsDruid(player) || form == DruidAscensionForm.None) return;
            ascensionForm = form;
            ascensionFormEnds = Time.time + 8f + Math.Min(8, rank);
            KeystoneVisuals.GroundPulse(player.transform.position, AtlasNodeArt.Tint(form switch
            {
                DruidAscensionForm.Phoenix => 5,
                DruidAscensionForm.Guardian or DruidAscensionForm.Titan => 14,
                DruidAscensionForm.Eclipse => 10,
                DruidAscensionForm.Serpent => 17,
                DruidAscensionForm.EternalGrove => 11,
                DruidAscensionForm.Direwolf => 2,
                _ => 0
            }), 1.7f, KeystoneParticles.Motion.Leaves);
            ReportSpellResult("Primordial Ascension", $"shifts into {form} for {ascensionFormEnds - Time.time:0.#}s.");
        }

        private int AscensionFormDamagePercent(GameData.DamageType type)
        {
            if (ascensionFormEnds <= Time.time) { ascensionForm = DruidAscensionForm.None; return 0; }
            return ascensionForm switch
            {
                DruidAscensionForm.Worldroot when type is GameData.DamageType.Poison or GameData.DamageType.Elemental => 12,
                DruidAscensionForm.Direwolf when type == GameData.DamageType.Physical => 12,
                DruidAscensionForm.Phoenix when type == GameData.DamageType.Elemental => 12,
                DruidAscensionForm.Serpent when type == GameData.DamageType.Poison => 12,
                DruidAscensionForm.Titan when type == GameData.DamageType.Physical => 12,
                DruidAscensionForm.Eclipse when type is GameData.DamageType.Magic or GameData.DamageType.Elemental => 12,
                _ => 0
            };
        }

        private int AscensionFormHealingPercent()
        {
            if (ascensionFormEnds <= Time.time) { ascensionForm = DruidAscensionForm.None; return 0; }
            return ascensionForm == DruidAscensionForm.EternalGrove ? 12 : 0;
        }

        private int AscensionFormGuard()
        {
            if (ascensionFormEnds <= Time.time) { ascensionForm = DruidAscensionForm.None; return 0; }
            return ascensionForm is DruidAscensionForm.Guardian or DruidAscensionForm.Titan ? 12 : 0;
        }

        private static AtlasTextSection DruidAscensionMilestones(int branch, int rank)
        {
            return new AtlasTextSection("Ascension milestones",
                $"+2 · Signature effects reach up to {AscensionTargets(2)} targets and {AscensionPulses(2)} pulses.",
                $"+4 · Signature effects reach up to {AscensionTargets(4)} targets and {AscensionPulses(4)} pulses.",
                $"+6 · Signature effects reach up to {AscensionTargets(6)} targets and {AscensionPulses(6)} pulses; damage reaches 20% of the live keystone value.",
                $"+8 · Signature effects reach up to {AscensionTargets(8)} targets and {AscensionPulses(8)} pulses.",
                $"+10 · Signature damage reaches 24% of the live keystone damage value.");
        }

        private static string DruidAscensionCore(int branch, int rank, int damage)
        {
            int signature = Mathf.RoundToInt(damage * (rank >= 10 ? .24f : rank >= 6 ? .20f : .16f));
            return branch switch
            {
                0 => $"The living root network strikes the selected enemy and up to {AscensionTargets(rank)} nearby foes for {signature} nature damage, then roots eligible targets briefly.",
                1 => $"A native lightning storm lands {AscensionPulses(rank)} pulses around the target; each pulse hits up to {AscensionTargets(rank)} enemies for {signature} lightning damage.",
                2 => $"A feral strike hits the selected enemy for {signature} physical damage and spends Predatory Instinct on a finishing hit. At +4 it also opens a short bleed.",
                3 => $"A thorn retaliation hits nearby engaged enemies for {signature} physical damage. While its 8s charge window is active, it stores incoming damage up to 30% of your maximum HP; the next cast returns half the stored amount as physical damage.",
                4 => $"A lunar field pulses {AscensionPulses(rank)} times, dealing {signature} lunar damage to up to {AscensionTargets(rank)} nearby enemies.",
                5 => $"A solar eruption deals {signature} fire damage to nearby enemies and ignites eligible targets. Higher ranks consume burns for added damage.",
                6 => $"Become an ancient guardian, gaining an absorption ward and armor. At +4 incoming hits build Thorn Charges; at +8 the ward's break triggers a retaliation.",
                7 => $"Call ancestral spirit energy to aid you: the selected ally receives healing and a ward, while nearby enemies take a spirit pulse for {signature} damage.",
                8 => $"A celestial meteor storm lands {AscensionPulses(rank)} impacts for {signature} astral damage against up to {AscensionTargets(rank)} enemies.",
                9 => $"Your active companion makes a special attack. Pack Bond charges increase its damage.",
                10 => $"Combine solar and lunar energy in a void field. The existing counter absorbs 35% of incoming hits and releases its counter when the combined pre-absorption damage reaches 30% of your maximum health.",
                11 => $"Create a healing garden that pulses {AscensionPulses(rank)} times. Its first pulse shares stored Nature’s Memory among nearby allies.",
                12 => $"An expanding winter wave deals {signature} cold damage. Repeated cold hits freeze eligible enemies; frozen targets lose armor and can be shattered.",
                13 => $"Harvest eligible wounds for physical damage and recovery. Bleeding enemies improve the finishing hit; higher ranks spread a reduced wound on defeat.",
                14 => $"A seismic rupture deals {signature} physical damage to up to {AscensionTargets(rank)} nearby enemies and fractures their armor.",
                15 => $"A dream echo strikes the selected enemy for {signature} astral damage, then repeats a reduced portion after a delay. Higher ranks allow a limited chain.",
                16 => $"Ascend in solar fire, gaining a brief fire empowerment and ward. At +10, the conditional rebirth effect is enabled with its long independent cooldown.",
                17 => $"Apply astral venom for {AscensionPulses(rank)} poison ticks. Higher ranks reduce poison resistance, spread venom on defeat, and detonate remaining ticks.",
                18 => $"Awaken the Primordial Guardian companion. Its five mastery milestones improve its specialized attack, pack coordination, and temporary evolution.",
                _ => $"Create a celestial singularity with {AscensionPulses(rank)} astral pulses, hitting up to {AscensionTargets(rank)} enemies before a final collapse."
            };
        }

        private static int AscensionTargets(int rank) => rank >= 8 ? 5 : rank >= 6 ? 4 : rank >= 4 ? 3 : rank >= 2 ? 2 : 1;
        private static int AscensionPulses(int rank) => rank >= 8 ? 5 : rank >= 6 ? 4 : rank >= 4 ? 3 : rank >= 2 ? 2 : 1;

        private void AscensionAreaHit(Character caster, Character selected, Vector3 center, float radius, int maximum,
            int amount, GameData.DamageType type, bool periodic)
        {
            var targets = EnemiesNear(caster, center, radius).ToList();
            if (selected != null && selected.Alive && Engaged(selected, caster)
                && Near(selected, caster, KeystoneEffectReach(caster)) && Visible(selected)
                && (selected.transform.position - center).sqrMagnitude <= radius * radius)
                targets = new[] { selected }.Concat(targets.Where(candidate => candidate != selected)).ToList();
            foreach (var target in targets.Distinct().Take(maximum))
                Hit(caster, target, amount, canOpen: true, type: type, periodic: periodic,
                    spellName: damageSpellName);
        }

        // These effects are additive to the already-established branch spell. The existing
        // base spell and node 19 alternate remain functional; this is the Ascension signature
        // layer that makes the new primary keystone distinct without invalidating old ledgers.
        private void ReleaseDruidAscension(Stats player, int branch, int rank, Character enemy, Character ally,
            Character pet, int damage)
        {
            if (!WorldrootGameplay.IsDruid(player) || branch < 0 || branch >= DruidAscensionNames.Length) return;
            ResetDruidAscensionResources(player);
            var caster = player.Myself;
            Character target = enemy != null && enemy.Alive ? enemy : null;
            Vector3 center = target != null ? target.transform.position : caster.transform.position;
            int payload = Mathf.Max(1, Mathf.RoundToInt(damage * (rank >= 10 ? .24f : rank >= 6 ? .20f : .16f)));
            var resource = BranchResource(branch);
            bool memory = resource == AscensionResource.Memory;
            bool companion = resource == AscensionResource.Bond;
            bool hasPet = pet != null && pet.Alive;
            bool canSpend = memory || (companion ? hasPet && (target != null || branch == 18) : target != null);
            string name = DruidAscensionNames[branch];
            int spent = canSpend ? SpendAscensionResource(resource, name, memory ? NatureMemoryCap(player) : AscensionChargeCap) : 0;
            int solarSpent = canSpend && (branch is 10 or 19) ? SpendAscensionResource(AscensionResource.Solar, name, AscensionChargeCap) : 0;
            if (!memory) payload = Scale(payload, 6 * (spent + solarSpent));
            int targets = AscensionTargets(rank);
            int pulses = AscensionPulses(rank);
            Color tint = KeystoneSpellEffects.Tint(KeystoneSpellEffects.DruidFamily(branch, 18));
            var element = branch switch
            {
                1 => GameData.DamageType.Elemental,
                3 or 13 or 17 => GameData.DamageType.Poison,
                4 or 8 or 10 or 15 or 19 => GameData.DamageType.Magic,
                5 or 12 or 16 => GameData.DamageType.Elemental,
                _ => GameData.DamageType.Physical
            };
            void Pulse(int number, float coefficient, bool periodic = false)
            {
                if (target == null || !target.Alive || !Engaged(target, caster)) return;
                int amount = Mathf.Max(1, Mathf.RoundToInt(payload * coefficient));
                if (branch == 4 || branch == 19)
                    AscensionAreaHit(caster, target, center, rank >= 4 ? 5.2f : 4.2f, targets, amount, element, periodic);
                else if (branch == 1 || branch == 8)
                    AreaHit(caster, center, rank >= 4 ? 5.2f : 4.2f, targets, amount, element, target);
                else Hit(caster, target, amount, canOpen: true, type: element, periodic: periodic,
                    spellName: DruidAscensionNames[branch]);
            }
            void SchedulePulses(float coefficient, bool periodic = false)
            {
                for (int pulse = 0; pulse < pulses; pulse++)
                {
                    int index = pulse;
                    Schedule(player, .25f + pulse * .85f, () => Pulse(index, coefficient, periodic));
                }
            }

            switch (branch)
            {
                case 0:
                    StartAscensionForm(player, DruidAscensionForm.Worldroot, rank);
                    if (target != null)
                    {
                        AreaHit(caster, center, 5f, targets, payload, GameData.DamageType.Poison, target,
                            afterHit: rooted => TryKeystoneRoot(caster, rooted, rank >= 8 ? 1.8f : 1.2f, EnemyDebuff.Root));
                        KeystoneVisuals.GraspingBramble(target.transform, tint, rank >= 8 ? 1.8f : 1.2f);
                    }
                    break;
                case 1:
                    if (target != null)
                    {
                        for (int jump = 0; jump < pulses; jump++)
                        {
                            Schedule(player, .18f + jump * .24f, () =>
                            {
                                if (target == null || !target.Alive) return;
                                KeystoneVisuals.StormStrike(target.transform.position, tint, 2.8f);
                                BounceKeystone(caster, target, Mathf.Max(1, payload * 2 / 3), 1, 8f,
                                    GameData.DamageType.Elemental, (from, to, hop) => KeystoneVisuals.Bolt(
                                        from.transform.position + Vector3.up, to.transform.position + Vector3.up, tint, .08f));
                            });
                        }
                    }
                    break;
                case 2:
                    StartAscensionForm(player, DruidAscensionForm.Direwolf, rank);
                    if (target != null)
                    {
                        Hit(caster, target, payload, canOpen: true, type: GameData.DamageType.Physical,
                            spellName: DruidAscensionNames[branch]);
                        if (rank >= 4) MarkEnemyDebuff(target, EnemyDebuff.Bleed, 5f);
                        if (spent > 0)
                        {
                            Hit(caster, target, Mathf.Max(1, payload * spent / 5), canOpen: true,
                                type: GameData.DamageType.Physical, spellName: "Primal Hunt finisher");
                        }
                        if (rank >= 8) Stun(caster, target, .65f);
                    }
                    break;
                case 3:
                    if (target != null)
                    {
                        AreaHit(caster, center, 4.5f, targets, payload, GameData.DamageType.Physical, target);
                    }
                    if (ascensionThornCaster == player && ascensionThornEnds > Time.time && ascensionThornDamage > 0)
                    {
                        int returned = Mathf.Max(1, ascensionThornDamage / 2);
                        foreach (var foe in EnemiesNear(caster, center, 5f).Take(targets))
                            Hit(caster, foe, returned, canOpen: true, type: GameData.DamageType.Physical,
                                spellName: "Throne of Thorns retaliation");
                        KeystoneVisuals.GroundPulse(center, tint, 4f, KeystoneParticles.Motion.Dust);
                        ReportSpellResult(DruidAscensionNames[branch], $"releases {returned} stored thorn damage.");
                        ascensionThornDamage = 0;
                    }
                    ascensionThornCaster = player;
                    ascensionThornEnds = Time.time + 8f + BuffDurationBonus(rank);
                    Schedule(player, 8f + BuffDurationBonus(rank), () =>
                    {
                        if (ascensionThornCaster == player && ascensionThornEnds <= Time.time) ascensionThornDamage = 0;
                    });
                    break;
                case 4:
                    if (target != null)
                    {
                        KeystoneAreaEffect.Spawn(center, 4.5f, pulses * .85f + .3f,
                            KeystoneAreaEffect.Form.Moon, tint, pulse: false);
                        SchedulePulses(.56f, periodic: true);
                        if (rank >= 10) Schedule(player, pulses * .85f + .35f,
                            () => RestoreMana(player, Mathf.Max(1, Pct(player.GetCurrentMaxMana(), 3)), DruidAscensionNames[branch]));
                    }
                    break;
                case 5:
                    if (target != null)
                    {
                        AreaHit(caster, center, 4.8f, targets, payload, GameData.DamageType.Elemental, target);
                        KeystoneParticles.Emit(center + Vector3.up * .25f, tint, KeystoneParticles.Motion.Embers, 22, 3.3f, .72f);
                        if (rank >= 4) MarkEnemyDebuff(target, EnemyDebuff.Ignition, 6f, DruidAscensionNames[branch]);
                    }
                    break;
                case 6:
                    StartAscensionForm(player, DruidAscensionForm.Guardian, rank);
                    Ward(caster, Mathf.Max(1, Pct(player.CurrentMaxHP, rank >= 6 ? 14 : 9) + spent), 10f + BuffDurationBonus(rank));
                    FortifyRank(caster, 0, 10f + BuffDurationBonus(rank), 12 + rank * 2);
                    break;
                case 7:
                    var recipient = ally ?? caster;
                    Heal(recipient, Mathf.Max(1, Pct(recipient.MyStats.CurrentMaxHP, rank >= 6 ? 10 : 7) + spent),
                        periodic: true, onOverheal: spent > 0 ? _ => { } : null);
                    Ward(recipient, Mathf.Max(1, Pct(recipient.MyStats.CurrentMaxHP, 5 + rank / 2)), 8f + BuffDurationBonus(rank));
                    if (target != null) Pulse(0, .45f);
                    break;
                case 8:
                    if (target != null)
                    {
                        for (int meteor = 0; meteor < pulses; meteor++)
                        {
                            int index = meteor;
                            Schedule(player, .35f + meteor * .68f, () =>
                            {
                                if (target == null || !target.Alive) return;
                                Vector3 point = target.transform.position + new Vector3((index - 1) * .75f, 0f, .35f * (index % 2));
                                KeystoneVisuals.FallingStar(point + Vector3.up * 5f, tint, .42f);
                                KeystoneVisuals.StarImpact(point, tint, 2.5f);
                                AreaHit(caster, point, 3.2f, targets, payload * 2 / 3, GameData.DamageType.Magic, target);
                            });
                        }
                    }
                    break;
                case 9:
                    if (target != null && pet != null && pet.Alive)
                    {
                        KeystoneVisuals.NatureArrow(pet.transform.position + Vector3.up, target.transform.position + Vector3.up, tint);
                        Hit(pet, target, payload, canOpen: true, type: GameData.DamageType.Physical,
                            spellName: DruidAscensionNames[branch]);
                        if (rank >= 4) Ward(pet, Mathf.Max(1, Pct(pet.MyStats.CurrentMaxHP, 5)), 8f);
                    }
                    break;
                case 10:
                    StartAscensionForm(player, DruidAscensionForm.Eclipse, rank);
                    // Total Eclipse's existing counter is the signature. Add only its
                    // celestial cast flourish here; the established counter is untouched.
                    KeystoneVisuals.GroundPulse(caster.transform.position, tint, 3.3f, KeystoneParticles.Motion.Stars);
                    if (target != null && spent + solarSpent > 0)
                        AreaHit(caster, center, 5.2f, targets, Mathf.Max(1, payload * (spent + solarSpent) / 8),
                            GameData.DamageType.Void, target);
                    break;
                case 11:
                    StartAscensionForm(player, DruidAscensionForm.EternalGrove, rank);
                    var gardenAlly = ally ?? caster;
                    for (int pulse = 1; pulse <= pulses; pulse++)
                    {
                        int index = pulse;
                        Schedule(player, index * 1.25f, () =>
                        {
                            if (gardenAlly == null || !gardenAlly.Alive) return;
                            var friends = Allies(caster).Where(friend => friend != null && friend.Alive
                                && Vector3.Distance(friend.transform.position, gardenAlly.transform.position) <= 5.5f)
                                .OrderByDescending(friend => friend.MyStats.CurrentMaxHP - friend.MyStats.CurrentHP).ToArray();
                            for (int i = 0; i < friends.Length; i++)
                            {
                                var friend = friends[i];
                                int share = index == 1 ? spent / friends.Length + (i < spent % friends.Length ? 1 : 0) : 0;
                                Heal(friend, Mathf.Max(1, Pct(friend.MyStats.CurrentMaxHP, rank >= 6 ? 3 : 2) + share),
                                    periodic: true, masteryKey: AbilityKey(branch, 18), onOverheal: share > 0 ? _ => { } : null);
                                if (rank >= 6) Ward(friend, Mathf.Max(1, Pct(friend.MyStats.CurrentMaxHP, 2)), 5f);
                            }
                            KeystoneVisuals.SeedSprout(gardenAlly.transform.position, tint, .7f);
                        });
                    }
                    break;
                case 12:
                    if (target != null)
                    {
                        AreaHit(caster, center, 4.5f, targets, payload, GameData.DamageType.Elemental, target,
                            rank >= 6 ? .65f : 0f);
                        KeystoneVisuals.GroundPulse(center, tint, 4.2f, KeystoneParticles.Motion.Ice);
                        if (rank >= 2) MarkEnemyDebuff(target, EnemyDebuff.Freeze, rank >= 10 ? 3.2f : 2.2f);
                    }
                    break;
                case 13:
                    if (target != null) AreaHit(caster, center, 4.5f, targets, payload,
                        GameData.DamageType.Physical, target);
                    break;
                case 14:
                    StartAscensionForm(player, DruidAscensionForm.Titan, rank);
                    if (target != null)
                    {
                        KeystoneAreaEffect.Spawn(center, 5.5f, 1.3f, KeystoneAreaEffect.Form.Quake, tint);
                        AreaHit(caster, center, 5.5f, targets, payload, GameData.DamageType.Physical, target,
                            rank >= 6 ? .7f : 0f, foe => ArmorCrack(foe, rank >= 8 ? 10 : 6, 6f));
                    }
                    break;
                case 15:
                    if (target != null)
                    {
                        Hit(caster, target, payload, canOpen: true, type: GameData.DamageType.Void,
                            spellName: DruidAscensionNames[branch]);
                        Schedule(player, .9f, () =>
                        {
                            if (target == null || !target.Alive) return;
                            KeystoneVisuals.ArcaneFragment(caster.transform.position + Vector3.up, target.transform.position + Vector3.up, 0);
                            Hit(caster, target, Mathf.Max(1, payload * (rank >= 8 ? 65 : 45) / 100),
                                canOpen: true, type: GameData.DamageType.Void, periodic: true, spellName: DruidAscensionNames[branch]);
                        });
                    }
                    break;
                case 16:
                    StartAscensionForm(player, DruidAscensionForm.Phoenix, rank);
                    if (target != null)
                    {
                        AreaHit(caster, center, 4f, targets, payload, GameData.DamageType.Elemental, target);
                        KeystoneVisuals.FlameCrownBurst(target.transform, followUp: true);
                    }
                    Ward(caster, Mathf.Max(1, Pct(player.CurrentMaxHP, 6 + rank)), 6f + BuffDurationBonus(rank));
                    break;
                case 17:
                    StartAscensionForm(player, DruidAscensionForm.Serpent, rank);
                    if (target != null)
                    {
                        MarkEnemyDebuff(target, EnemyDebuff.Venom, 8f, DruidAscensionNames[branch]);
                        for (int tick = 1; tick <= pulses; tick++)
                        {
                            int index = tick;
                            Schedule(player, tick * 1.1f, () =>
                            {
                                if (target == null || !target.Alive) return;
                                Hit(caster, target, Mathf.Max(1, payload * 38 / 100), canOpen: true,
                                    type: GameData.DamageType.Poison, periodic: true, spellName: DruidAscensionNames[branch]);
                                if (rank >= 4 && index == pulses) ArmorCrack(target, 4, 5f);
                            });
                        }
                    }
                    break;
                case 18:
                    // Briarward Sentinel's existing summon remains the active ability;
                    // this adds an on-summon guardian aura without spawning a duplicate pet.
                    if (pet != null && pet.Alive)
                    {
                        Ward(pet, Mathf.Max(1, Pct(pet.MyStats.CurrentMaxHP, 8 + rank + spent)), 8f + BuffDurationBonus(rank));
                        if (spent > 0 && target != null) Hit(caster, target, Math.Max(1, payload * spent / 6), canOpen: true,
                            type: GameData.DamageType.Physical, spellName: "Primordial Awakening pack strike");
                        KeystoneVisuals.SeedSprout(pet.transform.position, tint, 1f);
                    }
                    break;
                case 19:
                    if (target != null)
                    {
                        KeystoneAreaEffect.Spawn(center, 4.5f, pulses * .85f + .5f,
                            KeystoneAreaEffect.Form.Cosmic, tint, pulse: false);
                        SchedulePulses(.72f, periodic: true);
                    }
                    break;
            }
        }

        private void AddAscensionThornDamage(Character recipient, int amount)
        {
            if (recipient != GameData.PlayerStats?.Myself || amount <= 0 || ascensionThornCaster != GameData.PlayerStats
                || ascensionThornEnds <= Time.time || worldroot?.CurrentAtlas?.Owned[3, 18] != true) return;
            int cap = Mathf.Max(1, Pct(GameData.PlayerStats.CurrentMaxHP, 30));
            ascensionThornDamage = Math.Min(cap, ascensionThornDamage + amount);
        }
    }
}
