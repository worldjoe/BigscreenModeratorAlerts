using System;
using System.Diagnostics;

namespace BigscreenModeratorAlerts
{
    internal sealed class ImportRequestPacer
    {
        private readonly Func<double> now;
        private double? nextRequest;

        public ImportRequestPacer() : this(() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency) { }

        internal ImportRequestPacer(Func<double> now) => this.now = now;

        public double RemainingSeconds() => nextRequest.HasValue ? Math.Max(0, nextRequest.Value - now()) : 0;

        public void RequestCompleted() => nextRequest = now() + 10;
    }
}
