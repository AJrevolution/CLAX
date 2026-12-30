using UnityEngine;
using Ages = CLAX.Rendering.ArenaFieldEvents.Ages;
using Field = CLAX.Rendering.ArenaLightingField;

namespace CLAX.Rendering
{
    internal readonly struct ArenaFieldInputs
    {
        internal readonly Vector4 Warm, WarmRGB, Cool, CoolRGB;

        internal ArenaFieldInputs(Vector4 warm, Vector4 warmRGB, Vector4 cool, Vector4 coolRGB)
        {
            Warm = warm;
            WarmRGB = warmRGB;
            Cool = cool;
            CoolRGB = coolRGB;
        }

        internal static ArenaFieldInputs Classic(Ages ages) => new ArenaFieldInputs(
            Field.Pulse(Field.Warm, ages.Warm), Field.WarmRGB,
            Field.Pulse(Field.Cool, ages.Cool), Field.CoolRGB);

        internal bool Matches(in ArenaFieldInputs other) =>
            Warm.Equals(other.Warm) && WarmRGB.Equals(other.WarmRGB) &&
            Cool.Equals(other.Cool) && CoolRGB.Equals(other.CoolRGB);
    }

    internal readonly struct ArenaSparkInputs
    {
        internal readonly Ages Ages;
        internal readonly Vector4 Warm, WarmRGB, Cool, CoolRGB;

        internal ArenaSparkInputs(Ages ages, Vector2 warmXZ, Vector4 warmRGB, Vector2 coolXZ, Vector4 coolRGB)
        {
            Ages = ages;
            bool warm = ages.Warm != ArenaFieldEvents.Inactive;
            bool cool = ages.Cool != ArenaFieldEvents.Inactive;
            Warm = warm ? new Vector4(warmXZ.x, warmXZ.y, Field.Warm.z, Field.Warm.w) : Field.Warm;
            Cool = cool ? new Vector4(coolXZ.x, coolXZ.y, Field.Cool.z, Field.Cool.w) : Field.Cool;
            WarmRGB = warm ? warmRGB : Field.WarmRGB;
            CoolRGB = cool ? coolRGB : Field.CoolRGB;
        }

        internal static ArenaSparkInputs Classic(Ages ages) => new ArenaSparkInputs(ages,
            new Vector2(Field.Warm.x, Field.Warm.y), Field.WarmRGB,
            new Vector2(Field.Cool.x, Field.Cool.y), Field.CoolRGB);

        internal bool Matches(in ArenaSparkInputs other) =>
            Ages.Warm == other.Ages.Warm && Ages.Cool == other.Ages.Cool &&
            Warm.Equals(other.Warm) && WarmRGB.Equals(other.WarmRGB) &&
            Cool.Equals(other.Cool) && CoolRGB.Equals(other.CoolRGB);
    }

    internal readonly struct ArenaLightingInputs
    {
        internal readonly Vector3 SunScale, PointScale;
        internal readonly ArenaFieldInputs Pools;
        internal readonly ArenaSparkInputs Sparks;

        internal ArenaLightingInputs(Vector3 sun, Vector3 point, ArenaFieldInputs pools, ArenaSparkInputs sparks)
        {
            SunScale = sun;
            PointScale = point;
            Pools = pools;
            Sparks = sparks;
        }

        internal static ArenaLightingInputs Classic(Ages field, Ages particles) =>
            new ArenaLightingInputs(Vector3.one, Vector3.one,
                ArenaFieldInputs.Classic(field), ArenaSparkInputs.Classic(particles));
    }
}