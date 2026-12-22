#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace CLAX.Rendering
{
    internal struct BenchmarkSettings
    {
        internal static readonly int[] Counts = { 1, 32, 67, 128, 512, 1024, 2048 };

        internal int Count;
        internal bool Motion;
        internal bool Culling;
        internal bool Rigid;
        internal bool Pulses;
        internal int Tick;

        internal bool Matches(BenchmarkSettings other) =>
            Count == other.Count && Motion == other.Motion && Culling == other.Culling &&
            Rigid == other.Rigid && (!Rigid || (Pulses == other.Pulses && Tick == other.Tick));

        internal string Id(bool overview)
        {
            string pulse = !Rigid ? "NA" : Pulses ? "1" : "0";
            string tick = !Rigid ? "NA" : Tick < 0 ? "LIVE" : Tick.ToString("D3");
            return $"N{Count:D4}-M{(Motion ? 1 : 0)}-C{(Culling ? 1 : 0)}-R{(Rigid ? 1 : 0)}" +
                   $"-P{pulse}-T{tick}-{(overview ? "OVR" : "REF")}";
        }
    }
}
#endif