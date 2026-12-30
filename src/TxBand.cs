// Sendebandbreite im Datenbetrieb (Icom „SSB-D TX bandwidth“, Kenwood „SSB-DATA Low/High Cut transmit filter“) für DXpeditionen.
#nullable enable
using System;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup
{
    public enum TxBandOutcome
    {
        /// <summary>Passt, nichts geschrieben.</summary>
        Fits,
        /// <summary>Untere Grenze gesenkt.</summary>
        Widened,
        /// <summary>Wieder wie vorher bzw. nichts zurückzustellen.</summary>
        Released,
        /// <summary>Das Gerät sendet gerade: später noch einmal.</summary>
        Busy,
        /// <summary>Nicht lesbar oder nicht übernommen.</summary>
        Failed
    }

    /// <summary>Ergebnis von LiveController.FitTxBand. Low/High = jetzt am Gerät (0 = unbekannt), Before = Klartext des Werts, der danach zurückkommt.</summary>
    public sealed class TxBandState
    {
        public readonly bool On;
        public readonly TxBandOutcome Outcome;
        public readonly int Low, High, BeforeLow;
        public TxBandState(bool on, TxBandOutcome outcome, int low = 0, int high = 0, int beforeLow = 0) { On = on; Outcome = outcome; Low = low; High = high; BeforeLow = beforeLow; }
    }

    /// <summary>
    /// Einzige Menüeinstellung, die das Programm ohne eigenen Klick darauf ändert (Entscheidung DG1MLK 2026-12-30): Mit dem Knopf „DXpedition“
    /// senkt es die untere Grenze auf 300 Hz, falls sie höher liegt, und stellt sie danach zurück. Die obere Grenze bleibt.
    /// </summary>
    public static class TxBand
    {
        /// <summary>Tiefster Ton, auf dem eine DXpedition mit Fox/Hound den R+Rapport erwartet.</summary>
        public const int NeededLow = 300;

        /// <summary>Untere und obere Grenze zum Rohwert der Einstellung; highRaw nur bei Geräten mit eigener Einstellung für die obere Grenze.</summary>
        public static (int Low, int High)? Parse(RigProfile rig, string? raw, string? highRaw = null)
        {
            if (rig.TxBandKey == null || raw == null) return null;
            string text = MenuSwitch.Text(rig, rig.TxBandKey, raw);
            if (rig.TxBandHighKey != null) return Hz(text) is { } low ? (low, Hz(highRaw == null ? "" : MenuSwitch.Text(rig, rig.TxBandHighKey, highRaw)) ?? 0) : null;
            var p = text.Split('–');
            return p.Length == 2 && Hz(p[0]) is { } from && Hz(p[1]) is { } to ? (from, to) : null;
        }

        private static int? Hz(string text) { return int.TryParse(text.Replace("Hz", "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int v) ? v : null; }

        /// <summary>Rohwert mit unterer Grenze 300 Hz und unveränderter oberer; derselbe Wert, wenn sie schon tief genug liegt; null = nicht deutbar.</summary>
        public static string? Widen(RigProfile rig, string? raw)
        {
            if (Parse(rig, raw) is not { } now) return null;
            if (now.Low <= NeededLow) return raw;
            // Icom: zweite Ziffer, Kenwood: der ganze Wert. Gesucht wird unter den Werten, die das Handbuch nennt
            return Enumerable.Range(0, 10).Select(d => raw!.Substring(0, 1) + d).FirstOrDefault(r => Parse(rig, r) is { Low: NeededLow } p && p.High == now.High);
        }
    }
}
