#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace CLAX.Rendering
{
    internal struct BenchmarkSettings
    {
        internal static readonly int[] Counts = { 1, 32, 67, 128, 512, 1024, 2048 };

        internal int Count;
        internal bool Ranks;
        internal bool Motion;
        internal bool Culling;
        internal bool Rigid;
        internal bool Pulses;
        internal int Tick;

        internal bool Matches(BenchmarkSettings other) =>
            Ranks == other.Ranks && Count == other.Count &&
            Motion == other.Motion && Culling == other.Culling &&
            Rigid == other.Rigid && (!Rigid || (Pulses == other.Pulses && Tick == other.Tick));

        internal string Shot(bool overview) => !overview ? "REF" : Ranks ? "WIDE" : "OVR";

        internal string ExpectedPass => Rigid
            ? (Culling ? "GpuInstancesRigidCulled" : "GpuInstancesRigid")
            : (Culling ? "GpuInstancesCulled" : "GpuInstances");

        internal string LayoutInfo => Ranks ? "Layout=Ranks1 Pitch=2 Scale=1.2" :
            Count <= 32 ? "Layout=Fit Pitch=2 Scale=1.2" :
            Count <= 128 ? "Layout=Fit Pitch=1 Scale=0.6" :
            "Layout=Fit Pitch=0.25 Scale=0.15";

        internal string Id(bool overview)
        {
            string pulse = !Rigid ? "NA" : Pulses ? "1" : "0";
            string tick = !Rigid ? "NA" : Tick < 0 ? "LIVE" : Tick.ToString("D3");
            string layout = Ranks ? "Ranks1-" : string.Empty;
            return $"{layout}N{Count:D4}-M{(Motion ? 1 : 0)}-C{(Culling ? 1 : 0)}-R{(Rigid ? 1 : 0)}" +
                   $"-P{pulse}-T{tick}-{Shot(overview)}";
        }
    }
}
#endif