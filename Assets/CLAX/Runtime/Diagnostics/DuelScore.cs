#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using Ages = CLAX.Rendering.ArenaFieldEvents.Ages;

namespace CLAX.Rendering
{
    internal static class DuelScore
    {
        internal const int Revision = 1;

        private static float Smooth(float u)
        {
            float v = Mathf.Clamp01(u);
            return v * v * (3f - 2f * v);
        }

        private static float Beat(int tick, int a, int b, int c, int d) =>
            Smooth((tick - a) / (float)(b - a)) * (1f - Smooth((tick - c) / (float)(d - c)));

        // XY = left travel and degrees. ZW = right travel and degrees.
        internal static Vector4 Rank(int tick, int rank)
        {
            if (tick < 0 || tick >= ArenaFieldEvents.EndTick || rank < 0 || rank >= 4)
                return Vector4.zero;

            int q = tick - 2 * rank;
            int p = tick - rank;
            float brace = Beat(q, 10, 15, 21, 34);
            float answer = Beat(q, 25, 32, 41, 54);
            float feint = Beat(p, 71, 75, 76, 81);
            float strike = Beat(p, 81, 86, 91, 105);
            float guard = Beat(p, 81, 88, 92, 107);
            float face = 20f * Beat(p, 111, 120, 135, 159);
            float drive = 0.38f * Beat(p, 114, 123, 132, 156);

            return new Vector4(
                -0.08f * brace + 0.13f * feint + 0.30f * strike + drive,
                12f * brace + 7f * feint + 16f * strike + face,
                0.24f * answer - 0.08f * guard + drive,
                14f * answer + 10f * guard + face) * (1f - 0.10f * rank);
        }

        internal static float Rise(int tick, int section, Ages field)
        {
            if (tick < 15 || tick >= 150 || section < 0 || section >= 8)
                return 0f;

            bool left = section < 4;
            int k = left ? 3 - section : section - 4;
            int w = field.Warm;
            int c = field.Cool;
            if (tick >= 120)
                return w >= 0 && w == c ? 0.18f * Beat(w - 3 * k, 0, 5, 9, 19) : 0f;
            if (!left)
                return tick >= 30 && tick < 60 && c >= 0 ? 0.11f * Beat(c - 2 * k, 0, 4, 7, 16) : 0f;
            if (w < 0)
                return 0f;
            if (tick < 45)
                return 0.09f * Beat(w - 2 * k, 0, 4, 7, 16);
            if (tick >= 75 && tick < 84 && k < 2)
                return 0.06f * Beat(w - k, 0, 2, 3, 7);
            if (tick >= 84 && tick < 114)
                return 0.13f * Beat(w - 2 * k, 0, 3, 6, 15);
            return 0f;
        }

        internal static void Crowd(ArenaScenario.Sample? candidate, out Vector4 left, out Vector4 right)
        {
            left = right = Vector4.zero;
            if (!candidate.HasValue)
                return;

            ArenaScenario.Sample s = candidate.Value;
            if (!s.Moves || !s.Run.Wave || s.Field.Quiet)
                return;

            for (int i = 0; i < 4; i++)
            {
                left[i] = Rise(s.Local, i, s.Field);
                right[i] = Rise(s.Local, i + 4, s.Field);
            }
        }
    }
}
#endif