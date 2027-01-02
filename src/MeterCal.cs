using System;

namespace Ft991aBackup
{
    /// <summary>Umrechnung der Rohwerte (0–255) von SM0/RM5/RM6 in S-Stufen, Watt und SWR.
    /// Tabellen wie in Hamlib (ft991.h / newcat.c) – dort als „TBC“ markiert, also Näherungswerte.
    /// Icom-Werte rechnet CivCatBridge vorher in diese Skala um (IcomMeter).</summary>
    public static class MeterCal
    {
        // {Rohwert, dB relativ zu S9}
        private static readonly int[,] Str = { { 0, -54 }, { 12, -48 }, { 27, -42 }, { 40, -36 }, { 55, -30 }, { 65, -24 }, { 80, -18 }, { 95, -12 }, { 112, -6 },
                                               { 130, 0 }, { 150, 10 }, { 172, 20 }, { 190, 30 }, { 220, 40 }, { 240, 50 }, { 255, 60 } };
        private static readonly double[,] Po = { { 0, 0 }, { 10, 0.8 }, { 50, 8 }, { 100, 26 }, { 150, 54 }, { 200, 92 }, { 250, 140 } };
        private static readonly double[,] Swr = { { 0, 1.0 }, { 12, 1.0 }, { 39, 1.35 }, { 65, 1.5 }, { 89, 2.0 }, { 242, 5.0 } };

        private static double Interp(double raw, Func<int, double> x, Func<int, double> y, int n)
        {
            if (raw <= x(0)) return y(0);
            for (int i = 1; i < n; i++)
                if (raw <= x(i)) return y(i - 1) + (y(i) - y(i - 1)) * (raw - x(i - 1)) / (x(i) - x(i - 1));
            return y(n - 1);
        }

        /// <summary>dB relativ zu S9 (S9 = 0, S0 = −54, S9+60 = 60).</summary>
        public static double SDb(int raw) { return Interp(raw, i => Str[i, 0], i => Str[i, 1], Str.GetLength(0)); }
        public static double PoWatts(int raw) { return Interp(raw, i => Po[i, 0], i => Po[i, 1], Po.GetLength(0)); }
        /// <summary>
        /// Zeigerstellung 0…1 auf der Watt-Skala bis max. Wurzelteilung wie bei Leistungsmessern üblich: unten gespreizt,
        /// damit auch 1 W von 100 W ablesbar ist.
        /// </summary>
        public static double PoPos(double watts, double max) { return Math.Min(1.03, Math.Sqrt(Math.Max(0, watts) / max)); }
        /// <summary>Beschriftete Werte der Watt-Skala.</summary>
        public static double[] PoMarks(double max)
        {
            return max <= 10 ? new[] { 0.5, 1, 2, 5, 10 } : max <= 50 ? new double[] { 1, 5, 10, 25, 50 } : max <= 75 ? new double[] { 1, 5, 10, 25, 50, 75 } : new double[] { 1, 5, 10, 25, 50, 100 };
        }
        /// <summary>ALC: Rohwert am oberen Ende des ALC-Bereichs (FT-991A-Skala). Icom und Kenwood rechnen ihr Skalenende hierauf um.</summary>
        public const int AlcFull = 64;
        /// <summary>ALC in Prozent des ALC-Bereichs, 0–100.</summary>
        public static int AlcPercent(int raw) { return (int)Math.Round(Math.Min(1, Math.Max(0, raw) / (double)AlcFull) * 100); }

        /// <summary>„0 W“, „1,2 W“ (unter 10 W mit einer Nachkommastelle), „35 W“.</summary>
        public static string WattsText(int raw)
        {
            double w = PoWatts(raw);
            return (raw <= 0 ? "0" : w < 9.95 ? w.ToString("0.0") : Math.Round(w).ToString()) + " W";
        }
        /// <summary>Wie WattsText, als Schätzung gekennzeichnet („≈ 6,1 W“): Aus dem Messinstrument des Geräts ist die Leistung nur ungefähr ablesbar.</summary>
        public static string WattsAbout(int raw) { return (raw > 0 ? "≈ " : "") + WattsText(raw); }
        /// <summary>„1,4“; ab dem Ende der Skala „mindestens 5,0“.</summary>
        public static string SwrText(double swr) { return swr >= 4.995 ? L.F("mindestens {0}", 5.0.ToString("0.0")) : swr.ToString("0.0"); }
        public static double SwrValue(int raw) { return Interp(raw, i => Swr[i, 0], i => Swr[i, 1], Swr.GetLength(0)); }

