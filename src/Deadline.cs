#nullable enable
using System;

namespace Ft991aBackup
{
    /// <summary>
    /// Zeitgrenze unabhängig von der Uhr des PCs. Stellt Windows (oder ein Programm für den FT8-Takt) die Uhr, wartet eine Grenze aus DateTime.Now
    /// zu kurz oder im schlimmsten Fall eine Stunde; hier zählt nur die wirklich vergangene Zeit.
    /// </summary>
    public readonly struct Deadline
    {
        private readonly long end;
        private Deadline(long end) { this.end = end; }

        public static Deadline After(double milliseconds) { return new Deadline(Environment.TickCount64 + (long)Math.Ceiling(milliseconds)); }
        /// <summary>Verbleibende ms, nie unter 0.</summary>
        public int LeftMs { get { return (int)Math.Clamp(end - Environment.TickCount64, 0, int.MaxValue); } }
        public bool Passed { get { return LeftMs == 0; } }
    }
}
