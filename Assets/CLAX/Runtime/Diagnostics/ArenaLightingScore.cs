#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;
using Ages = CLAX.Rendering.ArenaFieldEvents.Ages;
using Field = CLAX.Rendering.ArenaLightingField;

namespace CLAX.Rendering
{
    internal enum LightingLook { Classic = 0, Foundry = 1, Moonlit = 2, FinalRound = 3 }

    internal static class ArenaLightingScore
    {
        internal const int Revision = 1;
        private static readonly Ages Idle = new Ages(ArenaFieldEvents.Inactive, ArenaFieldEvents.Inactive);
        private static readonly Vector4 Gold = new Vector4(0.95f, 0.69f, 0.31f, 0f);

        internal static bool Valid(LightingLook look) => (uint)look <= (uint)LightingLook.FinalRound;

        internal static string Label(LightingLook look) => look switch
        {
            LightingLook.Classic => "Classic",
            LightingLook.Foundry => "Foundry",
            LightingLook.Moonlit => "Moonlit",
            LightingLook.FinalRound => "Final Round",
            _ => "Unavailable"
        };

        private readonly struct Palette
        {
            internal readonly Vector4 A, B;
            internal readonly float Peak;
            internal readonly Vector3 Sun, Point;

            internal Palette(Vector4 a, Vector4 b, float peak, Vector3 sun, Vector3 point)
            {
                A = a;
                B = b;
                Peak = peak;
                Sun = sun;
                Point = point;
            }
        }

        private static Palette Colours(LightingLook look) => look switch
        {
            LightingLook.Foundry => new Palette(
                new Vector4(0.98f, 0.32f, 0.045f, 0f), new Vector4(0.055f, 0.68f, 0.52f, 0f), 3.6f,
                new Vector3(1f, 0.85f, 0.69f), new Vector3(1.35f, 0.78f, 0.50f)),
            LightingLook.Moonlit => new Palette(
                new Vector4(0.24f, 0.50f, 0.94f, 0f), new Vector4(0.60f, 0.29f, 0.86f, 0f), 2.55f,
                new Vector3(0.61f, 0.72f, 0.94f), new Vector3(0.66f, 0.83f, 1.05f)),
            LightingLook.FinalRound => new Palette(
                new Vector4(0.93f, 0.06f, 0.10f, 0f), new Vector4(0.015f, 0.73f, 0.90f, 0f), 3f,
                new Vector3(0.86f, 0.84f, 0.89f), new Vector3(0.90f, 0.83f, 0.85f)),
            _ => throw new ArgumentOutOfRangeException(nameof(look))
        };

        private readonly struct Path
        {
            internal readonly Vector2 Start, End;
            internal readonly int Ticks;

            internal Path(float x0, float z0, float x1, float z1, int ticks)
            {
                Start = new Vector2(x0, z0);
                End = new Vector2(x1, z1);
                Ticks = ticks;
            }
        }

        private static Path Route(LightingLook look, int cue, bool bankB)
        {
            float side = bankB ? 1f : -1f;
            switch (look)
            {
                case LightingLook.Foundry:
                    return cue == 120
                        ? new Path(4f * side, -1.5f, side, 0f, 16)
                        : new Path(7f * side, 1.5f * side, 2f * side, -1.5f * side, 16);
                case LightingLook.Moonlit:
                    return cue == 120
                        ? new Path(3f * side, -1.5f, -3f * side, 1.5f, 22)
                        : new Path(4f * side, -2f, -3f * side, 2f, 22);
                case LightingLook.FinalRound:
                    if (cue == 120) return new Path(2f * side, -1f, 0f, 0f, 6);
                    if (cue == 75) return new Path(-3f, -1.5f, -4f, -1.5f, 8);
                    if (cue == 84) return new Path(-4f, -1.5f, -1f, 1f, 12);
                    return new Path(5f * side, 1.5f, side, -1.5f, 12);
                default:
                    throw new ArgumentOutOfRangeException(nameof(look));
            }
        }

        private static bool Active(int age)
        {
            if (age == ArenaFieldEvents.Inactive) return false;
            if ((uint)age >= ArenaFieldEvents.Duration)
                throw new ArgumentOutOfRangeException(nameof(age));
            return true;
        }

        private static void Pool(LightingLook look, int tick, int age, bool bankB, float peak,
            Vector4 colour, out Vector4 source, out Vector4 rgb)
        {
            if (!Active(age))
            {
                source = Field.Pulse(bankB ? Field.Cool : Field.Warm, ArenaFieldEvents.Inactive);
                rgb = bankB ? Field.CoolRGB : Field.WarmRGB;
                return;
            }

            int cue = tick - age;
            Path path = Route(look, cue, bankB);
            float u = Mathf.Clamp01(age / (float)path.Ticks);
            Vector2 centre = Vector2.Lerp(path.Start, path.End, u * u * (3f - 2f * u));
            float radius = 1f + (peak - 1f) * Mathf.Min(1f, age / 6f);
            float intensity = Mathf.Min(1f, (ArenaFieldEvents.Duration - age) / 24f);
            rgb = colour;
            if (look == LightingLook.FinalRound && cue == 120)
            {
                intensity *= 0.46f;
                float mix = Mathf.Clamp01(1f - Mathf.Abs(age - 6) / 4f);
                rgb = Vector4.Lerp(colour, Gold, mix);
            }
            source = new Vector4(centre.x, centre.y, radius, intensity);
        }

        private static Vector2 Launch(LightingLook look, int tick, int age, bool bankB) =>
            Active(age) ? Route(look, tick - age, bankB).Start : Vector2.zero;

        internal static ArenaLightingInputs Evaluate(in ArenaScenario.Sample sample)
        {
            if (!sample.Playback)
                return ArenaLightingInputs.Classic(Idle, Idle);

            LightingLook look = sample.Run.Look;
            Ages field = sample.Field;
            Ages particles = sample.Particles;
            if (look == LightingLook.Classic)
                return ArenaLightingInputs.Classic(field, particles);

            Palette palette = Colours(look);
            int tick = sample.Local;
            Pool(look, tick, field.Warm, false, palette.Peak, palette.A, out var a, out var aRGB);
            Pool(look, tick, field.Cool, true, palette.Peak, palette.B, out var b, out var bRGB);

            // A spark keeps its launch colour even when the pools meet.
            var sparks = new ArenaSparkInputs(particles,
                Launch(look, tick, particles.Warm, false), palette.A,
                Launch(look, tick, particles.Cool, true), palette.B);
            return new ArenaLightingInputs(palette.Sun, palette.Point,
                new ArenaFieldInputs(a, aRGB, b, bRGB), sparks);
        }
    }
}
#endif