        /// <summary>Zeigerstellung 0…1: S1…S9 auf den ersten 60 %, S9…+60 dB auf den restlichen 40 %.</summary>
        public static double SPos(int raw)
        {
            double db = SDb(raw);
            if (db <= 0) return Math.Max(-0.03, (9 + db / 6 - 1) / 8 * 0.6);
            return 0.6 + db / 60 * 0.4;
        }

        public static string SText(int raw)
        {
            double db = SDb(raw);
            if (db <= 0) return "S" + Math.Max(0, (int)Math.Round(9 + db / 6));
            return "S9+" + (int)(Math.Round(db / 10) * 10);
        }

        /// <summary>
        /// Ungefährer Empfangspegel in dBm, nur aus dem S-Meter: S9 = −73 dBm bis 30 MHz, −93 dBm darüber (IARU), 6 dB je S-Stufe.
        /// Vorverstärker und Abschwächer werden bewusst nicht eingerechnet: deren Werte sind für die Geräte nicht belegt
        /// (Entscheidung DG1MLK 2026-12-27). Die Zahl gilt also für die Stellung, die am Gerät gerade eingeschaltet ist.
        /// </summary>
        public static double Dbm(int raw, long freqHz)
        {
            double s9 = freqHz > 30000000 ? -93 : -73;
            return s9 + SDb(raw);
        }

        /// <summary>„≈ −95 dBm“ (mit echtem Minuszeichen).</summary>
        public static string DbmText(double dbm)
        {
            int v = (int)Math.Round(dbm);
            return "≈ " + (v < 0 ? "−" + (-v) : v.ToString()) + " dBm";
        }

        /// <summary>Kürzel der eingeschalteten Stufen über der Anzeige: „AMP1“, „AMP2“, „ATT“, „AMP1 · ATT“ (TS-590S: „PRE“); leer, wenn keine an ist.
        /// Nur zur Information – in die dBm-Zahl wird nichts eingerechnet.</summary>
        public static string GainMark(int amp, int att)
        {
            string a = amp > 0 ? RigProfiles.Current.AmpMark(amp) : "";
            if (att == 1) a = a.Length > 0 ? a + " · ATT" : "ATT";
            return a;
        }

        /// <summary>Umkehrung: Rohwert 0–255 zu einem Wert der Tabelle (für Geräte mit anderer Skala, z. B. Icom).</summary>
        private static int Inverse(double v, Func<int, double> x, Func<int, double> y, int n)
        {
            if (v <= y(0)) return (int)x(0);
            for (int i = 1; i < n; i++)
                if (v <= y(i)) return (int)Math.Round(x(i - 1) + (x(i) - x(i - 1)) * (v - y(i - 1)) / (y(i) - y(i - 1)));
            return (int)x(n - 1);
        }

        /// <summary>Rohwert (FT-991A-Skala) zu dB relativ zu S9.</summary>
        public static int RawFromSDb(double db) { return Inverse(db, i => Str[i, 0], i => Str[i, 1], Str.GetLength(0)); }
        /// <summary>Rohwert (FT-991A-Skala) zu einer Leistung in Watt.</summary>
        public static int RawFromWatts(double w) { return Inverse(w, i => (int)Po[i, 0], i => Po[i, 1], Po.GetLength(0)); }
        /// <summary>Rohwert (FT-991A-Skala) zu einem SWR.</summary>
        public static int RawFromSwr(double swr) { return Inverse(swr, i => (int)Swr[i, 0], i => Swr[i, 1], Swr.GetLength(0)); }
    }
}
