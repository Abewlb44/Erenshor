using UnityEngine;

namespace AscendantRealms
{
    internal sealed partial class KeystoneAreaEffect
    {
        private const float FragmentScale = .36f;

        private void Fleck(Vector3 point, Vector3 axis, float width, Color color) =>
            Shard(point, axis * FragmentScale, width * FragmentScale, Alpha(color, color.a * .78f));

        private void Debris(Vector3 point, float size, float angle, Color color) =>
            Rock(point, size * FragmentScale, angle, Alpha(color, color.a * .78f));

        private void Render(float age)
        {
            if (form == Form.Phoenix) { Phoenix(age); return; }
            float opacity = Envelope(age, pulse ? .055f : .16f);
            float front = Rise(age);
            if (!pulse && duration >= 2.5f && form is (Form.Spring or Form.Fortress or Form.Eclipse or Form.Solar))
                FieldBoundary(age);
            switch (form)
            {
                case Form.Cloud:
                case Form.Thunder: Storm(age, opacity); break;
                case Form.MoonGeyser:
                case Form.IceGeyser:
                case Form.StoneGeyser: Geyser(age, opacity); break;
                case Form.Fortress:
                    Surface(radius, Alpha(tint, .22f * opacity));
                    Breaker(radius, .16f, .22f, age, Alpha(tint, .75f * opacity));
                    break;
                case Form.Quake:
                case Form.Mountain:
                case Form.Crater:
                case Form.Eclipse: Earth(age, opacity); break;
                case Form.Spores:
                case Form.Venom:
                case Form.Blight: Fungi(age, opacity); break;
                case Form.Spring:
                case Form.Seed:
                case Form.Canopy:
                case Form.Bramble:
                case Form.Briars: Grove(age, opacity); break;
                case Form.Ash:
                case Form.PhoenixAsh:
                case Form.Solar: Fire(age, opacity); break;
                case Form.Hail:
                    Surface(radius * 1.12f, Alpha(tint, .69f * opacity));
                    for (int i = 0; i < 24; i++)
                    {
                        var g = grains[i];
                        float snow = Mathf.Clamp01((age - g.Delay) * 2.8f);
                        var point = Radial(g.Angle) * (radius * g.Spread);
                        point.y = Mathf.Lerp(4.5f, .05f, snow * snow);
                        if ((i & 1) == 0) point.y = Mathf.Sin(snow * Mathf.PI * .83f) * .35f;
                        Fleck(point, Vector3.up * (.55f + g.Height * .84f) + Radial(g.Turn) * .29f,
                            .13f + g.Height * .14f, Alpha(Light(tint, .22f), opacity * Mathf.SmoothStep(0f, 1f, age / (g.Delay + .06f))));
                    }
                    Breaker(radius * (.25f + front * .66f), .38f, .12f, age, Alpha(tint, opacity * .68f));
                    break;
                default: Astral(age, opacity); break;
            }
        }

        private void Storm(float age, float opacity)
        {
            if (form == Form.Cloud)
            {
                Surface(radius, Alpha(new Color(.22f, .27f, .59f), .55f * opacity));
                for (int i = 0; i < 17; i++)
                {
                    var g = grains[i];
                    var at = Radial(g.Angle + age * .43f) * (radius * .73f * g.Spread)
                        + Vector3.up * (2.66f + g.Height * 1.12f);
                    Glow(at, 1.5f + g.Height * .82f, .72f + g.Height * .64f,
                        Alpha(Color.Lerp(new Color(.075f, .09f, .19f), tint, .12f + g.Height * .17f), opacity * .79f));
                }
                for (int i = 17; i < 32; i++)
                {
                    var g = grains[i];
                    float fall = Mathf.Repeat(age * Mathf.Max(2f, duration * 1.95f) + g.Spread, 1f);
                    var at = Radial(g.Angle) * (radius * .87f * g.Height)
                        + Vector3.up * (3.4f * (1f - fall));
                    Fleck(at, Vector3.up * .32f - Vector3.right * .10f, .025f,
                        Alpha(tint, opacity * .59f * Mathf.Sin(fall * Mathf.PI)));
                }
                return;
            }
            float front = Rise(age);
            Surface(radius, Alpha(Light(tint, .57f), opacity * .92f));
            Breaker(radius * (.16f + .81f * front), .42f, .27f, age, Alpha(Light(tint, .61f), opacity * .82f));
            for (int i = 0; i < 17; i++)
            {
                var g = grains[i];
                var delta = Radial(g.Angle);
                var at = delta * (radius * front * g.Spread) + Vector3.up * (.1f + Mathf.Sin(age * Mathf.PI) * g.Height);
                Fleck(at, delta * .62f + Vector3.up * .13f, .055f, Alpha(Light(tint, .55f), opacity));
            }
        }

