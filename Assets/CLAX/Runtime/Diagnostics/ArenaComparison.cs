#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace CLAX.Rendering
{
    internal enum ComparisonRoute { None, SF, SC, NF, NC }
    internal enum MusterExperiment { None, Split, Fused }

    internal static class ArenaComparison
    {
        internal static bool Enabled => true;
        internal static bool CompactEnabled => true;
        internal static bool NativeEnabled => true;
        internal static bool NativeCompactEnabled => true;

        internal static ArenaScenario.Selection Selection(ComparisonRoute route) =>
            new ArenaScenario.Selection
            {
                Route = route,
                Work = ArenaScenario.Workload.Field,
                Movement = ArenaScenario.Formation.Muster2048,
                Environment = ArenaEnvironment.Classic,
                Shot = ArenaShot.Overview,
                Look = LightingLook.Moonlit
            };

        internal static bool Fixed(ArenaScenario.Selection value) =>
            value.Work == ArenaScenario.Workload.Field &&
            value.Movement == ArenaScenario.Formation.Muster2048 &&
            value.Environment == ArenaEnvironment.Classic &&
            value.Shot == ArenaShot.Overview && value.Look == LightingLook.Moonlit;

        internal static bool Native(ComparisonRoute route) =>
            route == ComparisonRoute.NF || route == ComparisonRoute.NC;

        internal static bool Compact(ComparisonRoute route) =>
            route == ComparisonRoute.SC || route == ComparisonRoute.NC;
    }
}
#endif