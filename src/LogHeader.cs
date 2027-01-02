#nullable enable
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Überschrift „PROTOKOLL“ zum Auf- und Zuklappen. Ist das Protokoll zu, steht daneben die letzte Störungsmeldung
    /// (viele Hinweise erscheinen nur im Protokoll), bis es geöffnet wird oder die Verbindung wieder da ist.
    /// </summary>
    public sealed class LogHeader : Control
    {
        private readonly ToolTip tip = new ModernTip();
        private bool open, connectionProblem;
        private string problem = "";

        public LogHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Text = L.T("PROTOKOLL");
            Font = new Font("Segoe UI Semibold", 8.5f);
            Cursor = Cursors.Hand;
            UpdateTip();
        }

        public bool Open
        {
            get { return open; }
            set { open = value; if (open) problem = ""; UpdateTip(); Invalidate(); }
        }

        /// <summary>Angezeigte Störung, leer = keine.</summary>
        public string Problem { get { return problem; } }

        /// <summary>Neue Protokollzeile; <paramref name="refused"/> = Aktion wurde abgelehnt (immer ein Hinweis).</summary>
        public void Report(string time, string text, bool refused)
        {
            if (open) return;
            bool connection = Matches(text, ConnectionTexts);
            if (refused || connection || IsProblem(text))
            {
                problem = time + "  " + text.Trim().TrimStart('⚠').Trim();
                connectionProblem = connection;
            }
            else if (connectionProblem && problem.Length > 0 && Matches(text, RecoveredTexts)) problem = "";
            else return;
            UpdateTip();
            Invalidate();
        }

        /// <summary>Störungen der Verbindung: erledigt, sobald der Live-Betrieb wieder läuft.</summary>
        private static readonly string[] ConnectionTexts =
        {
            "FEHLER: {0} ist belegt – läuft noch ein anderes CAT-Programm (WSJT-X, Log, ADMS)?",
            "Live-Betrieb: COM-Port ist belegt – läuft ein anderes CAT-Programm (WSJT-X, Log)?",
            "Live-Betrieb: kein COM-Port gefunden – ist der FT-991A per USB angeschlossen und eingeschaltet?",
            "Live-Betrieb: kein COM-Port gefunden – ist das {0} per USB angeschlossen und eingeschaltet?",
            "Live-Betrieb beendet: ",
            "Das Gerät antwortet nicht – vermutlich ausgeschaltet. Mit ⏻ oben rechts lässt es sich einschalten.",
            "Gerät nicht verbunden – bitte oben rechts „Live“ drücken.",
            "Live-Betrieb ist pausiert – zuerst oben rechts „▶ Live“ klicken."
        };

        private static readonly string[] RecoveredTexts =
        {
            "Live-Betrieb gestartet – Werte werden laufend vom Gerät gelesen.",
            "Gerät antwortet wieder – Live-Betrieb läuft."
        };

        private static readonly string[] ProblemTexts =
        {
            "FEHLER: ", " FEHLER, Gerät meldet ", " … ungültiger Eintrag", ": ungültiger Eintrag in der Datei",
            "Senden gesperrt – kein gültiges Rufzeichen eingegeben.",
            "Nicht gesendet: {0} MHz liegt nicht vollständig in einem Amateurfunkband.",
            "Zum Senden bitte in den VFO-Betrieb wechseln (das Gerät steht auf einem Speicherkanal).",
            "Das Gerät hat nicht auf Senden geschaltet (Sendesperre am Gerät?).",
            "Update fehlgeschlagen: ", "Geräte konnten nicht gespeichert werden: ", "WLAN-Einstellungen konnten nicht gespeichert werden: ",
            "Verbindung nicht vollständig eingerichtet – bitte unter ⚙ ergänzen.",
            "Der Live-Betrieb beendet sich noch (Verbindung antwortet nicht) – bitte einen Moment warten und dann erneut versuchen.",
            "Bitte warten, bis der laufende Vorgang beendet ist (oder Abbrechen).",
            "Ungültige CI-V-Adresse „{0}“ – erlaubt sind 01 bis DF (hex), z. B. {1}.",
            "Hinweis: {0} geleerte Kanäle können über CAT nicht gelöscht werden – bitte am Gerät löschen."
        };

        /// <summary>Meldung ist eine Störung oder Warnung (in der eingestellten Sprache).</summary>
        public static bool IsProblem(string text)
        {
            return text.TrimStart().StartsWith("⚠", StringComparison.Ordinal) || Matches(text, ConnectionTexts) || Matches(text, ProblemTexts);
        }

        /// <summary>Text enthält einen der Schlüssel, übersetzt und nur bis zum ersten Platzhalter.</summary>
        private static bool Matches(string text, string[] keys)
        {
            return keys.Any(k => text.Contains(RigProfiles.Brand(L.T(k)).Split('{')[0], StringComparison.Ordinal));
        }

        private void UpdateTip()
        {
            tip.SetToolTip(this, (problem.Length > 0 ? problem + "\n" : "") + (open ? L.T("Klick: Protokoll zuklappen") : L.T("Klick: Protokoll aufklappen")));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            e.Graphics.Clear(BackColor);
            // Pfeil selbst zeichnen: zu = nach rechts, auf = nach unten
            int m = Height / 2;
            var arrow = open ? new[] { new Point(Px(3), m - Px(2)), new Point(Px(12), m - Px(2)), new Point(Px(7), m + Px(3)) } : new[] { new Point(Px(5), m - Px(4)), new Point(Px(10), m), new Point(Px(5), m + Px(5)) };
            using (var br = new SolidBrush(t.Muted)) e.Graphics.FillPolygon(br, arrow);
            int left = Px(16);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(left, 0, Width - left, Height), t.Muted, flags);
            if (problem.Length == 0) return;
            int x = left + TextRenderer.MeasureText(e.Graphics, Text, Font).Width + Px(14);
            TextRenderer.DrawText(e.Graphics, "⚠  " + problem, Font, new Rectangle(x, 0, Math.Max(0, Width - x), Height), t.Warn, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }
}