        private void Geyser(float age, float opacity)
        {
            bool ice = form == Form.IceGeyser;
            bool rock = form == Form.StoneGeyser;
            var foam = ice ? new Color(.88f, .97f, 1f) : rock ? new Color(.91f, .72f, .49f) : new Color(.7f, .96f, 1f);
            Surface(radius * 1.13f, Alpha(tint, opacity * (pulse ? .50f : .42f)));
            if (!pulse)
            {
                Breaker(radius * (.37f + .22f * age), .55f, .19f, age, Alpha(foam, .66f * opacity));
                if (ice && duration >= 2f)
                    for (int i = 0; i < 9; i++)
                    {
                        var grain = grains[i];
                        Vector3 direction = Radial(i * 2f * Mathf.PI / 9f);
                        float heightFactor = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age * 7f));
                        float crystalHeight = (1.3f + grain.Height * .85f) * heightFactor;
                        Vector3 root = direction * (radius * (.62f + grain.Spread * .28f));
                        Shard(root + Vector3.up * (crystalHeight * .42f),
                            Vector3.up * crystalHeight + direction * .27f, .15f + grain.Height * .13f,
                            Alpha(Color.Lerp(tint, foam, grain.Height * .75f), opacity * .85f));
                    }
                return;
            }
            float height = Mathf.Sin(Mathf.PI * Mathf.Pow(age, .64f));
            float front = Rise(age);
            Glow(Vector3.up * (1.45f * height), .99f, 1.75f * height + .3f, Alpha(foam, opacity * .56f));
            Breaker(radius * Mathf.Max(.24f, front), .55f, .30f, age, Alpha(foam, .85f * opacity));
            if (!ice)
            {
                for (int i = 0; i < (rock ? 7 : 12); i++)
                {
                    var g = grains[i];
                    var from = Radial(g.Angle) * (.18f + .33f * g.Spread);
                    var side = Radial(g.Angle + 1.57f) * (.13f + g.Spread * .14f);
                    var lip = from + Radial(g.Angle + age * .43f) * ((rock ? .56f : 1.8f) * front)
                        + Vector3.up * (height * (rock ? 1.9f : 3.75f) * g.Height);
                    var middle = Vector3.Lerp(from, lip, .57f) + Vector3.up * .32f;
                    var deep = Alpha(tint, opacity * .27f);
                    var clear = Alpha(foam, 0f);
                    var rim = Alpha(foam, opacity * .61f * height);
                    Face(from - side, from + side, middle, clear, deep, rim);
                    Face(from - side, middle, middle - side * .75f, clear, rim, deep);
                    Face(middle, middle - side * .75f, lip, rim, deep, clear);
                    Glow(lip, .22f + g.Height * .16f, .22f, Alpha(foam, height * opacity * .58f));
                }
            }
            for (int i = 0; i < 24; i++)
            {
                var g = grains[i];
                var direction = Radial(g.Angle);
                float t = Mathf.Clamp01((age - g.Delay * .52f) * 1.16f);
                var at = direction * (radius * (.10f + t * g.Spread))
                    + Vector3.up * Mathf.Sin(t * Mathf.PI) * (ice ? 2.55f : rock ? 2.12f : 4.12f) * g.Height;
                if (rock && i % 3 == 0) Debris(at, .32f + g.Height * .20f, g.Turn + t * 5f, Alpha(foam * .74f, opacity));
                else if (ice) Fleck(at, Vector3.up + direction * .32f, .15f, Alpha(Color.Lerp(tint, foam, g.Height), opacity * .95f));
                else Glow(at, .075f + g.Height * .085f, .115f + g.Height * .12f,
                    Alpha(Color.Lerp(tint, foam, g.Height), opacity * .69f));
            }
        }

        private void Rock(Vector3 point, float size, float angle, Color color)
        {
            var side = Radial(angle) * size;
            var other = Radial(angle + 1.57f) * (size * .72f);
            var top = point + Vector3.up * (size * .78f) + side * .24f;
            var bottom = point - Vector3.up * (size * .55f);
            Face(top, point + side, point + other, Light(color, .23f));
            Face(top, point + other, point - side, color);
            Face(top, point - side, point - other, Alpha(color * .62f, color.a));
            Face(top, point - other, point + side, Alpha(color * .72f, color.a));
            Face(bottom, point + other, point + side, Alpha(color * .49f, color.a));
            Face(bottom, point - side, point + other, color);
            Face(bottom, point - other, point - side, Alpha(color * .51f, color.a));
            Face(bottom, point + side, point - other, color);
        }

        private void Earth(float age, float opacity)
        {
            bool dark = form == Form.Eclipse;
            bool crater = dark || form == Form.Crater;
            bool mountain = form == Form.Mountain;
            var stone = dark ? new Color(.32f, .13f, .48f) : crater ? new Color(.58f, .34f, .50f) : new Color(.59f, .41f, .27f);
            float front = Rise(age);
            float expansion = dark && !pulse ? 1f - age * .47f : .15f + front * .82f;
            Surface(radius * 1.35f, Alpha(stone * .55f, opacity * .97f));
            Breaker(radius * expansion, crater ? .75f : .55f, mountain ? .53f : .18f,
                age, Alpha(dark ? tint : Light(stone, .4f), opacity * (pulse ? .89f : .58f)));
            for (int i = 0; i < 26; i++)
            {
                var g = grains[i];
                float t = Mathf.Clamp01((age - g.Delay) * 1.38f);
                float travel = dark && !pulse ? 1.03f - .72f * t : .14f + g.Spread * (.48f + .42f * t);
                var at = Radial(g.Angle + (dark ? t * .47f : 0f)) * (radius * travel)
                    + Vector3.up * (Mathf.Sin(t * Mathf.PI) * g.Height * (crater ? 1.9f : mountain ? 1.85f : 1.02f));
                Debris(at, .22f + g.Height * (mountain ? .42f : .29f), g.Turn + t * 2.5f, Alpha(stone, opacity * Envelope(t, .13f)));
                if (i % 3 == 0)
                    Glow(at * .77f + Vector3.up * .22f, .92f, .42f, Alpha(dark ? tint : stone, .31f * opacity));
            }
        }

        private void Fungi(float age, float opacity)
        {
            Color shade = form == Form.Blight ? new Color(.52f, .46f, .14f)
                : form == Form.Venom ? new Color(.40f, .89f, .23f) : tint;
            Surface(radius * 1.17f, Alpha(shade * .6f, .82f * opacity));
            for (int i = 0; i < 32; i++)
            {
                var g = grains[i];
                float plume = Mathf.Repeat(age * Mathf.Max(1f, duration * .69f) + g.Delay, 1f);
                float spread = .66f + plume * .32f;
                var at = Radial(g.Angle + plume * (form == Form.Venom && i % 2 == 0 ? -.38f : .28f)) * (radius * spread * g.Spread);
                Glow(at + Vector3.up * (.26f + plume * g.Height * 1.38f), .66f + plume * .41f, .47f + plume * .21f,
                    Alpha(Color.Lerp(shade, tint, .42f), opacity * .59f * Mathf.Sin(plume * Mathf.PI)));
                if (i < 9 && form != Form.Venom)
                {
                    float height = (.25f + .53f * g.Height) * Mathf.SmoothStep(0f, 1f, age * 5f);
                    var foot = Radial(g.Angle) * (radius * .76f * g.Spread);
                    var crown = foot + Vector3.up * height;
                    Shard(foot, Vector3.up * height, .07f, Alpha(Light(shade, .46f), opacity));
                    Rock(crown, .25f + g.Height * .1f, g.Turn, Alpha(shade, opacity));
                    Glow(crown, .37f, .23f, Alpha(Light(shade, .41f), opacity * .48f));
                }
            }
        }

        private void Grove(float age, float opacity)
        {
            bool spring = form == Form.Spring || form == Form.Seed;
            bool bramble = form == Form.Bramble || form == Form.Briars;
            Color forest = bramble ? Color.Lerp(new Color(.47f, .62f, .23f), tint, .32f) : new Color(.31f, .67f, .40f);
            Color blossom = form == Form.Seed ? new Color(1f, .63f, .38f) : new Color(1f, .93f, .52f);
            Surface(radius * 1.18f, Alpha(forest, opacity * (spring ? .44f : .40f)));
            if (spring && pulse)
                Breaker(radius * (.23f + .74f * Rise(age)), .55f, .15f, age, Alpha(new Color(.60f, .99f, .73f), opacity * .70f));
            for (int i = 0; i < (spring ? 23 : 21); i++)
            {
                var g = grains[i];
                float t = Mathf.Clamp01((age - g.Delay * .63f) * 1.4f);
                var direction = Radial(g.Angle);
                var side = Radial(g.Angle + 1.57f);
                var foot = direction * (radius * (.22f + .71f * g.Spread));
                if (bramble)
                {
                    float length = (.44f + g.Height * .83f) * Rise(t);
                    Shard(foot, Vector3.up * length - direction * (.31f + g.Height * .21f), (.10f + g.Height * .16f) * Rise(t),
                        Alpha(Color.Lerp(new Color(.27f, .20f, .09f), forest, g.Height * .73f), opacity));
                    Leaf(foot + Vector3.up * length * .53f, (direction * .45f + Vector3.up * .26f) * Rise(t),
                        side * .15f, Alpha(forest, opacity * .93f));
                    continue;
                }
                float lift = spring ? Rise(t) * (.28f + g.Height * .53f) : Mathf.Sin(t * Mathf.PI) * g.Height * 1.8f;
                var at = foot + Vector3.up * lift;
                if (spring)
                {
                    Shard(foot, Vector3.up * lift, .055f, Alpha(forest, opacity));
                    for (int petal = 0; petal < 5; petal++)
                    {
                        float angle = g.Angle + petal * 1.257f;
                        Leaf(at, Radial(angle) * (.26f + g.Height * .20f) * Rise(t),
                            Radial(angle + 1.57f) * .105f * Rise(t), Alpha(Color.Lerp(forest, blossom, g.Height), opacity));
                    }
                    if (i % 3 == 0) Glow(at, .45f, .34f, Alpha(blossom, opacity * .44f));
                }
                else Leaf(at, Radial(g.Angle + t * 3f) * .58f + Vector3.up * .22f, side * .16f, Alpha(forest, opacity));
            }
        }

        private void Fire(float age, float opacity)
        {
            bool solar = form == Form.Solar;
            bool phoenix = form == Form.PhoenixAsh;
            var ember = phoenix ? new Color(1f, .38f, .08f) : solar ? new Color(1f, .67f, .19f) : tint;
            var gold = new Color(1f, .91f, .52f);
            float spread = Rise(age);
            Surface(radius * (solar ? 1.18f : 1.29f), Alpha(ember, opacity * (solar ? .94f : .72f)));
            if (solar || phoenix)
                Breaker(radius * (.21f + .76f * spread), solar ? .66f : .48f, .39f,
                    age, Alpha(Light(ember, .5f), opacity));
            for (int i = 0; i < 26; i++)
            {
                var g = grains[i];
                float t = Mathf.Repeat(age * Mathf.Max(1f, duration * .81f) + g.Delay, 1f);
                var direction = Radial(g.Angle);
                var at = direction * (radius * g.Spread * (solar ? spread : .73f + t * .27f));
                at.y = (solar ? .38f : 1.72f) * t * g.Height;
                float alpha = opacity * Mathf.Sin(t * Mathf.PI);
                Glow(at, .37f + g.Height * .5f, .55f + g.Height * .43f, Alpha(ember, alpha * .65f));
                if (phoenix)
                    Leaf(at, direction * .52f + Vector3.up * .42f, Radial(g.Angle + 1.57f) * .11f, Alpha(gold, alpha));
                else
                    Fleck(at, (solar ? direction * 1.12f : Vector3.up * .68f) + Vector3.up * .31f, .14f, Alpha(Light(ember, g.Height), alpha));
            }
        }

        private void Astral(float age, float opacity)
        {
            bool water = form == Form.Moon;
            bool dream = form == Form.Dream;
            bool cosmic = form == Form.Cosmic;
            bool dominion = form == Form.Dominion;
            float theta = age * (dominion ? -2.25f : 2f);
            var tone = water ? new Color(.33f, .67f, .98f) : dream ? new Color(.85f, .53f, .98f) : tint;
            Surface(radius * 1.30f, Alpha(tone, .80f * opacity));
            for (int i = 0; i < 26; i++)
            {
                var g = grains[i];
                float orbit = g.Angle + theta * (i % 2 == 0 ? 1f : -.58f);
                var point = Radial(orbit) * (radius * (.33f + g.Spread * .62f))
                    + Vector3.up * (.095f + (water ? .18f : .74f) * (.5f + .5f * Mathf.Sin(orbit * 2f + g.Turn)));
                if (water) point.y += Mathf.Pow(.5f + .5f * Mathf.Cos(orbit * 3f), 5f) * .31f;
                var shine = Alpha(Light(tone, g.Height), opacity * .85f);
                Glow(point, .29f + g.Height * .28f, water ? .17f : .41f, shine);
                if (dominion || cosmic)
                    Fleck(point, Vector3.up * (.30f + g.Height * .45f), .11f, shine);
            }
            if (water && pulse)
                Breaker(radius * (.20f + .73f * Rise(age)), .63f, .22f, age, Alpha(Light(tone, .49f), opacity * .78f));
            if (dominion || (pulse && !water && !dream))
                Glow(Vector3.up * .56f, radius * .59f, 1.11f, Alpha(Light(tone, .40f), opacity * .59f));
        }

        private void Phoenix(float age)
        {
            Vector3 position = phoenixFlight.Advance();
            float progress = phoenixFlight.Progress;
            Vector3 heading = position - phoenixFlight.PositionAt(Mathf.Max(0f, progress - .06f));
            var forward = heading.sqrMagnitude > .001f ? heading.normalized : Vector3.forward;
            var across = Vector3.Cross(Vector3.up, forward).normalized;
            if (across.sqrMagnitude < .1f) across = Vector3.right;
            var up = Vector3.Cross(forward, across).normalized;
            var body = position - phoenixFlight.Start + Vector3.up * (Mathf.Sin(age * Mathf.PI) * 1.12f);
            float alpha = Envelope(age, .07f);
            var core = Alpha(new Color(1f, .86f, .31f), alpha);
            var blaze = Alpha(new Color(1f, .39f, .065f), alpha);
            var crimson = Alpha(new Color(.86f, .105f, .027f), alpha);
            Glow(body, 1.07f, .60f, Alpha(blaze, alpha * .65f));
            Leaf(body - forward * .50f, forward * 1.10f, across * .22f, core);
            Shard(body + forward * .40f + up * .085f, forward * .34f + up * .04f, .13f, Light(core, .53f));
            float flap = Mathf.Sin(age * 19f);
            for (int wing = -1; wing <= 1; wing += 2)
            {
                var outwards = across * wing;
                var shoulder = body + outwards * .12f;
                var elbow = body + outwards * (.60f + .11f * flap) + up * (.22f + .32f * flap) + forward * .11f;
                var wrist = body + outwards * (1.18f + .13f * flap) + up * (.37f + .59f * flap) - forward * .13f;
                var leadingEdge = Vector3.Lerp(elbow, wrist, .48f) + forward * .19f;
                var wingRoot = body - forward * .42f + outwards * .27f;
                Face(shoulder, elbow, wingRoot, core);
                Face(elbow, leadingEdge, wingRoot, blaze);
                Face(leadingEdge, wrist, wingRoot, core);
                for (int feather = 0; feather < 7; feather++)
                {
                    float step = feather / 6f;
                    var root = Vector3.Lerp(elbow, wrist, step);
                    var length = -forward * (.57f + .51f * step) + outwards * (.24f + step * .14f)
                        + up * (.09f + flap * .16f);
                    Leaf(root, length, outwards * .09f + forward * .026f, Color.Lerp(core, crimson, step * .82f));
                }
            }
            for (int i = 0; i < 15; i++)
            {
                var g = grains[i];
                float trail = Mathf.Max(0f, progress - .031f * (i + 1));
                var at = phoenixFlight.PositionAt(trail) - phoenixFlight.Start
                    + Vector3.up * Mathf.Sin(trail * Mathf.PI) * 1.12f;
                at += (across * Mathf.Sin(g.Turn) + up * Mathf.Cos(g.Turn)) * (i * .035f);
                if (i < 5) Leaf(at, -forward * (.81f - i * .1f), across * (.12f + g.Height * .06f), blaze);
                else Glow(at, .14f + g.Height * .17f, .13f + g.Height * .18f, Alpha(blaze, alpha * (1f - i * .038f)));
            }
        }
    }
}
