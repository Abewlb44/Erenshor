using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Move = AscendantRealms.TierBossMechanics.Move;

namespace AscendantRealms
{
    // How boss moves look: each is put together from the game's own spell effects. The name of the move (or else of the boss)
    // gives it an element, the element gives the circle on the ground, the wind-up, what falls or flies, the impact and the
    // sounds, and the kind of move decides how they are combined. The plain rings stay on top: they show the exact edge.
    internal static partial class KeystoneVisuals
    {
        internal enum Element { Fire, Frost, Venom, Blood, Shadow, Stone, Storm, Holy, Spirit, Thorn }

        private sealed class ElementLook
        {
            internal string Circle, WindUp, Missile, Sound;
            internal string[] Impact;
            internal Color Color;
            internal string[] Words;
        }

        private static readonly Dictionary<Element, ElementLook> Elements = new Dictionary<Element, ElementLook>
        {
            [Element.Fire] = new ElementLook { Circle = "Magic circle Fire2", WindUp = "FX_Sparkle_Orbit_01_Big", Missile = "Spell_RedCharge", Impact = new[] { "FX_Fire_Explosion_01", "FireExp" },
                Sound = "Brax's Fury", Color = new Color(1f, .5f, .15f), Words = new[] { "fire", "flame", "burn", "blaze", "ember", "smolder", "sear", "oven", "kindle", "immolat", "ash", "erupt", "detonat", "magma", "lava", "cremat", "tar", "cannon", "broadside", "chef", "blast" } },
            [Element.Frost] = new ElementLook { Circle = "Magic circle Blue", WindUp = "BlueOrbit", Missile = "BlueOrbit", Impact = new[] { "IceExp", "FX_Hail" },
                Sound = "Ice Meteor", Color = new Color(.5f, .8f, 1f), Words = new[] { "frost", "ice", "chill", "cold", "frozen", "winter", "shiver", "hail", "comet", "tears", "water", "tide", "drown", "freez", "blizzard" } },
            [Element.Venom] = new ElementLook { Circle = "Magic circle Venom", WindUp = "FX_PoisonCast", Missile = "Spell_GreenCharge", Impact = new[] { "Hit Poison2", "PoisonSmall" },
                Sound = "Melting Bones", Color = new Color(.5f, .95f, .3f), Words = new[] { "venom", "poison", "corros", "rot", "mire", "brew", "bottoms", "last round", "spill", "plague", "infect", "blight", "acid", "spider", "sivakay" } },
            [Element.Blood] = new ElementLook { Circle = "Magic circle Blood", WindUp = "RedOrbit", Missile = "RedOrbit", Impact = new[] { "Hit Red Burst", "Hit Red" },
                Sound = "Arterial Decay", Color = new Color(1f, .2f, .22f), Words = new[] { "blood", "feed", "flesh", "leech", "skull", "cleaver", "shrapnel", "butcher", "brutal" } },
            [Element.Shadow] = new ElementLook { Circle = "Magic circle Dark", WindUp = "DarkCircleFX", Missile = "Spell_PurpleCharge", Impact = new[] { "DeadExplode", "Hit Dark" },
                Sound = "Ethereal Rending", Color = new Color(.62f, .36f, 1f), Words = new[] { "dark", "shadow", "void", "doom", "curse", "hex", "death", "black", "ruin", "despair", "wither", "night", "siphon", "drain", "woe", "bane", "sap" } },
            [Element.Stone] = new ElementLook { Circle = "Magic circle Orange", WindUp = "FX_GlowSpot_01", Missile = "FX_Swirl_Fast_01", Impact = new[] { "FX_ArtilleryStrike_01", "Hit Sparks" },
                Sound = "Concuss", Color = new Color(.95f, .72f, .4f), Words = new[] { "stone", "earth", "crush", "hammer", "bone", "iron", "smash", "debris", "weight", "sunder", "shatter", "bulwark", "worldbreak", "barrier", "chain", "riot", "lockdown", "overseer" } },
            [Element.Storm] = new ElementLook { Circle = "Magic circle Electric", WindUp = "FX_Swirl_Fast_01", Missile = "FX_Sparkle_Orbit_01_Blue", Impact = new[] { "FX_LightningStrike_01", "Hit Sparks" },
                Sound = "Major Lightning", Color = new Color(.55f, .75f, 1f), Words = new[] { "thunder", "storm", "lightning", "cyclone", "whirl", "shockwave", "barrage", "volley", "wind", "gale", "sweep", "arc", "roar" } },
            [Element.Holy] = new ElementLook { Circle = "Magic circle Stars", WindUp = "Spell_BlueCharge", Missile = "FX_Sparkle_Orbit_01_Big", Impact = new[] { "FX_SunBlast", "Hit Yellow" },
                Sound = "Sunburst", Color = new Color(1f, .85f, .4f), Words = new[] { "star", "sun", "moon", "seal", "bell", "holy", "light", "hymn", "judg", "brand", "chant", "chapter", "page", "word" } },
            [Element.Spirit] = new ElementLook { Circle = "Magic circle Pink Magic", WindUp = "FX_Mez", Missile = "FX_Sparkle_Orbit_01_Blue", Impact = new[] { "MagicBlast3", "Hit Magic3" },
                Sound = "Coma", Color = new Color(.85f, .55f, 1f), Words = new[] { "spirit", "ghost", "soul", "spectral", "grief", "lament", "dirge", "wail", "possess", "unbound", "mind", "veil", "watch", "will", "mana", "burden" } },
            [Element.Thorn] = new ElementLook { Circle = "Magic circle Nature", WindUp = "LeavesCast", Missile = "Spell_GreenCharge", Impact = new[] { "FX_ShardVine_Explosion_01", "Hit Poison3" },
                Sound = "Biting Vines", Color = new Color(.55f, .9f, .4f), Words = new[] { "thorn", "vine", "root", "bloom", "growth", "leaf", "wood", "grove", "hunter", "howl", "forest" } }
        };

