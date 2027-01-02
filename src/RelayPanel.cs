// Live-Betrieb, Zeile „Einstellen“ rechts: welches Relais zu hören ist (CW-Kennung), wo es steht, wie weit und in welcher Richtung.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>Was das Feld zeigt. Gehört, unsicher und nur vermutet müssen auf einen Blick zu unterscheiden sein.</summary>
    internal sealed record RelayView(RelayView.Sign Kind, string Call, string Place = "", string Path = "", string Status = "", bool FromList = false)
    {
        internal enum Sign { Heard, Unsure, Expected, Note }

        private const double NearKm = 150;

        /// <summary>null = nichts zu zeigen. listed null = Liste (noch) nicht da. listening false = es kommt kein Ton an.</summary>
        internal static RelayView? Of(RelayVerdict? heard, IReadOnlyList<Relay>? listed, bool failed, (Relay Relay, DateTime Day)? remembered, bool listening)
        {
            if (heard != null)
            {
                var relay = listed?.FirstOrDefault(r => r.Call == heard.Call) ?? (remembered is { } m && m.Relay.Call == heard.Call ? m.Relay : null);
                string place = relay?.Place ?? (listed is { Count: > 0 } ? L.T("steht nicht in der Relaisliste") : "");
                if (!heard.Sure) return new RelayView(Sign.Unsure, heard.Call + "?", place, "", L.T("undeutlich gehört, wartet auf die nächste Kennung"), relay != null);
                string time = heard.LastUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
                return new RelayView(Sign.Heard, heard.Call, place, Where(relay), heard.Count > 1 ? L.F("Kennung gehört um {0}, {1}-mal", time, heard.Count) : L.F("Kennung gehört um {0}", time), relay != null);
            }
            if (remembered is { } known)
                return new RelayView(Sign.Expected, known.Relay.Call, known.Relay.Place, Where(known.Relay), L.F("hier zuletzt am {0} gehört", known.Day.ToString("d", CultureInfo.CurrentCulture)), known.Relay.Place.Length > 0);
            string wait = listening ? L.T("Kennung noch nicht gehört") : L.T("kein Ton am PC, Kennung nicht lesbar");
            if (listed == null) return failed ? new RelayView(Sign.Note, "", L.T("Relaisliste nicht erreichbar"), "", wait) : null;
            if (listed.Count == 0) return null;                 // keine Relaisfrequenz
            if (listed.Count == 1) return new RelayView(Sign.Expected, listed[0].Call, listed[0].Place, Where(listed[0]), L.T("laut Liste") + " · " + wait, true);
            var near = listed.Select(r => (Relay: r, Km: r.Path(out double km, out _) ? km : double.MaxValue)).MinBy(r => r.Km);
            return near.Km <= NearKm ? new RelayView(Sign.Expected, near.Relay.Call, near.Relay.Place, Where(near.Relay), L.F("eines von {0} laut Liste", listed.Count) + " · " + wait, true)
                : new RelayView(Sign.Note, "", L.F("{0} Relais laut Liste", listed.Count), "", wait, true);
        }

        /// <summary>„etwa 91 km · 207° SSW“; ungefähr, weil die Liste nur die Mitte des Locators kennt.</summary>
        internal static string Where(Relay? relay)
        {
            if (relay == null || !relay.Path(out double km, out double deg)) return "";
            return L.F("etwa {0} km", Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture)) + (km < 1 ? "" : " · " + Math.Round(deg) % 360 + "° " + Compass(deg));
        }

        internal static string Compass(double deg)
        {
            string name = new[] { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" }[(int)Math.Round(deg / 22.5) % 16];
            return L.Code == "de" ? name.Replace('E', 'O') : L.Code == "en" ? name : name.Replace('W', 'O');
        }
    }

    internal sealed class RelayPanel : Control
    {
        internal static readonly int MinWidth = Px(300), RowHeight = Px(42);
        /// <summary>So lange nach dem Senden darf noch die Sendefrequenz gemeldet werden.</summary>
        private const int SettleMs = 1500;
        private const int StableMs = 2500;                      // so lange muss die Frequenz stehen, bevor 12db.de gefragt wird
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

        /// <summary>Setzt das Hauptfenster: Toneingang wie im Reiter Digital. Ohne ihn (Selbsttest, Bildschirmfoto) wird weder gehört noch abgefragt.</summary>
        internal Func<AudioInputDevice?>? AudioInput;
        /// <summary>false = kein echtes Gerät (Simulation).</summary>
        internal Func<bool> Real = () => true;
        internal event Action? Changed;

        private readonly RelayDirectory directory;
        private readonly HeardRelays memory;
        private readonly string settingFile;
        private readonly RelayListener listener = new();
        private readonly RelayEvidence evidence = new();
        private readonly Timer tick = new() { Interval = 500 };
        private readonly ModernTip tip = new();
        private readonly ContextMenuStrip menu = new() { Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable()) };
        private readonly Font callFont = new("Bahnschrift SemiBold", 13f), placeFont = new("Segoe UI", 10f), smallFont = new("Segoe UI", 8.5f);
        private long hz;
        private bool fm, sending, on = true;
        private long since;
        private DateTime nextInput;
        private (Relay Relay, DateTime Day)? remembered;
        private string savedCall = "";
        private long lastSent, sentHz;                          // zuletzt auf Senden gesehen und dabei gemeldete Frequenz
        private RadioStatus? last;
        private readonly string recordings, recordFile;
        private bool record;                                    // Ton nach einem Rufton aufnehmen; ab Werk aus (Entscheidung DG1MLK 2027-01-02)
        private long recordUntil;                               // Ende der laufenden Aufnahme nach einem Rufton

        internal RelayView? View { get; private set; }

        internal RelayPanel(RelayDirectory? directory = null, string? heardFile = null, string? settingFile = null, string? recordings = null)
        {
            this.directory = directory ?? new RelayDirectory();
            memory = new HeardRelays(heardFile ?? HeardRelays.DefaultFile);
            this.recordings = recordings ?? RelayRecordings.DefaultFolder;
            this.settingFile = settingFile ?? AppPaths.WindowFile("relaiskennung.txt");
            recordFile = settingFile == null ? AppPaths.WindowFile("relaiston.txt") : settingFile + ".ton";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Height = RowHeight;
            Visible = false;
            try { on = !File.Exists(this.settingFile) || File.ReadAllText(this.settingFile).Trim() != "aus"; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            var item = new ToolStripMenuItem(L.T("Relaiskennung erkennen")) { Checked = on };
            item.Click += (s, e) => { SetOn(!on); item.Checked = on; };
            menu.Items.Add(item);
            try { record = File.Exists(recordFile) && File.ReadAllText(recordFile).Trim() == "ein"; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            menu.Items.Add(new ToolStripSeparator());
            var tape = new ToolStripMenuItem(L.T("Nach Rufton 1750 Hz Ton aufnehmen"));
            tape.Click += (s, e) => SetRecord(!record);
            menu.Items.Add(tape);
            menu.Items.Add(new ToolStripMenuItem(L.F("Speichert {0} Sekunden Empfangston als WAV nur auf diesem PC, die letzten {1} bleiben.", RelayRecording.Seconds, RelayRecordings.Keep)) { Enabled = false });
            menu.Opening += (s, e) => (tape.Checked, tape.Enabled) = (record, on);
            menu.Items.Add(new ToolStripMenuItem(L.T("Aufnahmen nach Rufton zeigen …"), null, (s, e) =>
            {
                try { Directory.CreateDirectory(this.recordings); }
                catch (Exception ex) when (SafeFile.IsFileError(ex)) { return; }
                Shell.Open(this.recordings);
            }));
            MouseClick += (s, e) => { menu.BackColor = Theme.Current.Surface; menu.ForeColor = Theme.Current.Text; menu.Show(this, e.Location); };
            tick.Tick += (s, e) => Step();
            Disposed += (s, e) => { tick.Dispose(); listener.Stop(); menu.Dispose(); tip.Dispose(); callFont.Dispose(); placeFont.Dispose(); smallFont.Dispose(); };
        }

        /// <summary>Hier senden FM-Relais: 10 m oben, 6 m oben, 2 m, 70 cm, 23 cm.</summary>
        internal static bool RelayBand(long hz) => hz is >= 29_600_000 and <= 29_700_000 or >= 51_500_000 and <= 52_000_000 or >= 144_500_000 and <= 146_000_000
            or >= 430_000_000 and <= 440_000_000 or >= 1_240_000_000 and <= 1_300_000_000;

        internal void SetOn(bool value)
        {
            on = value;
            try { SafeFile.WriteAllText(settingFile, on ? "ein" : "aus", new UTF8Encoding(false)); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
            Forget();
            Step();
        }

        /// <summary>Aufnahme nach einem Rufton ein oder aus. Die Erkennung läuft unabhängig davon; vorhandene Aufnahmen bleiben.</summary>
        internal void SetRecord(bool value)
        {
            record = value;
            if (!record) { listener.Recording = null; recordUntil = 0; }
            try { SafeFile.WriteAllText(recordFile, record ? "ein" : "aus", new UTF8Encoding(false)); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        /// <summary>Laufender Gerätestatus; null = nicht verbunden.</summary>
        internal void ShowStatus(RadioStatus? st)
        {
            bool valid = st is { Valid: true } && Real();
            bool tx = valid && st!.Transmitting;
            if (valid && fm)
            {
                // Beim Senden meldet das Gerät die Sendefrequenz, und PTT und Rufton gehen in FM-D hinaus. Das ist kein Wechsel: Gleich danach
                // kommt oft die Kennung, und dann muss schon mitgehört werden.
                if (tx)
                {
                    (lastSent, sentHz) = (Environment.TickCount64, st!.FrequencyHz);
                    if (!sending) { sending = true; listener.Forget(); }
                    return;
                }
                sending = false;
                bool same = Math.Abs(st!.FrequencyHz - hz) <= RelayDirectory.ToleranceKhz * 1000;
                if (same ? st.Mode == 'A' : st.FrequencyHz == sentHz && Environment.TickCount64 - lastSent < SettleMs) return;
            }
            else sending = false;
            bool nowFm = valid && !tx && st!.Mode is '4' or 'B' && RelayBand(st!.FrequencyHz);
            long now = nowFm ? st!.FrequencyHz : 0;
            if (nowFm) last = st;
            if (nowFm != fm || Math.Abs(now - hz) > RelayDirectory.ToleranceKhz * 1000)
            {
                SaveRecording();
                sentHz = 0;
                nextInput = default;                            // gleich mithören, nicht erst beim nächsten Nachsehen
                (fm, hz, since) = (nowFm, now, Environment.TickCount64);
                Forget();
                remembered = fm && on ? memory.On(hz) : null;
            }
            if (tick.Enabled != fm) { tick.Enabled = fm; Step(); }
        }

        /// <summary>Ein Durchgang mit Rufton beginnt bzw. ist beendet. Aufgenommen wird schon ab dem Beginn, damit der Anfang der Antwort nicht fehlt.</summary>
        internal void RepeaterCall(bool begins, bool keyed)
        {
            if (begins)
            {
                SaveRecording();
                if (!fm || !on || !record) return;
                recordUntil = long.MaxValue;
                listener.Recording = new RelayRecording(DateTime.Now);
            }
            else if (!keyed) { listener.Recording = null; recordUntil = 0; }
            else if (recordUntil != 0)
            {
                // Rufton mitten in einem langen Durchgang: erst ab dem Ende aufnehmen
                if (Recording is { } r && DateTime.Now - r.Start > TimeSpan.FromSeconds(8)) listener.Recording = new RelayRecording(DateTime.Now);
                recordUntil = Environment.TickCount64 + (long)(RelayRecording.Seconds * 1000);
            }
        }

        internal RelayRecording? Recording => listener.Recording;

        private void SaveRecording()
        {
            if (listener.Recording is not { } recording) return;
            listener.Recording = null;
            recordUntil = 0;
            long where = hz;
            string notes = Notes(recording);
            System.Threading.Tasks.Task.Run(() => RelayRecordings.Save(recordings, recording, where, notes));
        }

        private string Notes(RelayRecording recording)
        {
            var listed = directory.On(hz, DateTime.UtcNow);
            string[] calls = listed == null ? [] : [.. listed.Select(r => r.Call)];
            var text = new StringBuilder();
            void Line(string name, string value) => text.Append(name).Append(": ").Append(value).Append("\r\n");
            Line("Aufnahme nach Rufton", recording.Start.ToString("yyyy-MM-dd HH:mm:ss"));
            Line("Programm", AppInfo.Version);
            Line("Frequenz", (hz / 1e6).ToString("0.00000") + " MHz");
            Line("Ablage", last?.Shift is { Active: true } shift ? shift.Name + (shift.TxHz > 0 ? ", Senden auf " + (shift.TxHz / 1e6).ToString("0.00000") + " MHz" : "") : "keine oder unbekannt");
            Line("Betriebsart", RigProfiles.ModeName(last?.Mode ?? '4') + (last is { Filter.Length: > 0 } ? ", Filter " + last.Filter : "") + (last is { FilterHz: > 0 } ? ", " + last.FilterHz + " Hz" : ""));
            Line("Toneingang", (listener.Device?.Name ?? "keiner") + ", " + recording.Rate + " Hz");
            Line("Laut Liste", listed == null ? "nicht bekannt" : string.Join(", ", calls));
            Line("Erkannt", evidence.Judge(calls) is { } v ? v.Call + (v.Sure ? "" : " (undeutlich)") + ", " + v.Count + "-mal" : "nichts");
            foreach (var (utc, hit) in evidence.Hits)
                Line("  " + utc.ToLocalTime().ToString("HH:mm:ss"), FormattableString.Invariant($"{hit.Call}, {hit.ToneHz:0} Hz, {hit.Wpm:0.0} WpM, Güte {hit.Score:0.00}"));
            return text.ToString();
        }

        private void Forget()
        {
            listener.Forget();
            evidence.Clear();
            savedCall = "";
            remembered = null;
            if (fm && on) remembered = memory.On(hz);
        }

        private async void Step()
        {
            if (IsDisposed) return;
            var now = DateTime.UtcNow;
            if (recordUntil != 0 && Environment.TickCount64 >= recordUntil) SaveRecording();
            if (!fm || !on) listener.Stop();
            else Listen(now);
            if (fm && on)
            {
                foreach (var (utc, hit) in listener.Take()) evidence.Add(utc, hit);
                if (AudioInput != null && Environment.TickCount64 - since >= StableMs)
                {
                    long asked = hz;
                    if (await directory.Load(asked, now) && IsDisposed) return;
                }
            }
            Refresh(now);
        }

        private void Listen(DateTime now)
        {
            if (AudioInput == null || now < nextInput) return;
            AudioInputDevice? input;
            try { input = AudioInput(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException) { input = null; }
            nextInput = now.AddSeconds(5);
            if (listener.Running && listener.Device == input) return;
            bool failed = listener.Device == input && input != null;
            listener.Stop();
            if (failed) { nextInput = now.AddSeconds(30); } // ausgefallen: nicht dauernd neu versuchen
            if (input != null) listener.Start(input);
        }

        private void Refresh(DateTime now)
        {
            if (!fm) { Show(null); return; }
            if (!on) { Show(new RelayView(RelayView.Sign.Note, "", L.T("Relaiskennung aus"), "", L.T("Anklicken zum Einschalten"))); return; }
            var listed = directory.On(hz, now);
            string[] calls = listed == null ? [] : [.. listed.Select(r => r.Call)];
            listener.Listed = calls;
            var heard = evidence.Judge(calls);
            if (heard is { Sure: true } && heard.Call != savedCall && listed != null)
            {
                savedCall = heard.Call;
                memory.Remember(hz, listed.FirstOrDefault(r => r.Call == heard.Call) ?? new Relay(heard.Call, "", null, null), DateTime.Now);
            }
            Show(RelayView.Of(heard, listed, directory.Failed(hz, now), remembered, AudioInput == null || listener.Running));
        }

        /// <summary>Für Bildschirmfotos und Selbsttest.</summary>
        internal void Show(RelayView? view)
        {
            if (view == View) return;
            bool visible = View != null;
            View = view;
            AccessibleName = view == null ? "" : string.Join(", ", new[] { view.Call, view.Place, view.Path, view.Status }.Where(s => s.Length > 0));
            tip.SetToolTip(this, view == null ? "" : AccessibleName + (view.FromList ? "\n" + Credit : "") + "\n" + L.T("Das Programm liest die CW-Kennung des Relais aus dem Ton am PC. An 12db.de geht dabei nur die Frequenz. Klick: ein- oder ausschalten."));
            if (visible != (view != null)) Changed?.Invoke();
            Invalidate();
        }

        private static string Credit => L.T("Relaisdaten bereitgestellt von 12db.de");

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(t.Surface);
            if (View is not { } v) return;
            using (var p = new Pen(t.Border)) g.DrawLine(p, 0, Px(6), 0, Height - Px(6));
            var color = v.Kind switch { RelayView.Sign.Heard => t.Success, RelayView.Sign.Unsure => t.Warn, _ => t.Muted };
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (v.Kind is RelayView.Sign.Heard or RelayView.Sign.Unsure) using (var b = new SolidBrush(color)) g.FillEllipse(b, Px(14), Px(9), Px(9), Px(9));
            else if (v.Kind == RelayView.Sign.Expected) using (var p = new Pen(color, Px(1.5f))) g.DrawEllipse(p, Px(14), Px(9), Px(8), Px(8));
            g.SmoothingMode = SmoothingMode.None;

            int top = 1, line = Px(24), lower = Px(24), left = Px(32);
            int right = Width - Px(8), x = left;
            int Wide(string s, Font f) => TextRenderer.MeasureText(g, s, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            void Put(string s, Font f, Color c, int from, int to, int y, int h, TextFormatFlags side = TextFormatFlags.Left)
            {
                if (s.Length > 0 && to > from) TextRenderer.DrawText(g, s, f, new Rectangle(from, y, to - from, h), c, Flags | TextFormatFlags.VerticalCenter | side);
            }
            var main = v.Kind == RelayView.Sign.Heard ? t.Text : color;
            if (v.Call.Length > 0) { Put(v.Call, callFont, main, x, right, top, line); x += Wide(v.Call, callFont) + Px(12); }
            int end = right;
            // Ist es eng, geht der Ort vor: erst entfällt die Richtung, dann die Entfernung (beides steht auch im Hinweis)
            foreach (string where in new[] { v.Path, v.Path.Split(" · ")[0] })
            {
                int wide = Wide(where, placeFont);
                if (wide == 0 || right - wide - Px(12) - x < Math.Min(Px(90), Wide(v.Place, placeFont))) continue;
                Put(where, placeFont, main, right - wide, right, top, line);
                end = right - wide - Px(12);
                break;
            }
            Put(v.Place, placeFont, v.Kind == RelayView.Sign.Heard ? t.Text : t.Muted, x, end, top, line);
            end = right;
            if (v.FromList)
            {
                string credit = Wide(Credit, smallFont) + Px(16) + Wide(v.Status, smallFont) <= right - left ? Credit : "12db.de";
                int w = Wide(credit, smallFont);
                Put(credit, smallFont, t.Muted, right - w, right, lower, Px(16));
                end = right - w - Px(12);
            }
            Put(v.Status, smallFont, v.Kind == RelayView.Sign.Heard ? t.Success : t.Muted, left, end, lower, Px(16));
        }
    }
}
