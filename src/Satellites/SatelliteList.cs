#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Eine Aussendung eines Satelliten: Empfangsbereich in Hz (bei FM eine einzelne Frequenz), dazu der Sendeweg (null = keiner für Sprechfunk).
    /// Report: Bezeichnung in den Empfangsmeldungen von status.amsat.org.
    /// </summary>
    internal sealed record SatChannel(string Name, string Mode, long Low, long High, SatUplink? Up, string Report)
    {
        internal bool Linear => High > Low;
        internal long Middle => (Low + High) / 2;
        internal bool Receivable => RigProfiles.Current.InRxRange(Low) && RigProfiles.Current.InRxRange(High);
    }

    internal sealed record Satellite(string Name, int Norad, string Note, params SatChannel[] Channels)
    {
        internal bool Fm => Channels.Any(c => c.Mode == "FM");
        internal bool Ssb => Channels.Any(c => c.Mode != "FM");
    }

    /// <summary>
    /// Amateurfunksatelliten mit Umsetzer für 10 m, 2 m und 70 cm. Frequenzen: AMSAT, „FM Satellites“ (17.12.2026) und „Live Linear Satellites“,
    /// ISS: ARISS, SSTV: amsat-uk.org (437,550 MHz seit Oktober 2026, davor 145,800 MHz). Stand 02.01.2027.
    /// Sendeweg von denselben Seiten; AO-91 (Ton) nach work-sat.com, SO-132 (USB hinauf, FM herunter) nach AMSAT-EA und SatNOGS.
    /// </summary>
    internal static class SatelliteList
    {
        private static SatChannel Fm(double rx, SatUplink? up, string report, string name = "FM") => new(name, "FM", Hz(rx), Hz(rx), up, report);
        private static SatChannel Ssb(double low, double high, SatUplink up, string report, string name = "SSB/CW") => new(name, "USB", Hz(low), Hz(high), up, report);
        /// <summary>Sendeweg eines FM-Umsetzers; Töne in Hz, 0 = keiner.</summary>
        private static SatUplink Up(double mhz, double tone = 0, double arm = 0, string mode = "FM") => new(Hz(mhz), Hz(mhz), mode, (int)Math.Round(tone * 10), (int)Math.Round(arm * 10));
        /// <summary>Linearer Umsetzer: LSB hinauf kommt als USB herunter (kehrt um), USB bleibt USB.</summary>
        private static SatUplink Band(double low, double high, string mode = "LSB") => new(Hz(low), Hz(high), mode, 0, 0);
        private static long Hz(double mhz) => (long)Math.Round(mhz * 1e6);

        internal const string Sunlight = "nur bei Sonnenlicht auf dem Satelliten", Scheduled = "nur zeitweise eingeschaltet", Unsure = "unregelmäßig in Betrieb",
            Modes = "nur bei Sonnenlicht, Mode A/B im Wechsel";

        internal static readonly Satellite[] All =
        {
            new("ISS", 25544, Scheduled,
                Fm(437.800, Up(145.990, 67), "ISS_[FM]", "FM-Umsetzer"),
                Fm(437.550, null, "ISS_[SSTV]", "SSTV 70 cm"),
                Fm(145.800, null, "ISS_[Crew]", "Sprechfunk, SSTV 2 m"),
                Fm(437.825, null, "ISS_[UHF_Digi]", "APRS 70 cm")),
            new("SO-50", 27607, "", Fm(436.795, Up(145.850, 67, 74.4), "SO-50_[FM]")),
            new("AO-123", 61781, "", Fm(435.400, Up(145.850, 67), "AO-123_[FM]")),
            new("SO-131", 101101, "", Fm(436.888, Up(145.925), "SO-131_[V/u_FM]")),
            new("SO-132", 101102, "", Fm(436.665, Up(29.472, mode: "USB"), "SO-132_[A/u_FM]")),
            new("AO-91", 43017, Sunlight, Fm(145.960, Up(435.250, 67), "AO-91_[FM]")),
            new("IO-86", 40931, Scheduled, Fm(435.880, Up(145.880, 88.5), "IO-86_[FM]")),
            new("PO-101", 43678, Unsure, Fm(145.900, Up(437.500, 141.3), "PO-101_[FM]")),
            new("RS95S", 67291, Unsure, Fm(436.950, Up(145.920, 67), "RS95S_[FM]")),
            new("CAS-3H", 40908, Unsure, Fm(437.200, Up(144.350), "CAS-3H_[FM]")),
            new("RS-44", 44909, "", Ssb(435.610, 435.670, Band(145.935, 145.995), "RS-44_[V/u]")),
            new("JO-97", 43803, "", Ssb(145.855, 145.875, Band(435.100, 435.120), "JO-97_[U/v]")),
            new("AO-7", 7530, Modes,
                Ssb(145.925, 145.975, Band(432.125, 432.175), "AO-7_[U/v]", "Mode B, 2 m"),
                Ssb(29.400, 29.500, Band(145.850, 145.950, "USB"), "AO-7_[V/a]", "Mode A, 10 m")),
            new("AO-73", 39444, "", Ssb(145.950, 145.970, Band(435.130, 435.150), "AO-73_[U/v]")),
            new("FO-29", 24278, Scheduled, Ssb(435.800, 435.900, Band(145.900, 146.000), "FO-29_[V/u]"))
        };

        internal static readonly Dictionary<int, Satellite> ByNorad = All.ToDictionary(s => s.Norad);
    }
}
