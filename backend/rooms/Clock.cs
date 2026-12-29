using System;
using System.Diagnostics;

namespace CLSR.Rooms
{
    /// <summary>
    /// Server time in Unix milliseconds. Inside one process it only moves forward, whatever happens to the computer's
    /// clock; after a restart it never starts before the last time the store has seen.
    /// </summary>
    public sealed class Clock
    {
        private readonly long started;
        private readonly Stopwatch watch = Stopwatch.StartNew();

        public Clock(long notBefore = 0) => started = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), notBefore + 1);

        public long Now => started + watch.ElapsedMilliseconds;
    }
}
