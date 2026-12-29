using System;

namespace Ft991aBackup
{
    /// <summary>
    /// Icom-Messwerte (CI-V 15 xx, 0000–0255) in die Skala umrechnen, mit der das Programm arbeitet (FT-991A-Rohwerte, MeterCal).
    /// Eckwerte laut IC-7300 Full Manual / IC-705 CI-V Reference Guide:
    /// S-Meter 0000 = S0, 0120 = S9, 0241 = S9+60 dB; Po 0143 = 50 %, 0213 = 100 %; SWR 0048 = 1,5, 0080 = 2,0, 0120 = 3,0; ALC 0120 = Maximum.
    /// </summary>
    public static class IcomMeter
    {
        private static double Lin(double raw, double[,] t)
        {
            int n = t.GetLength(0);
            if (raw <= t[0, 0]) return t[0, 1];
            for (int i = 1; i < n; i++)
                if (raw <= t[i, 0]) return t[i - 1, 1] + (t[i, 1] - t[i - 1, 1]) * (raw - t[i - 1, 0]) / (t[i, 0] - t[i - 1, 0]);
            // über dem letzten Eckwert mit der Steigung des letzten Abschnitts weiter
            return t[n - 1, 1] + (t[n - 1, 1] - t[n - 2, 1]) * (raw - t[n - 1, 0]) / (t[n - 1, 0] - t[n - 2, 0]);
        }

        private static readonly double[,] S = { { 0, -54 }, { 120, 0 }, { 241, 60 } };
        // Im Handbuch stehen nur 0 = 0 %, 143 = 50 %, 213 = 100 %. Dazwischen Messwerte vom IC-7300 (100 W, also W = %) aus Hamlib,
        // rigs/icom/ic7300.c, IC7300_RFPOWER_METER_CAL. Geradlinig verbunden wäre die Anzeige unten rund 50 % zu hoch (DG1MLK 2026-12-29:
        // 9,1 W bei eingestellten 7 W). Für IC-7110 und IC-705 übernommen, weil die Handbuchwerte gleich sind; dort nicht nachgemessen.
        private static readonly double[,] Po = { { 0, 0 }, { 21, 5 }, { 43, 10 }, { 65, 15 }, { 83, 20 }, { 95, 25 }, { 105, 30 }, { 114, 35 }, { 124, 40 },
                                                 { 143, 50 }, { 183, 75 }, { 213, 100 }, { 255, 120 } };
        private static readonly double[,] Swr = { { 0, 1.0 }, { 48, 1.5 }, { 80, 2.0 }, { 120, 3.0 } };

        /// <summary>dB relativ zu S9.</summary>
        public static double SDb(int raw) { return Math.Min(60, Lin(raw, S)); }
        /// <summary>Sendeleistung in Prozent der Höchstleistung.</summary>
        public static double PoPercent(int raw) { return Math.Max(0, Lin(raw, Po)); }
        public static double SwrValue(int raw) { return Lin(raw, Swr); }

        /// <summary>S-Meter: Icom-Rohwert → Rohwert der Programmskala (S9 = 130).</summary>
        public static int SRaw(int raw) { return MeterCal.RawFromSDb(SDb(raw)); }
        /// <summary>Po: Icom-Rohwert → Rohwert der Programmskala, über die Höchstleistung des Geräts in Watt. 0 nur, wenn das Gerät wirklich 0 meldet.</summary>
        public static int PoRaw(int raw, double maxWatts) { return raw <= 0 ? 0 : Math.Max(1, MeterCal.RawFromWatts(PoPercent(raw) / 100.0 * maxWatts)); }
        public static int SwrRaw(int raw) { return MeterCal.RawFromSwr(SwrValue(raw)); }
        /// <summary>ALC: Icom 0000–0120 (Maximum) → 0–MeterCal.AlcFull.</summary>
        public static int AlcRaw(int raw) { return Math.Min(MeterCal.AlcFull, (int)Math.Round(raw * MeterCal.AlcFull / 120.0)); }
    }
}
