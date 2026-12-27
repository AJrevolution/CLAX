using System;

namespace CLAX.Rendering
{
    [Flags]
    internal enum FieldCommand : byte
    {
        None = 0,
        Warm = 1,
        Cool = 2,
        Replay = 4
    }

    internal sealed class ArenaFieldEvents
    {
        internal const int Rate = 30;
        internal const int Duration = 30;
        internal const int EndTick = 180;
        internal const int Inactive = -1;

        internal readonly struct Ages
        {
            internal readonly int Warm;
            internal readonly int Cool;

            internal Ages(int warm, int cool)
            {
                Warm = warm;
                Cool = cool;
            }

            internal bool Quiet => Warm == Inactive && Cool == Inactive;
        }

        private enum Playback { Idle, Manual, Replay }

        private static readonly Ages Dark = new Ages(Inactive, Inactive);
        private Playback _mode;
        private FieldCommand _pending;
        private long _warmStart = Inactive;
        private long _coolStart = Inactive;
        private double _origin;
        private double _lastTime;
        private bool _hasTime;
        private int _frame;
        private bool _hasFrame;

        internal Ages Current { get; private set; } = Dark;
        internal bool HasSample(int frame) => _hasFrame && _frame == frame;

        internal void Queue(FieldCommand command)
        {
            _pending |= command & (FieldCommand.Warm | FieldCommand.Cool | FieldCommand.Replay);
        }

        internal void ClearPending() => _pending = FieldCommand.None;

        internal void Reset()
        {
            _pending = FieldCommand.None;
            _hasTime = false;
            _hasFrame = false;
            Stop();
        }

        private void Stop()
        {
            _mode = Playback.Idle;
            _warmStart = _coolStart = Inactive;
            Current = Dark;
        }

        private static int Age(long tick, long start)
        {
            if (start == Inactive || tick < start)
                return Inactive;

            long age = tick - start;
            return age < Duration ? (int)age : Inactive;
        }

        private static Ages Evaluate(long tick, long warm, long cool) =>
            new Ages(Age(tick, warm), Age(tick, cool));

        internal static Ages ReplayAt(long tick)
        {
            if (tick < 0 || tick >= EndTick)
                return Dark;

            // Resolve the latest start directly, including across skipped ticks.
            if (tick >= 120)
                return Evaluate(tick, 120, 120);

            long warm = tick >= 15 ? 15 : Inactive;
            long cool = tick >= 30 ? 30 : Inactive;
            if (tick >= 75)
                warm = tick >= 84 ? 84 : 75;
            return Evaluate(tick, warm, cool);
        }

        internal Ages Sample(int frame, double now)
        {
            if (HasSample(frame))
                return Current;

            _hasFrame = true;
            _frame = frame;
            FieldCommand commands = _pending;
            _pending = FieldCommand.None;

            if (double.IsNaN(now) || double.IsInfinity(now) || (_hasTime && now < _lastTime))
            {
                Stop();
                _hasTime = false;
                return Current;
            }

            _lastTime = now;
            _hasTime = true;
            if ((commands & FieldCommand.Replay) != 0)
            {
                Stop();
                _origin = now;
                _mode = Playback.Replay;
                return Current;
            }

            double elapsed = _mode == Playback.Idle ? 0.0 : Math.Max(0.0, now - _origin);
            double ticks = Math.Floor(elapsed * Rate);
            if (ticks >= long.MaxValue)
            {
                Stop();
                return Current;
            }

            long tick = (long)ticks;
            if (commands != FieldCommand.None)
            {
                if (_mode != Playback.Manual || Evaluate(tick, _warmStart, _coolStart).Quiet)
                {
                    Stop();
                    _mode = Playback.Manual;
                    _origin = now;
                    tick = 0;
                }

                if ((commands & FieldCommand.Warm) != 0)
                    _warmStart = tick;
                if ((commands & FieldCommand.Cool) != 0)
                    _coolStart = tick;
            }

            if (_mode == Playback.Replay)
            {
                if (tick >= EndTick)
                    Stop();
                else
                    Current = ReplayAt(tick);
            }
            else if (_mode == Playback.Manual)
            {
                Current = Evaluate(tick, _warmStart, _coolStart);
                if (Current.Quiet)
                    Stop();
            }

            return Current;
        }
    }
}