        internal static Element ElementOf(string move, string boss)
        {
            foreach (string text in new[] { move, boss })
            {
                if (string.IsNullOrEmpty(text)) continue;
                // The word that comes first in the name decides, so "Black Mire" is shadow and "Venom Pool" venom.
                var hits = Elements.SelectMany(entry => entry.Value.Words.Select(word => (Element: entry.Key, At: WordAt(text, word)))).Where(hit => hit.At >= 0).ToArray();
                if (hits.Length > 0) return hits.OrderBy(hit => hit.At).First().Element;
            }
            return (Element)((DungeonContracts.StableHash(boss ?? move ?? "") & int.MaxValue) % Elements.Count);
        }

        private static int WordAt(string text, string word)
        {
            for (int at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
                if (at == 0 || !char.IsLetter(text[at - 1])) return at;
            return -1;
        }

        internal static Color ColorOf(Element element) => Elements[element].Color;

        // How far each circle reaches at its own size, in metres (measured in the game).
        private static readonly Dictionary<string, float> Reach = new Dictionary<string, float>(StringComparer.Ordinal)
        {
            ["Magic circle Fire2"] = 5f, ["Magic circle Blue"] = 5f, ["Magic circle Venom"] = 6f, ["Magic circle Blood"] = 4.4f, ["Magic circle Dark"] = 5f, ["Magic circle Orange"] = 5f,
            ["Magic circle Electric"] = 2.8f, ["Magic circle Stars"] = 4f, ["Magic circle Pink Magic"] = 4.25f, ["Magic circle Nature"] = 6f, ["Magic circle Green"] = 4f, ["Magic circle Red"] = 6.1f,
            ["Magic circle Dark2"] = 3f, ["FX_Curse 1"] = 2f, ["FX_Healing"] = 1.65f, ["FX_PowerDraw_01"] = 4.2f, ["Magic shield Magic"] = 3f, ["RedOrbit"] = 1.9f, ["BlueOrbit"] = 4.4f, ["FX_Mez"] = 2.2f,
            ["FX_Swirl_Fast_01"] = 3.4f, ["FX_GlowSpot_01"] = .5f, ["FX_Sparkle_Orbit_01_Big"] = 1.65f
        };

        // What hangs on a boss grows with its body. Giants come from creatures of any size, so theirs is measured against a normal boss.
        private const float GiantFit = 2.5f, GiantLift = 3f;
        private static float Fit(Transform parent) => parent && Champions.IsWorld(parent.GetComponentInParent<Character>()) ? GiantFit / Mathf.Max(.05f, parent.lossyScale.y) : 1f;
        // Giants rise outdoors, where the grass would hide a circle on the ground.
        private static Vector3 Above(float grown) => Vector3.up * (grown > 1f ? .55f : .06f);
        private static Vector3 Lift(Character boss, float height) => Vector3.up * height * (Champions.IsWorld(boss) ? GiantLift : 1f);

        // One vanilla effect made to fill a radius, or drawn at a given size, and kept alive as long as it is needed.
        private static GameObject BossLayer(string prefab, Vector3 at, float radius, float seconds, Color tint, float amount, Transform parent = null, bool loop = true)
        {
            float scale = radius / (Reach.TryGetValue(prefab, out float reach) ? reach : 1.5f);
            var layer = DrawPaladinEffect(PaladinNativePrefab(prefab), at, Quaternion.identity, scale * Fit(parent), seconds, parent);
            if (!layer) return null;
            foreach (var system in layer.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = system.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                if (!loop) continue;
                main.stopAction = ParticleSystemStopAction.None;
                main.loop = true;
                if (!system.isPlaying) system.Play(false);
            }
            return Tint(layer, tint, amount);
        }

        internal static void BossBurst(Element element, Vector3 at, float size, bool sound = true, float grown = 1f) => First(() =>
        {
            var look = Elements[element];
            // The brightest effects are kept small enough to see the fight through.
            for (int i = 0; i < (sound ? look.Impact.Length : 1); i++)
            {
                string name = look.Impact[i];
                float share = name == "DeadExplode" || name == "Hit Red Burst" ? .5f : name == "FX_ArtilleryStrike_01" || name == "MagicBlast3" ? sound ? .5f : .3f : 1f;
                // They would blind everyone if they grew with a giant.
                if (share < 1f && grown > 1f) share /= grown * 1.6f;
                var burst = DrawPaladinEffect(PaladinNativePrefab(name), at + (i == 0 ? .05f : 1f) * Vector3.up, Quaternion.identity, size * share, 2.6f);
                if (burst && share < 1f)
                    foreach (var system in burst.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main = system.main;
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    }
                Tint(burst, look.Color, .3f);
            }
            if (sound) PlayReaverSound(look.Sound, at, charge: false, gain: .9f);
        });

        // The game's own spells pull a cast from the hands; swings use the enemy's own attack.
        private static void BossGesture(Character boss, bool cast)
        {
            var animator = boss ? boss.GetMyAnim() : null;
            if (animator == null) return;
            bool Has(string name) => animator.parameters.Any(parameter => parameter.name == name && parameter.type == AnimatorControllerParameterType.Trigger);
            if (cast && Has("CastAtk") && Has("CastAtkEnd")) Cast(boss);
            else if (Has("MeleeSwing")) animator.SetTrigger("MeleeSwing");
        }

        private static void Fall(ElementLook look, Vector3 at, float delay, float size)
        {
            const float drop = .6f;
            var mark = new GameObject("Boss falling effect") { hideFlags = HideFlags.DontSave };
            mark.transform.position = at;
            UnityEngine.Object.Destroy(mark, delay + 1f);
            KeystoneSpellEffects.After(Mathf.Max(0f, delay - drop), mark.transform, place =>
                First(() => Tint(FlyPaladinEffect(PaladinNativePrefab(look.Missile), place.position + new Vector3(2.5f, 13f, 2.5f), place, drop, 0f, size), look.Color, .35f)));
        }

        private static void Guard(string what, Action draw)
        {
            try { First(draw); }
            catch (Exception exception) { Debug.LogWarning($"[AscendantRealms] Boss {what} visual: {exception.Message}"); }
        }

        private static void First(Action draw)
        {
            bool before = KeystoneEffectLifetime.Important;
            KeystoneEffectLifetime.Important = true;
            try { draw(); }
            finally { KeystoneEffectLifetime.Important = before; }
        }

        // A hazard is announced: what the ground, the boss and the sky show until it lands.
        internal static void BossWarning(TierBossMechanics.Shape shape, Character boss, string bossName, string move, Vector3 center, float radius, float inner, float delay, Character marked) => Guard("warning", () =>
        {
            var element = ElementOf(move, bossName);
            var look = Elements[element];
            // The kind of effect follows from the size a normal boss's move would have.
            float grown = TierBossMechanics.SizeOf(bossName), plain = radius / grown;
            var ground = center + Above(grown);
            if (boss) PlayReaverSound(look.Sound, boss.transform.position, charge: true, gain: .8f);
            switch (shape)
            {
                case TierBossMechanics.Shape.Mark:
                    if (!marked) break;
                    BossLayer("FX_Curse 1", marked.transform.position + 1.1f * Vector3.up, 1.5f, delay, look.Color, .35f, marked.transform);
                    BossLayer(look.Circle, marked.transform.position + Above(grown), radius * .7f, delay, look.Color, .3f, marked.transform);
                    if (boss) Tint(FlyPaladinEffect(PaladinNativePrefab(look.Missile), boss.transform.position + Lift(boss, 1.05f), marked.transform, TravelTime(boss.transform, marked.transform), .4f, .8f * grown), look.Color, .3f);
                    BossGesture(boss, cast: true);
                    break;
                case TierBossMechanics.Shape.Soak:
                    BossLayer("Magic circle Stars", ground, radius, delay, new Color(1f, .82f, .3f), .5f);
                    Fall(Elements[Element.Holy], center, delay, 1.6f * grown);
                    BossGesture(boss, cast: true);
                    break;
                case TierBossMechanics.Shape.Donut:
                    BossLayer(look.Circle, ground, radius, delay, look.Color, .3f);
                    BossLayer("Magic circle Green", ground + .04f * Vector3.up, inner, delay, new Color(.55f, 1f, .6f), .4f);
                    if (boss) BossLayer(look.WindUp, boss.transform.position, 1.8f, delay, look.Color, .3f, boss.transform);
                    if (boss) KeystoneSpellEffects.After(Mathf.Max(0f, delay - .45f), boss.transform, actor => BossGesture(actor ? actor.GetComponent<Character>() : null, cast: false));
                    break;
                default:
                    BossLayer(look.Circle, ground, radius, delay, look.Color, .3f);
                    bool around = boss && plain >= 7f;
                    if (around) BossLayer(look.WindUp, boss.transform.position, 2.2f, delay, look.Color, .3f, boss.transform);
                    else if (plain < 4.5f) Fall(look, center, delay, 1.3f * grown);
                    if (boss && plain < 4.5f) BossGesture(boss, cast: true);
                    else if (boss) KeystoneSpellEffects.After(Mathf.Max(0f, delay - .45f), boss.transform, actor => BossGesture(actor ? actor.GetComponent<Character>() : null, cast: around));
                    break;
            }
        });

        internal static void BossLanded(TierBossMechanics.Shape shape, string bossName, string move, Vector3 center, float radius, float inner) => Guard("impact", () =>
        {
            var element = shape == TierBossMechanics.Shape.Soak ? Element.Holy : ElementOf(move, bossName);
            float grown = TierBossMechanics.SizeOf(bossName), plain = radius / grown;
            Wave(center + .1f * Vector3.up, radius, Elements[element].Color, .5f, .6f);
            void Around(int count, float distance, float size)
            {
                for (int i = 0; i < count; i++) BossBurst(element, center + Quaternion.Euler(0f, 360f / count * i, 0f) * Vector3.forward * distance, size, sound: false, grown: grown);
            }
            if (shape == TierBossMechanics.Shape.Donut)
            {
                Around(8, (inner + radius) / 2f, (element == Element.Thorn ? 2.3f : 1.5f) * grown);
                PlayReaverSound(Elements[element].Sound, center, charge: false, gain: 1f);
                return;
            }
            BossBurst(element, center, Mathf.Clamp(plain / 2.6f, 1.2f, 2.6f) * grown, grown: grown);
            if (plain >= 7f) Around(6, radius * .68f, 1.3f * grown);
        });

        internal static void BossPool(string bossName, string move, Vector3 center, float radius, float seconds) => Guard("pool", () =>
        {
            var element = ElementOf(move, bossName);
            var look = Elements[element];
            var boss = TierBossMechanics.FindBoss(bossName);
            float grown = TierBossMechanics.SizeOf(bossName);
            BossGesture(boss, cast: true);
            Fall(look, center, 1.5f, 1.3f * grown);
            BossLayer(look.Circle, center + Above(grown), radius, seconds, look.Color, .3f);
            var mark = new GameObject("Boss pool effect") { hideFlags = HideFlags.DontSave };
            mark.transform.position = center;
            UnityEngine.Object.Destroy(mark, seconds + .5f);
            KeystoneSpellEffects.After(1.5f, mark.transform, place => BossBurst(element, place.position, 1.4f * grown, grown: grown));
            // It keeps bubbling.
            for (int i = 0; i < 6; i++)
                KeystoneSpellEffects.After(2.6f + 1.4f * i, mark.transform, place =>
                {
                    var spot = place.position + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(.5f, radius * .75f);
                    First(() => Tint(DrawPaladinEffect(PaladinNativePrefab(look.Impact[look.Impact.Length - 1]), spot + .3f * Vector3.up, Quaternion.identity, .8f * grown, 1.8f), look.Color, .3f));
                });
        });

        private static GameObject bossChannel;

        internal static void BossChannelStart(Character boss, string bossName, string name, Move move, float seconds) => Guard("channel", () =>
        {
            if (bossChannel) UnityEngine.Object.Destroy(bossChannel);
            if (!boss) return;
            var look = Elements[ElementOf(name, bossName)];
            var at = boss.transform.position;
            bossChannel = new GameObject("Boss channel") { hideFlags = HideFlags.DontSave };
            bossChannel.transform.SetParent(boss.transform, false);
            UnityEngine.Object.Destroy(bossChannel, seconds + .5f);
            var held = bossChannel.transform;
            BossGesture(boss, cast: true);
            PlayReaverSound(look.Sound, at, charge: true, gain: .9f);
            var (circle, aura, color) = move switch
            {
                Move.Rally => ("Magic circle Fire2", "FX_Sparkle_Orbit_01_Big", new Color(1f, .35f, .25f)),
                Move.Mend => ("Magic circle Green", "FX_Healing", new Color(.5f, 1f, .5f)),
                Move.Drain => ("Magic circle Dark2", "FX_PowerDraw_01", new Color(.55f, .45f, 1f)),
                _ => ("Magic circle Orange", "Magic shield Magic", look.Color)
            };
            BossLayer(circle, at + Above(TierBossMechanics.SizeOf(bossName)), 3.2f, seconds, color, .35f, held);
            BossLayer(aura, move == Move.Ward ? at + Lift(boss, 1f) : at, 1.9f, seconds, move == Move.Ward ? look.Color : color, .35f, held);
        });

        internal static void BossChannelEnd(Character boss, string bossName, string name, Move move, bool broken, Character drained) => Guard("channel end", () =>
        {
            if (bossChannel) UnityEngine.Object.Destroy(bossChannel);
            bossChannel = null;
            if (!boss) return;
            var at = boss.transform.position;
            float fit = Fit(boss.transform), loose = Champions.IsWorld(boss) ? GiantFit : 1f;
            if (broken)
            {
                DrawPaladinEffect(PaladinNativePrefab("FX_StarStunned_02"), at + Lift(boss, 2f), Quaternion.identity, 1.2f * fit, 2f, boss.transform);
                DrawPaladinEffect(PaladinNativePrefab("Hit Sparks"), at + Lift(boss, 1.2f), Quaternion.identity, 1.8f * loose, 1.6f);
                PlayReaverSound("Diamond Burst", at, charge: false, gain: .9f);
                return;
            }
            switch (move)
            {
                case Move.Mend:
                    DrawPaladinEffect(PaladinNativePrefab("PlanarHeal"), at, Quaternion.identity, 1.8f * fit, 2.6f, boss.transform);
                    PlayReaverSound("Planar Healing", at, charge: false, gain: .9f);
                    break;
                case Move.Drain:
                    if (drained) for (int i = 0; i < 4; i++) FlyPaladinEffect(PaladinNativePrefab("FX_Sparkle_Orbit_01_Blue"), Chest(drained.transform), boss.transform, .5f, .5f, .7f, delay: .16f * i);
                    DrawPaladinEffect(PaladinNativePrefab("FX_Absorb"), at + Lift(boss, 1f), Quaternion.identity, 1.8f * fit, 2.4f, boss.transform);
                    PlayReaverSound("Mana Flood", at, charge: false, gain: .9f);
                    break;
                case Move.Rally:
                    DrawPaladinEffect(PaladinNativePrefab("Fire_Swirls_FX"), at, Quaternion.identity, 1.6f * fit, 3f, boss.transform);
                    PlayReaverSound("Vithean Frenzy", at, charge: false, gain: .9f);
                    break;
                default:
                    DrawPaladinEffect(PaladinNativePrefab("Magic shield Flames"), at + Lift(boss, 1f), Quaternion.identity, .5f * fit, 3f, boss.transform);
                    PlayReaverSound("Hardened Skin", at, charge: false, gain: .9f);
                    break;
            }
        });

        internal static void BossAlly(Character ally) => Guard("ally", () =>
        {
            Tint(DrawPaladinEffect(PaladinNativePrefab("RedOrbit"), ally.transform.position, Quaternion.identity, 1f, 3f, ally.transform), new Color(1f, .35f, .25f), .3f);
            Tint(DrawPaladinEffect(PaladinNativePrefab("Magic circle Fire2"), ally.transform.position + .06f * Vector3.up, Quaternion.identity, .8f, 1.8f), new Color(1f, .35f, .25f), .3f);
        });

        // For the test: which effect names do not exist in this version of the game, and how far a circle reaches.
        internal static IEnumerable<string> BossEffectNames() => Elements.Values.SelectMany(look => new[] { look.Circle, look.WindUp, look.Missile }.Concat(look.Impact))
            .Concat(new[] { "FX_Curse 1", "Magic circle Stars", "Magic circle Green", "Magic circle Dark2", "Magic circle Orange", "RedOrbit", "FX_Healing", "FX_PowerDraw_01", "Magic shield Magic",
                "FX_StarStunned_02", "Hit Sparks", "PlanarHeal", "FX_Sparkle_Orbit_01_Blue", "FX_Absorb", "Fire_Swirls_FX", "Magic shield Flames" }).Distinct();
        internal static bool HasEffect(string name) => PaladinNativePrefab(name);
        internal static bool HasSound(string spell) => GameData.SpellDatabase.SpellDatabase.Any(one => one && one.SpellName == spell && one.CompleteSound);
        internal static IEnumerable<string> BossSounds() => Elements.Values.Select(look => look.Sound).Concat(new[] { "Diamond Burst", "Planar Healing", "Mana Flood", "Vithean Frenzy", "Hardened Skin" });
        internal static GameObject Sample(string name, Vector3 at) => DrawPaladinEffect(PaladinNativePrefab(name), at, Quaternion.identity, 1f, 1.6f);
    }
}
