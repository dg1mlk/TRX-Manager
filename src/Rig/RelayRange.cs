#nullable enable
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Bereich der FM-Relaisausgaben eines Bandes für die feste Anzeige im Band-Scope, mit etwas Rand. Quelle: Bandpläne des DARC
    /// (2 m, August 2017: Kanäle 145,575 bis 145,7875 MHz; 70 cm, Mai 2025: 438,550 bis 439,4375 MHz). Das Gerät zeigt höchstens 1 MHz fest an.
    /// </summary>
    public sealed record RelayRange(long BandLow, long BandHigh, long LowHz, long HighHz)
    {
        public static readonly RelayRange[] All =
        {
            new(144000000, 146000000, 145560000, 145800000),
            new(430000000, 440000000, 438540000, 439450000),
        };

        /// <summary>Breiten (Hz) für den festen Ausschnitt; mehr als 1 MHz nimmt das Gerät nicht an (IC-7110, Advanced Manual S. 2-4).</summary>
        public static readonly int[] Widths = { 10000, 20000, 50000, 100000, 200000, 500000, 1000000 };

        /// <summary>Bereich zum Band dieser Frequenz; null außerhalb von 2 m und 70 cm.</summary>
        public static RelayRange? At(long hz) { return All.FirstOrDefault(r => hz >= r.BandLow && hz <= r.BandHigh); }
    }
}
