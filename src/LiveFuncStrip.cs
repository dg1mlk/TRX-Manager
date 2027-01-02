using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Schmale Leiste mit ausgewählten Gerätefunktionen (z. B. ATT, IPO/AMP, DNR) für andere Reiter.
    /// Werte kommen wie im Live-Betrieb vom LiveController und werden über ihn gesetzt –
    /// alle Leisten und der Live-Reiter zeigen dadurch immer denselben Stand.
    /// </summary>
    public sealed class LiveFuncStrip : FlowLayoutPanel
    {
        private static readonly List<LiveFuncStrip> Strips = new List<LiveFuncStrip>();

        /// <summary>Vom Hauptfenster gesetzt: aktueller LiveController (null = nicht verbunden).</summary>
        public static Func<LiveController> Controller = () => null;

        /// <summary>Neuer Wert vom Gerät oder aus dem Live-Reiter – an alle Leisten verteilen (UI-Thread).</summary>
        /// <summary>Jeder neue Wert (für Bedienblöcke außerhalb der Leisten, z. B. Filter).</summary>
        public static event Action<string, string> Published;
        public static event Action<bool> ConnectedChanged;

        public static void Publish(string key, string value)
        {
            var p = Published; if (p != null) p(key, value);
            foreach (var s in Strips.ToArray()) s.Show(key, value);
        }

        /// <summary>Verbindung hergestellt bzw. getrennt.</summary>
        public static void SetConnected(bool on)
        {
            var c = ConnectedChanged; if (c != null) c(on);
            foreach (var s in Strips.ToArray()) s.SetEnabled(on);
        }

        private sealed class Item
        {
            public LiveFunc Func;
            public string Value;
            public ModernButton Button;
            public MiniSlider Slider;
            public Label Caption, ValueLabel;
            /// <summary>Pegel, der zum Knopf gehört (Taste mit Pfeil), und sein Wert; null = keiner.</summary>
            public LiveFunc Level;
            public string LevelValue;
            /// <summary>COMP: Gerade gilt die Taste dem Programm, weil ein Mikrofon am PC gewählt ist.</summary>
            public bool ForPc { get { return Func.Key == "PROC" && VoiceProcessor.Chosen; } }
        }

        private readonly List<Item> items = new List<Item>();
        private readonly ContextMenuStrip choiceMenu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable()) };

        /// <summary>Breitester möglicher Text eines Knopfs (alle Stufen).</summary>
        public int WidestTextWidth(ModernButton button)
        {
            var it = items.FirstOrDefault(x => x.Button == button);
            var texts = it == null ? new[] { button.Text } : it.Func.Options.Select(o => ButtonText(it.Func, o[0])).Concat(new[] { it.Func.Label });
            string level = it == null ? "" : WidestLevel(it, button.Font);
            if (it != null && it.Func.Key == "PROC" && LiveAudioPanel.Fits(RigProfiles.Current)) level = PcMark + level; // Platz für beide Mikrofone, sonst springt die Leiste
            return texts.Max(s => TextRenderer.MeasureText(s + level, button.Font).Width);
        }

        private const string PcMark = " PC";

        /// <summary>Breitester Pegel einer Taste mit Pfeil, mit Leerzeichen davor.</summary>
        private static string WidestLevel(Item it, Font font)
        {
            if (it.Level == null) return "";
            return Enumerable.Range(it.Level.Min, it.Level.Max - it.Level.Min + 1).Select(v => " " + it.Level.Display(v.ToString(CultureInfo.InvariantCulture))).Distinct()
                .OrderByDescending(s => TextRenderer.MeasureText(s, font).Width).First();
        }

        /// <summary>Bedienelemente einer Funktion (Knopf bzw. Beschriftung, Regler und Wert).</summary>
        public IEnumerable<Control> ControlsOf(string key)
        {
            return items.Where(x => x.Func.Key == key || x.Level != null && x.Level.Key == key).SelectMany(x => new Control[] { x.Button, x.Caption, x.Slider, x.ValueLabel }).Where(x => x != null);
        }

        /// <summary>Breite des längsten möglichen Werts einer Wertanzeige (alle Stufen des Reglers), damit die Leiste beim Ändern nicht springt.</summary>
        public int WidestValueWidth(Label valueLabel)
        {
            var it = items.FirstOrDefault(x => x.ValueLabel == valueLabel);
            int w = TextRenderer.MeasureText("–", valueLabel.Font).Width;
            if (it == null || it.Func == null) return w;
            var f = it.Func;
            int step = Math.Max(1, f.Step);
            for (int v = f.Min; v <= f.Max; v += step)
                w = Math.Max(w, TextRenderer.MeasureText(f.Display(v.ToString(CultureInfo.InvariantCulture)) ?? "", valueLabel.Font).Width);
            // Bandbreite: Text hängt von Betriebsart und NAR ab – alle Varianten einrechnen
            if (f.Key == "WIDTH")
                foreach (var s in new[] { L.T("Standard"), L.F("Stufe {0}", 21), "3200 Hz", L.T("fest") })
                    w = Math.Max(w, TextRenderer.MeasureText(s, valueLabel.Font).Width);
            return w;
        }

        /// <param name="keys">Funktionen in dieser Reihenfolge. „DNR/DNRL“: eine Taste mit dem Pegel im Namen, der Pfeil daran öffnet den Regler.</param>
        public LiveFuncStrip(params string[] keys)
        {
            Dock = DockStyle.Top;
            Height = Px(40);
            WrapContents = false;
            var caption = new Label { Text = L.T("Empfänger"), AutoSize = true, Margin = new Padding(0, Px(10), Px(10), 0), Tag = "muted" };
            Controls.Add(caption);
            foreach (var entry in keys)
            {
                var pair = entry.Split('/');
                var f = LiveFuncs.ByKey(pair[0]);
                if (f == null) continue;
                var it = new Item { Func = f, Level = pair.Length > 1 ? LiveFuncs.ByKey(pair[1]) : null };
                if (f.Kind == LiveKind.Level)
                {
                    it.Caption = new Label { Text = f.Label, AutoSize = true, Margin = new Padding(Px(6), Px(10), Px(6), 0), Tag = "muted" };
                    it.Slider = new MiniSlider { Min = f.Min, Max = f.Max, Step = f.Step, NextValue = f.Next, Known = false, AccessibleName = f.Label, Width = Px(110), Margin = new Padding(0, Px(9), Px(4), 0) };
                    it.ValueLabel = new Label { Text = "–", AutoSize = false, Width = Px(44), Height = Px(23), Margin = new Padding(0, Px(10), Px(10), 0) };
                    it.Slider.Changing += v =>
                    {
                        it.ValueLabel.Text = f.Display(v.ToString(CultureInfo.InvariantCulture));
                        var c = Controller(); if (c != null && c.Running) c.SetLive(f, v.ToString(CultureInfo.InvariantCulture));
                    };
                    it.Slider.Committed += v => Send(it, v.ToString(CultureInfo.InvariantCulture));
                    Controls.Add(it.Caption);
                    Controls.Add(it.Slider);
                    Controls.Add(it.ValueLabel);
                }
                else
                {
                    var split = it.Level == null ? null : new SplitButton(f.Label);
                    if (split != null) { split.ArrowClick += () => ToggleLevel(it); split.AccessibleName = f.Label; }
                    it.Button = split ?? new ModernButton(f.Label);
                    it.Button.Margin = new Padding(0, Px(3), Px(8), 0);
                    it.Button.AutoSize = false;
                    it.Button.Width = f.Kind == LiveKind.Choice && f.Options.Length > 2 ? Px(150) : Px(110);
                    it.Button.Click += (s, e) => { if (IsNamedChoice(f) && f.Options.Length > 2) ShowChoices(it); else Cycle(it); };
                    Controls.Add(it.Button);
                }
                items.Add(it);
                Show(it, null);
            }
            Strips.Add(this);
            VoiceProcessor.Changed += OnVoiceProcessor;
            Disposed += (s, e) => { Strips.Remove(this); VoiceProcessor.Changed -= OnVoiceProcessor; choiceMenu.Dispose(); CloseLevel(); };
            SetEnabled(Controller() != null && Controller().Running);
        }

        /// <summary>Auswahl: Klick schaltet zur nächsten Möglichkeit (ATT AUS/EIN, IPO → AMP1 → AMP2 → IPO).</summary>
        private void Cycle(Item it)
        {
            if (it.ForPc) { VoiceProcessor.On = !VoiceProcessor.On; return; }
            CycleRadio(it);
        }

        private bool? popupForPc;

        private void OnVoiceProcessor()
        {
            foreach (var it in items)
                if (it.Func.Key == "PROC")
                {
                    if (popupFor == it && popupForPc != it.ForPc) CloseLevel(); // anderes Mikrofon gewählt: andere Zeilen
                    Show(it, it.Value);
                }
        }

        private void CycleRadio(Item it)
        {
            var opts = it.Func.OptionsAt(hz); // eine gemeldete, hier nicht angebotene Stufe: weiter mit „aus“
            int i = Array.FindIndex(opts, o => o[0] == it.Value);
            Send(it, opts[(i + 1) % opts.Length][0]);
        }

        private LevelPopup popup;
        private Item popupFor;

        /// <summary>Offener Regler einer Taste mit Pfeil, sonst null.</summary>
        internal LevelPopup Popup { get { return popup; } }

        /// <summary>Pfeil an der Taste: Regler darunter zeigen oder schließen. Ein- und ausgeschaltet wird dabei nichts.</summary>
        private void ToggleLevel(Item it)
        {
            bool again = popupFor == it;
            CloseLevel();
            var form = FindForm();
            if (again || form == null) return;
            var f = it.Level;
            popupFor = it;
            popup = new LevelPopup(f, it.Button, it.ForPc);
            popupForPc = it.ForPc;
            if (popup.RadioKey != null) popup.RadioKey.Click += (s, e) => CycleRadio(it);
            popup.Slider.NextValue = f.Next;
            popup.Slider.Changing += v =>
            {
                string text = v.ToString(CultureInfo.InvariantCulture);
                var c = Controller(); if (c != null && c.Running) c.SetLive(f, text);
                ShowLevel(it, text);
            };
            popup.Slider.Committed += v => { var c = Controller(); if (c != null && c.Running) c.Set(f, v.ToString(CultureInfo.InvariantCulture)); };
            popup.CloseRequested += CloseLevel;
            popup.ShowValue(it.LevelValue);
            popup.ShowStates(it.Value == "1");
            popup.ShowAt(form);
        }

        /// <summary>Regler schließen; ein noch nicht bestätigter Wert gilt.</summary>
        internal void CloseLevel()
        {
            var p = popup;
            if (p == null) return;
            popup = null; popupFor = null;
            p.Commit();
            p.Dispose();
        }

        private void ShowLevel(Item it, string value)
        {
            it.LevelValue = value;
            if (popupFor == it) popup.ShowValue(value);
            Show(it, it.Value);
        }

        /// <summary>AGC: kein Ein/Aus und keine Reihenfolge zum Durchschalten, daher Name mit Wert und Auswahlliste.</summary>
        private static bool IsNamedChoice(LiveFunc f) { return f.Key == "AGC"; }

        private void ShowChoices(Item it)
        {
            choiceMenu.Items.Clear();
            foreach (var o in it.Func.OptionsAt(hz))
            {
                string v = o[0];
                choiceMenu.Items.Add(new ToolStripMenuItem(o[1], null, (s, e) => Send(it, v)) { Checked = v == it.Value, ForeColor = Theme.Current.Text });
            }
            choiceMenu.BackColor = Theme.Current.Surface;
            choiceMenu.Show(it.Button, new Point(0, it.Button.Height));
        }

        /// <summary>
        /// Ein/Aus: nur der Name, der Zustand steckt in der Farbe (blau = ein). Mehrstufig (IPO/AMP1/AMP2): nur die aktive Stufe,
        /// aus: der Name (Icom „P.AMP“ statt „OFF“). AGC: Name und Wert.
        /// </summary>
        private static string ButtonText(LiveFunc f, string value, long hz = 0)
        {
            string shown = value == null ? "–" : f.DisplayAt(value, hz);
            if (IsNamedChoice(f)) return f.Label + " " + shown;
            return f.Options.Length > 2 && value != null && shown != "OFF" ? shown : f.Label;
        }

        private void Send(Item it, string value)
        {
            var c = Controller();
            if (c == null || !c.Running) return;
            c.Set(it.Func, value); // meldet den neuen Wert über ValueChanged an alle Anzeigen
        }

        /// <summary>Anzeige eines Werts neu berechnen (z. B. Bandbreite in Hz, sobald Betriebsart und NAR bekannt sind).</summary>
        public static void Redisplay(string key)
        {
            foreach (var s in Strips.ToArray())
                foreach (var it in s.items) if (it.Func.Key == key && it.Value != null) s.Show(it, it.Value);
        }

        /// <summary>Obere Grenze eines Reglers, höchstens die der Funktion (RF PWR je Band).</summary>
        public void SetMax(string key, int max)
        {
            foreach (var it in items)
            {
                if (it.Func.Key != key || it.Slider == null || it.Slider.Dragging) continue;
                max = Math.Max(it.Func.Min + 1, Math.Min(it.Func.Max, max));
                if (it.Slider.Max == max) continue;
                it.Slider.Max = max;
                it.Slider.Invalidate();
                if (it.Value != null) Show(it, it.Value);
            }
        }

        private long hz;
        private bool connected;

        /// <summary>Gibt es auf dieser Frequenz etwas anderes zu wählen als das, was eingestellt ist?</summary>
        private bool Selectable(Item it) { return it.Func.Options == null || it.Func.OptionsAt(hz).Any(o => o[0] != (it.Value ?? "0")); }

        /// <summary>Band gewechselt: nur Stufen anbieten, die das Gerät dort kennt (P.AMP2 nicht auf VHF und UHF).</summary>
        public void SetFrequency(long now)
        {
            if (now <= 0 || now == hz) return;
            long before = hz;
            hz = now;
            foreach (var it in items)
                if (it.Button != null && it.Func.Options != null && it.Func.OptionsAt(before).Length != it.Func.OptionsAt(now).Length) Show(it, it.Value);
        }

        private void Show(string key, string value)
        {
            foreach (var it in items)
                if (it.Func.Key == key) Show(it, value);
                else if (it.Level != null && it.Level.Key == key) ShowLevel(it, value);
        }

        private void Show(Item it, string value)
        {
            it.Value = value;
            var t = Theme.Current;
            if (popupFor == it && popup != null) popup.ShowStates(value == "1");
            if (it.Button != null)
            {
                bool on = value != null && !IsNamedChoice(it.Func) && (it.Func.IsOn(value) || (it.Func.Options.Length > 2 && value != it.Func.Options[0][0]));
                int width = it.Button.Width;
                it.Button.Text = ButtonText(it.Func, value, hz) + (it.Level == null || it.LevelValue == null || it.LevelValue == "?" ? "" : " " + it.Level.Display(it.LevelValue));
                if (it.ForPc)
                {
                    on = VoiceProcessor.On;
                    it.Button.Text = it.Func.Label + PcMark + " " + VoiceProcessor.Level.ToString(CultureInfo.InvariantCulture);
                }
                it.Button.Width = width; // feste Breite: Die Leiste springt nicht, wenn der Wert wechselt
                it.Button.Kind = on ? ButtonKind.Primary : ButtonKind.Normal;
                it.Button.Enabled = connected && Selectable(it);
                it.Button.Invalidate();
            }
            else
            {
                int v = 0;
                bool number = value != null && int.TryParse(value.TrimStart('+'), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
                if (number && !it.Slider.Dragging) it.Slider.Value = v;
                it.Slider.Known = number;
                it.ValueLabel.Text = value == null ? "–" : it.Func.Display(value);
            }
        }

        private void SetEnabled(bool on)
        {
            connected = on;
            if (!on) CloseLevel();
            foreach (var it in items)
            {
                if (it.Button != null) it.Button.Enabled = on && Selectable(it);
                if (it.Slider != null) it.Slider.Enabled = on;
                if (!on) { it.LevelValue = null; Show(it, null); }
            }
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            CloseLevel();
            foreach (Control c in Controls)
            {
                c.BackColor = t.Bg;
                c.ForeColor = "muted".Equals(c.Tag) ? t.Muted : t.Text;
                c.Invalidate();
            }
        }

        /// <summary>Für Bildschirmfotos: Beispielwerte zeigen.</summary>
        public void Demo()
        {
            connected = true; foreach (var it in items) { if (it.Button != null) it.Button.Enabled = true; if (it.Slider != null) it.Slider.Enabled = true; it.LevelValue = it.Level == null ? null : it.Level.SimDefault; Show(it, it.Func.SimDefault); }
        }
    }
}
