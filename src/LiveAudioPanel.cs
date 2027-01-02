// Live-Reiter: Ton am PC für Empfang und Senden und die Taste PTT (Wunsch und Entwurf DG1MLK 2026-12-30).
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>
    /// Zwei Karten unter den Funktionen, nur bei „Port: WLAN“. Links Ausgabe, Lautstärke und Pegel des Empfangstons (ein und aus mit „Ton am PC“ im Kopf),
    /// rechts Mikrofon, Verstärkung, Pegel und PTT, in FM dazu die Zeile „Relais“ mit Rufton 1750 Hz und CTCSS und ganz rechts die DTMF-Tastatur, in schmalen Fenstern als Knopf mit kleinem Fenster. Ein Klick auf PTT sendet, der nächste beendet; Esc, ein anderes Fenster, ein anderer Reiter oder eine
    /// Trennung beenden es sofort, die Zeitgrenze des LiveControllers spätestens. Das Mikrofon wird nie von selbst gewählt und läuft nur, solange dieser Reiter zu sehen und das Gerät verbunden ist.
    /// </summary>
    internal sealed class LiveAudioPanel : Panel
    {
        internal static readonly int CardHeight = Px(162), Gap = Px(8);
        private static readonly int Edge = Px(10), Side = Px(14), Caption = Px(100), KeyWidth = Px(150), RelayTop = Px(121);
        internal static readonly int OneColumnBelow = Px(760);
        /// <summary>Ab dieser Breite stehen in FM drei Karten nebeneinander, sonst öffnet der Knopf „DTMF“ das kleine Fenster.</summary>
        internal static readonly int ThreeColumnsFrom = Px(1096);
        private static readonly int DtmfWidth = Px(244);

        private readonly CardPanel rx = new() { Dock = DockStyle.None }, tx = new() { Dock = DockStyle.None };
        private readonly Label rxHead = Head(L.T("Ton am PC: Empfang (RX)")), txHead = Head(L.T("Ton am PC: Senden (TX)"));
        private readonly Label outputName = Titled(L.T("Ausgabe")), volumeName = Titled(L.T("Lautstärke"));
        private readonly Label microphoneName = Titled(L.T("Mikrofon")), gainName = Titled(L.T("Verstärkung")), txLevelName = Titled(L.T("Pegel"));
        internal readonly ModernCombo Output = new(), Microphone = new();
        internal readonly MiniSlider Volume = new() { AccessibleName = L.T("Lautstärke") }, Gain = new() { AccessibleName = L.T("Verstärkung"), Max = PcMicrophone.MaxGain };
        private readonly Label volumeValue = Value(), gainValue = Value();
        private readonly LevelBar rxLevel = new(), txLevel = new();
        private readonly Label txNote = Note();
        private int reserved;

        /// <summary>Geräte mit Ton über WLAN.</summary>
        internal static bool Fits(RigProfile rig) => rig is IcomProfile { IsIc7110: true } or IcomProfile { IsIc705: true };
        /// <summary>Über WLAN verbunden: Nur dann gibt es den Ton am PC. (Visible ist auch in einem anderen Reiter false.)</summary>
        internal bool Offered { get; private set; }
        internal event Action? OfferedChanged;
        internal readonly PttKey Key = new();
        private readonly Label relayName = Titled(L.T("Relais")), toneNote = Note();
        internal readonly MouseButton Call = new(L.T("Rufton 1750 Hz")), Ctcss = new("CTCSS");
        internal readonly ModernCombo Tone = new() { AccessibleName = L.T("CTCSS-Ton") };
        internal readonly RelayTone Relay = new();
        private readonly CardPanel dtmfCard = new() { Dock = DockStyle.None };
        private readonly Label dtmfHead = Head("DTMF"), dtmfState = Note();
        internal readonly MouseButton DtmfKey = new("DTMF");
        internal readonly DtmfPad Dtmf;
        internal readonly DtmfWindow DtmfPopup = new();
        private bool three, noteFits;
        /// <summary>Zwei statt drei Karten nebeneinander oder umgekehrt: Die Karte „Empfang“ darüber ändert ihre Breite mit.</summary>
        internal event Action? ColumnsChanged;
        private readonly ModernTip tip = new();
        private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };

        private readonly PcMicrophone microphone;
        private readonly VoiceTransmitter voice;
        private readonly Func<AudioInputDevice[]> listInputs;
        private readonly Func<AudioOutputDevice[]> listOutputs;
        private readonly LiveAudioSettings settings;
        private readonly bool canTransmit = RigProfiles.Current.CanTransmit;
        private bool connected, filling, relayShown, keyed;
        private char mode = '0';
        private string? message;
        private long messageUntil, keyedAt;
        private Form? form;
        private bool demo;

        /// <summary>Bildschirmfoto: erfundene Geräte und Pegel, nichts wird geöffnet.</summary>
        internal void Demo()
        {
            filling = demo = true;
            Output.Items.Clear(); Output.Items.Add("Speakers (USB Audio)"); Output.SelectedIndex = 0;
            Microphone.Items.Clear(); Microphone.Items.Add(new AudioInputDevice(0, "Microphone (USB Headset)")); Microphone.SelectedIndex = 0;
            IcomNetAudio.Selected = true; RefreshPort();
            UpdateState();
            rxLevel.Set(-17, null); txLevel.Set(-60, null); Key.Enabled = true;
            timer.Stop();
        }

        /// <summary>Meldungen für das Protokoll.</summary>
        public event Action<string>? Info;

        public LiveAudioPanel() : this(new PcMicrophone(), OpenLink, DigitalAudioInput.ListDevices, TxAudioOutput.ListDevices, new LiveAudioSettings(AppPaths.WindowFile("live-ton.txt")), new DtmfMemory(AppPaths.DataFile("dtmf.txt"))) { }

        internal LiveAudioPanel(PcMicrophone microphone, Func<Action<short[]>> openLink, Func<AudioInputDevice[]> inputs, Func<AudioOutputDevice[]> outputs, LiveAudioSettings settings, DtmfMemory? dtmf = null)
        {
            (this.microphone, listInputs, listOutputs, this.settings) = (microphone, inputs, outputs, settings);
            settings.Load();
            Dtmf = new DtmfPad(dtmf ?? new DtmfMemory(null));
            voice = new VoiceTransmitter(job => LiveFuncStrip.Controller() is { } c ? c.TransmitAsync(job) : Task.FromResult(new TxResult { Error = L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.") }), openLink);
            microphone.Samples += voice.Feed;
            microphone.Failed += text => Ui(() => { Microphone.SelectedIndex = 0; Show(text); });

            DoubleBuffered = true;
            Volume.Value = settings.Volume;
            Gain.Value = settings.Gain;
            Volume.Changing += v => { WlanAudioPlayer.Volume = settings.Volume = v; ShowValues(); };
            Volume.Committed += _ => settings.Save();
            Gain.Changing += v => { microphone.Gain = settings.Gain = v; ShowValues(); };
            Gain.Committed += _ => settings.Save();
            WlanAudioPlayer.Volume = settings.Volume;
            WlanAudioPlayer.SetOutput(settings.Output);
            microphone.Gain = settings.Gain;
            (VoiceProcessor.On, VoiceProcessor.Level) = (settings.Processor, settings.ProcessorLevel);
            VoiceProcessor.Changed += SaveProcessor;

            Output.DropDown += (s, e) => FillLists();
            Microphone.DropDown += (s, e) => FillLists();
            Output.SelectedIndexChanged += (s, e) =>
            {
                if (filling) return;
                settings.Output = (Output.SelectedItem as AudioOutputDevice)?.Name ?? "";
                settings.Save();
                WlanAudioPlayer.SetOutput(settings.Output);
            };
            Microphone.SelectedIndexChanged += (s, e) =>
            {
                if (filling) return;
                settings.Microphone = (Microphone.SelectedItem as AudioInputDevice)?.Name ?? "";
                settings.Save();
                ChooseProcessor();
                UpdateState();
            };
            Key.Toggled += () => { if (voice.Active) voice.Finish(); else Begin(); };
            Key.Released += voice.Finish;
            Call.Click += (s, e) => { if (!voice.Active) Begin(true); else if (voice.CallWhileTalking()) { called = true; RepeaterCall?.Invoke(true, true); UpdateState(); } };
            Ctcss.Click += (s, e) => { if (Relay.Toggle() is { } next) Send(RelayTone.KindKey, next); };
            Dtmf.SendPressed += code => { if (!voice.Active) Begin(dtmf: code); else if (voice.DtmfWhileTalking(code, Dtmf.ToneMs)) UpdateState(); };
            Dtmf.KeyWhileTalking += key => { if (voice.DtmfWhileTalking(key.ToString(), Dtmf.ToneMs)) UpdateState(); };
            Dtmf.StopPressed += () => voice.Abort();
            DtmfKey.Click += (s, e) => { if (DtmfPopup.Visible) DtmfPopup.Hide(); else OpenPopup(); };
            DtmfPopup.Stop = () => voice.Abort();
            DtmfPopup.Deactivate += OnDeactivate;
            foreach (var t in LiveFuncs.Tones) Tone.Items.Add(t + " Hz");
            Tone.SelectionChangeCommitted += (s, e) =>
            {
                if (Tone.SelectedIndex < 0) return;
                Relay.Changed();
                Send(RelayTone.ToneKey, RelayTone.Code(LiveFuncs.Tones[Tone.SelectedIndex]));
            };

            string hint = L.T("Ein und aus mit der Taste „Ton am PC“ oben. AF am Gerät bleibt unberührt.");
            foreach (var c in new Control[] { rxHead, rxLevel, Output }) tip.SetToolTip(c, hint);
            tip.SetToolTip(Volume, hint + "\n" + MiniSlider.KeyHint);
            tip.SetToolTip(Gain, L.T("Verstärkung des Mikrofons im Programm: 50 % lässt den Ton, wie er ist. Zu laute Stellen werden zurückgeregelt. Am besten so, dass die ALC beim Sprechen gerade nicht anzeigt.") + "\n" + MiniSlider.KeyHint);
            tip.SetToolTip(Key, L.F("Senden mit dem Mikrofon am PC: Ein Klick startet, der nächste beendet. Steht der Mauszeiger auf PTT, sendet auch die Leertaste, solange sie gehalten wird. Nur mit Rufzeichen und in Amateurfunkbändern, höchstens {0:0} Minuten. Esc oder ein anderes Fenster beendet das Senden sofort.", TxJob.VoiceLimitSeconds / 60));
            Key.AccessibleName = "PTT";
            tip.SetToolTip(Call, L.F("Sendet {0:0.0} Sekunden lang 1750 Hz zum Öffnen eines Relais und geht von selbst zurück auf Empfang. Ein Mikrofon ist dafür nicht nötig. Läuft PTT schon, geht der Ton statt des Mikrofons hinaus.", VoiceTransmitter.CallSeconds));
            tip.SetToolTip(Ctcss, L.T("CTCSS-Ton beim Senden ein oder aus, am Gerät. Ein Speicherkanal wird dadurch nicht geändert."));
            tip.SetToolTip(Tone, L.T("CTCSS-Ton beim Senden. Ein Speicherkanal wird dadurch nicht geändert."));

            tip.SetToolTip(DtmfKey, L.T("DTMF-Tastatur in einem kleinen Fenster öffnen"));

            rx.Controls.AddRange(new Control[] { rxHead, outputName, Output, volumeName, Volume, volumeValue, rxLevel });
            tx.Controls.AddRange(new Control[] { txHead, microphoneName, Microphone, gainName, Gain, gainValue, txLevelName, txLevel, txNote, Key, relayName, Call, Ctcss, Tone, toneNote, DtmfKey });
            dtmfCard.Controls.AddRange(new Control[] { dtmfHead, dtmfState, Dtmf });
            dtmfState.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(rx);
            if (canTransmit) Controls.AddRange(new Control[] { tx, dtmfCard }); else { tx.Dispose(); dtmfCard.Dispose(); }
            timer.Tick += (s, e) => UpdateState();
            RefreshPort();
            FillLists();
            ShowValues();
            ApplyTheme();
            PlaceCards();
            UpdateState();
        }

        private static Action<short[]> OpenLink() { return new WlanTxSink().Send; }

        private static Label Head(string text) => new() { Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 9f) };
        private static Label Titled(string text) => new() { Text = text, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 9f) };
        private static Label Value() => new() { TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI Semibold", 9f) };
        private static Label Note() => new() { TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true, Font = new Font("Segoe UI", 8.5f) };

        /// <summary>Port gewechselt: Den Ton am PC gibt es nur über WLAN.</summary>
        public void RefreshPort()
        {
            if (!IcomNetAudio.Selected) voice.Abort();
            bool changed = Offered != IcomNetAudio.Selected;
            Visible = Offered = IcomNetAudio.Selected;
            ChooseProcessor();
            if (changed) OfferedChanged?.Invoke();
            timer.Enabled = IcomNetAudio.Selected;
            UpdateState();
        }

        public void SetConnected(bool on)
        {
            connected = on;
            if (!on) { voice.Abort(); Relay.Clear(); mode = '0'; }
            UpdateState();
        }

        public void ShowStatus(RadioStatus st)
        {
            if (!st.Valid) return;
            Relay.Show(st);
            keyed = st.Transmitting;
            measured = st.Transmitting && st.PoRaw >= 0 ? TxMeters.Text(st.PoRaw, st.SwrRaw, st.AlcRaw) : null;
            if (!voice.Active) mode = st.Mode;
        }

        /// <summary>Vom Gerät gelesener Wert (Ton fürs Relais).</summary>
        public void ShowValue(string key, string value)
        {
            if (key != RelayTone.KindKey && key != RelayTone.ToneKey) return;
            Relay.Show(key, value);
            UpdateState();
        }

        private static void Send(string key, string value) { if (LiveFuncs.ByKey(key) is { } f) LiveFuncStrip.Controller()?.Set(f, value); }

        /// <summary>Senden mit PTT sofort beenden (Esc). true = es gab etwas zu beenden.</summary>
        public bool StopTransmission() { return voice.Abort(); }

        /// <summary>Messwerte beim Senden, neben der Taste PTT; null = keine.</summary>
        private string? measured;
        private readonly QuietMicrophone quiet = new();

        internal bool Sending => voice.Keyed;
        /// <summary>Ein Durchgang mit Rufton beginnt (true) bzw. ist beendet (false); Keyed: Es wurde wirklich gesendet.</summary>
        internal event Action<bool, bool>? RepeaterCall;
        private bool called;

        /// <summary>Eine DTMF-Folge in eigenem Durchgang, ohne Mikrofon.</summary>
        private bool dialing;

        /// <summary>Das kleine Fenster über der Karte „Senden“, rechts bündig, damit PTT frei bleibt.</summary>
        private void OpenPopup()
        {
            if (FindForm() is not { } owner) return;
            Dtmf.Dock = DockStyle.Fill;
            DtmfPopup.Controls.Add(Dtmf);
            var at = tx.PointToScreen(new Point(tx.Width - DtmfPopup.Width, -DtmfPopup.Height - Gap));
            var area = Screen.FromControl(tx).WorkingArea;
            DtmfPopup.Location = new Point(Math.Clamp(at.X, area.Left, Math.Max(area.Left, area.Right - DtmfPopup.Width)), Math.Clamp(at.Y, area.Top, Math.Max(area.Top, area.Bottom - DtmfPopup.Height)));
            DtmfPopup.Show(owner);
            Dtmf.Code.Focus();
        }

        private async void Begin(bool repeaterCall = false, string? dtmf = null)
        {
            if (!TxGuard.TxEnabled) { Show(ReceiverBar.LockedText); BeginInvoke(() => OwnStation.Edit()); return; } // erst die Taste loslassen
            if (!repeaterCall && dtmf == null && microphone.Device == null) { Show(L.T("Zuerst ein Mikrofon wählen.")); return; }
            if (voice.Active) return;
            message = null;
            WlanAudioPlayer.Muted = true;
            (called, dialing) = (repeaterCall, dtmf != null);
            var sending = dtmf != null ? voice.SendDtmfAsync(dtmf, Dtmf.ToneMs) : voice.SendAsync(repeaterCall);
            if (repeaterCall) RepeaterCall?.Invoke(true, false);
            UpdateState();
            TxResult result;
            try { result = await sending; }
            finally { WlanAudioPlayer.Muted = false; }
            if (IsDisposed) return;
            if (called) RepeaterCall?.Invoke(false, result.WasKeyed);
            called = dialing = false;
            string? text = result.MayStillTransmit ? L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!")
                : result.Error ?? (result.TimedOut ? L.T("Senden durch die Zeitbegrenzung beendet.") : null);
            if (text != null)
            {
                Show(text);
                if (!result.MayStillTransmit) Info?.Invoke(text); // die Warnung protokolliert schon der LiveController
            }
            UpdateState();
        }

        private void Show(string text) { message = text; messageUntil = Environment.TickCount64 + 10000; UpdateState(); }

        /// <summary>Anzeige und Mikrofon nachführen (zehnmal je Sekunde).</summary>
        private void UpdateState()
        {
            if (IsDisposed || Disposing) return;
            var c = LiveFuncStrip.Controller();
            bool seen = Visible && FindForm() is { WindowState: not FormWindowState.Minimized };
            if (voice.Active && !seen) voice.Abort(); // Reiter gewechselt oder Fenster minimiert
            rxLevel.Set(WlanAudioPlayer.LevelDb, WlanAudioPlayer.Muted ? L.T("stumm beim Senden") : !WlanAudioPlayer.Running ? L.T("aus") : WlanAudioPlayer.Silent ? L.T("kein Wiedergabegerät") : null);
            if (!canTransmit) return;

            var chosen = Microphone.SelectedItem as AudioInputDevice;
            microphone.Use(!demo && connected && (seen || voice.Active) && TxGuard.TxEnabled ? chosen : null);
            bool active = voice.Active, keyed = voice.Keyed;
            double call = keyed ? voice.CallLeft : 0;
            var tones = keyed ? voice.DtmfNow : null;
            int pace = dialing || tones != null ? 30 : 100; // ein DTMF-Ton dauert 100 ms: Im normalen Takt fiele manche Taste in der Anzeige aus
            if (timer.Interval != pace) timer.Interval = pace;
            string? progress = tones is { } now ? dialing ? L.F("{0} von {1}", now.Number, now.Count) : L.T("sendet") : null;
            if (!keyed) keyedAt = 0; else if (keyedAt == 0) keyedAt = Environment.TickCount64;
            Key.Set(active ? keyed ? PttKey.State.Sending : PttKey.State.Waiting : PttKey.State.Ready, keyed ? (int)((Environment.TickCount64 - keyedAt) / 1000) : 0, call, progress == null ? null : "DTMF · " + progress);
            Key.Enabled = active || connected && c is { Running: true, RadioOn: true };
            txLevel.Sending = keyed;
            if (call > 0 || tones is { Key: not '\0' }) txLevel.Set(VoiceTransmitter.CallDb, null); // DTMF: gleicher Spitzenpegel
            else if (tones != null) txLevel.Set(double.NegativeInfinity, null); else txLevel.Set(microphone.LevelDb, microphone.Device == null ? L.T("aus") : null);
            ShowRelay(active, call > 0);
            ShowDtmf(active, tones, progress, seen);
            if (message != null && Environment.TickCount64 > messageUntil) message = null;
            string? hint = quiet.Feed(keyed && !called && !dialing && tones == null, microphone.LevelDb, microphone.Gain, Environment.TickCount64) ?? (keyed ? voice.Notice : null);
            string text = message ?? (!TxGuard.TxEnabled ? ReceiverBar.LockedText
                : hint != null ? hint
                : keyed ? call > 0 ? L.T("Sendet den Rufton 1750 Hz über WLAN.") : tones != null || dialing ? L.T("Sendet DTMF über WLAN.") : (measured == null ? "" : measured + "  ·  ") + SendingText()
                : chosen == null ? L.T("Zuerst ein Mikrofon wählen.")
                : Fm ? noteFits || toneNote.Text.Length == 0 ? "" : "CTCSS: " + toneNote.Text // der Rest steht auf der Taste
                : L.T("Klick auf PTT startet und beendet das Senden. Oder Zeiger auf PTT und Leertaste halten."));
            var color = message != null || hint != null ? Theme.Current.Danger : Theme.Current.Muted;
            if (txNote.ForeColor != color) txNote.ForeColor = color;
            if (txNote.Text != text) { txNote.Text = text; tip.SetToolTip(txNote, text); }
        }

        private bool Fm => mode is '4' or 'B' or 'A';

        /// <summary>Zeile „Relais“: nur in FM, Werte vom Gerät.</summary>
        private void ShowRelay(bool active, bool calling)
        {
            bool fm = Fm;
            if (relayShown != fm) { relayShown = fm; PlaceCards(); }
            if (!fm) return;
            Call.Enabled = Key.Enabled;
            var kind = calling ? ButtonKind.Danger : ButtonKind.Normal;
            if (Call.Kind != kind) { Call.Kind = kind; Call.Invalidate(); }
            Ctcss.Enabled = Tone.Enabled = connected && !active && !keyed && Relay.Known;
            kind = Relay.On ? ButtonKind.Primary : ButtonKind.Normal;
            if (Ctcss.Kind != kind) { Ctcss.Kind = kind; Ctcss.Invalidate(); }
            int at = Array.FindIndex(LiveFuncs.Tones, t => RelayTone.Code(t) == Relay.Tone);
            if (!Tone.DroppedDown && Tone.SelectedIndex != at) Tone.SelectedIndex = at;
            string note = string.Join(" · ", new[] { Relay.Extra, Relay.FromChannel && Relay.Known ? L.T("vom Kanal") : "" }.Where(x => x.Length > 0));
            if (toneNote.Text != note) { toneNote.Text = note; tip.SetToolTip(toneNote, note); }
        }

        /// <summary>DTMF-Tastatur: in FM als Karte, im schmalen Fenster auf Knopfdruck.</summary>
        private void ShowDtmf(bool active, (int, int, char Key)? tones, string? progress, bool seen)
        {
            Dtmf.Follow(Key.Enabled, active && !called && !dialing, tones != null, dialing || called, tones?.Key ?? '\0');
            if (DtmfPopup.Visible && (!seen || !relayShown || three)) DtmfPopup.Hide();
            DtmfKey.Enabled = Key.Enabled;
            var kind = DtmfPopup.Visible ? ButtonKind.Primary : ButtonKind.Normal;
            if (DtmfKey.Kind != kind) { DtmfKey.Kind = kind; DtmfKey.Invalidate(); }
            string text = progress == null ? "" : dialing ? L.T("sendet") + " " + progress : progress;
            if (dtmfState.Text != text) dtmfState.Text = text;
            text = text.Length == 0 ? "DTMF" : "DTMF · " + text;
            if (DtmfPopup.Visible && DtmfPopup.Text != text) DtmfPopup.Text = text;
        }

        /// <summary>Mit dem Mikrofon am PC gilt die Taste COMP in der Leiste oben für das Programm.</summary>
        private void ChooseProcessor() { VoiceProcessor.Chosen = canTransmit && Offered && Microphone.SelectedItem is AudioInputDevice; }

        private void SaveProcessor()
        {
            if ((settings.Processor, settings.ProcessorLevel) == (VoiceProcessor.On, VoiceProcessor.Level)) return;
            (settings.Processor, settings.ProcessorLevel) = (VoiceProcessor.On, VoiceProcessor.Level);
            settings.Save();
        }

        private string SendingText()
        {
            string text = SendingMode();
            return voice.Compressing is > 0 and var level ? text + "  ·  " + L.F("COMP {0} im Programm", level) : text;
        }

        private string SendingMode()
        {
            char data = mode is '1' or '8' ? '8' : mode is '4' or 'B' or 'A' ? 'A' : 'C';
            return data == mode ? L.F("Sendet als {0} über WLAN.", RigProfiles.ModeName(mode)) : L.F("Sendet als {0} über WLAN, danach zurück auf {1}.", RigProfiles.ModeName(data), RigProfiles.ModeName(mode));
        }

        private void ShowValues()
        {
            volumeValue.Text = Volume.Value.ToString(CultureInfo.CurrentCulture) + " %";
            gainValue.Text = Gain.Value.ToString(CultureInfo.CurrentCulture) + " %";
        }

        /// <summary>Geräte neu lesen; ein gemerktes, das gerade fehlt, bleibt gemerkt.</summary>
        internal void FillLists()
        {
            filling = true;
            try
            {
                Fill(Output, L.T("Standardgerät von Windows"), listOutputs().Where(d => d.Id != IcomNetAudio.DeviceId), settings.Output);
                Fill(Microphone, L.T("Kein Mikrofon"), listInputs().Where(d => d.Id != IcomNetAudio.DeviceId), settings.Microphone);
            }
            finally { filling = false; }
            ChooseProcessor();
        }

        private static void Fill(ModernCombo box, string none, IEnumerable<object> devices, string wanted)
        {
            var items = devices.Prepend(none).ToArray();
            if (!box.Items.Cast<object>().SequenceEqual(items)) { box.Items.Clear(); box.Items.AddRange(items); }
            int at = wanted.Length == 0 ? 0 : Array.FindIndex(items, d => d.ToString() == wanted && d is not string);
            box.SelectedIndex = Math.Max(0, at);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceCards(); }

        /// <summary>Lage in der Fläche darunter. reservedHeight: So hoch liegt links oben die Karte „Empfang“ darauf, der Ton folgt darunter, „Senden“ steht rechts daneben.</summary>
        internal void Place(int reservedHeight, Point at, int width)
        {
            bool moved = reserved != reservedHeight;
            reserved = reservedHeight;
            if (Location != at || Width != width) { Location = at; Width = width; }
            if (moved) PlaceCards();
        }

        /// <summary>Abstand von Karte zu Karte, auch für „Empfang“ darüber.</summary>
        internal int Column(int width) => Wide(width) ? (width - DtmfWidth - Gap) / 2 : width / 2;
        private bool Wide(int width) => canTransmit && relayShown && width >= ThreeColumnsFrom;

        private void PlaceCards()
        {
            if (Key is null) return; // Aufruf aus dem Konstruktor der Basisklasse
            bool stacked = canTransmit && Width < OneColumnBelow;
            // Senden so hoch wie Empfang und Ton links zusammen; ohne die Karte „Empfang“ daneben knapp
            bool wide = Wide(Width), turned = wide != three;
            three = wide;
            int column = stacked ? Width : Column(Width), card = Math.Max(Px(240), column - Gap);
            // Empfang in zwei Zeilen statt drei, solange für den Regler neben der Überschrift genug bleibt
            bool flat = card >= Px(500) || card - Side - Px(54) - rxHead.Width - Edge - Px(96) >= Px(80);
            int rxHeight = flat ? Px(72) : Px(100);
            int high = stacked ? CardHeight : Math.Max(CardHeight, reserved + rxHeight);
            bool roomy = high >= Px(212);
            int wanted = stacked ? rxHeight + Gap + CardHeight + Gap : Math.Max(high, reserved + rxHeight) + Gap;
            if (Height != wanted) Height = wanted;
            // Raster wie die Karten darüber: gleich breit, rechts und unten 8 Abstand
            rx.SetBounds(0, stacked ? 0 : reserved, card, rxHeight);
            int right = card - Side;
            rxHead.Location = new Point(Edge, Px(8));
            if (flat)
            {
                // Lautstärke neben der Überschrift, Pegel neben der Ausgabe
                int x0 = rxHead.Right + Px(16);
                volumeName.SetBounds(x0, Px(4), Px(76), Px(24));
                Volume.SetBounds(x0 + Px(80), Px(5), right - Px(54) - x0 - Px(80), Px(22));
                volumeValue.SetBounds(right - Px(48), Px(4), Px(48), Px(24));
                int level = card < Px(500) ? Px(150) : Math.Max(Px(190), (right - Side - Caption) / 2 - Px(12));
                Row(outputName, Output, Px(34), right - level - Px(12));
                rxLevel.SetBounds(right - level, Px(38), level, Px(24));
            }
            else
            {
                int bar = Math.Max(rxHead.Right + Px(16), Side + Caption + Px(22)); // Pegel neben der Überschrift, beginnt wie die Bahn darunter
                rxLevel.SetBounds(bar, Px(4), Math.Max(0, right - bar), Px(24));
                Row(outputName, Output, Px(32), right);
                Row(volumeName, Volume, volumeValue, Px(67), right);
            }
            if (!canTransmit) return;
            tx.SetBounds(stacked ? 0 : column, stacked ? rxHeight + Gap : 0, card, high);
            int key = three ? Px(140) : Math.Min(KeyWidth, card / 3), gainTop = roomy ? Px(72) : Px(67), levelTop = roomy ? Px(102) : Px(93), relay = roomy ? Px(138) : RelayTop;
            Key.SetBounds(right - key, Px(32), key, roomy ? Px(94) : RelayTop - Px(8) - Px(32));
            int end = right;
            right -= key + Side;
            txHead.Location = new Point(Edge, Px(8));
            // schmale Karte: Spalte der Namen nur so breit wie nötig, der Platz gehört den Reglern
            int names = card >= Px(480) ? Caption : Math.Min(Caption, new[] { microphoneName, gainName, txLevelName, relayName }.Max(l => l.PreferredWidth) + Px(10));
            Row(microphoneName, Microphone, Px(32), right, names);
            Row(gainName, Gain, gainValue, gainTop, right, names);
            Row(txLevelName, txLevel, levelTop, right, names);
            foreach (var c in new Control[] { relayName, Call, Ctcss, Tone }) c.Visible = relayShown;
            DtmfKey.Visible = relayShown && !three;
            dtmfCard.Visible = three;
            noteFits = false;
            bool inHead = relayShown && !roomy;
            txNote.TextAlign = inHead ? ContentAlignment.MiddleRight : ContentAlignment.TopLeft;
            // ohne Platz darunter steht der Hinweis in FM neben der Überschrift
            if (inHead) txNote.SetBounds(txHead.Right + Px(10), 1, end - txHead.Right - Px(10), Px(30));
            else txNote.SetBounds(Edge, !roomy ? Px(124) : relayShown ? Px(178) : relay, end - Edge, Px(32));
            if (turned) ColumnsChanged?.Invoke();
            if (!relayShown) { toneNote.Visible = false; return; }
            int button = three ? 0 : Px(64) + Px(6); // Knopf „DTMF“
            bool tight = end < Side + names + Px(292) + button, bare = tight && end < Side + names + Px(232) + button; // ganz schmal: ohne das Wort „Relais“
            string call = tight ? "1750 Hz" : L.T("Rufton 1750 Hz");
            if (Call.Text != call) Call.Text = call;
            relayName.SetBounds(Edge, relay + Px(3), names - Px(6), Px(24));
            relayName.Visible = !bare;
            int x = bare ? Edge : Side + names;
            Call.SetBounds(x, relay, tight ? Px(72) : Px(124), Px(30));
            x += Call.Width + (tight ? Px(4) : Px(12));
            Ctcss.SetBounds(x, relay, Px(64), Px(30));
            x += Ctcss.Width + Px(4);
            Tone.SetBounds(x, relay, Px(88), Tone.Height);
            x += Tone.Width + Px(8);
            if (!three) { DtmfKey.SetBounds(x - Px(2), relay, Px(64), Px(30)); x = DtmfKey.Right + Px(8); }
            noteFits = end - x >= Px(70);
            toneNote.Visible = noteFits;
            toneNote.SetBounds(Math.Min(x, end), relay + Px(7), Math.Max(0, end - x), Px(20));
            if (!three) return;
            dtmfCard.SetBounds(2 * column, 0, Width - 2 * column - Gap, high);
            dtmfHead.Location = new Point(Edge, Px(8));
            dtmfState.SetBounds(dtmfHead.Right + Px(8), Px(4), dtmfCard.Width - Side - dtmfHead.Right - Px(8), Px(24));
            if (Dtmf.Parent != dtmfCard) { Dtmf.Dock = DockStyle.None; dtmfCard.Controls.Add(Dtmf); }
            Dtmf.SetBounds(Side, Px(32), dtmfCard.Width - 2 * Side, high - Px(32) - Px(10));
        }

        /// <summary>Zeile mit Regler und Wert.</summary>
        private static void Row(Label name, MiniSlider slider, Label value, int y, int end, int? names = null)
        {
            name.SetBounds(Edge, y, (names ?? Caption) - Px(6), Px(24));
            slider.SetBounds(Side + (names ?? Caption), y + 1, Math.Max(Px(60), end - Px(54) - Side - (names ?? Caption)), Px(22));
            value.SetBounds(end - Px(48), y, Px(48), Px(24));
        }

        private static void Row(Label name, Control field, int y, int end, int? names = null)
        {
            name.SetBounds(Edge, y + (field is ModernCombo ? Px(3) : 0), (names ?? Caption) - Px(6), Px(24));
            field.SetBounds(Side + (names ?? Caption), y, Math.Max(Px(60), end - Side - (names ?? Caption)), field is ModernCombo ? field.Height : Px(24));
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            Dtmf.ApplyTheme();
            DtmfPopup.ApplyTheme();
            foreach (var card in canTransmit ? new[] { rx, tx, dtmfCard } : new[] { rx })
            {
                card.BackColor = t.Surface;
                foreach (Control c in card.Controls)
                {
                    if (c is DtmfPad) continue;
                    if (c is ModernButton) { c.BackColor = t.Surface; c.Invalidate(); continue; }
                    c.BackColor = c is ModernCombo ? t.Surface2 : t.Surface;
                    c.ForeColor = c == rxHead || c == txHead || c == txNote || c == toneNote || c == dtmfHead ? t.Muted : c == dtmfState ? t.Danger : c == volumeValue || c == gainValue ? t.Accent : t.Text;
                    c.Invalidate();
                }
                card.Invalidate();
            }
        }

        // Fenster verliert den Fokus: sofort zurück auf Empfang
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Attach(FindForm()); }
        protected override void OnHandleDestroyed(EventArgs e) { voice.Abort(); Attach(null); base.OnHandleDestroyed(e); }

        private void Attach(Form? next)
        {
            if (form == next) return;
            if (form != null) form.Deactivate -= OnDeactivate;
            form = next;
            if (form != null) form.Deactivate += OnDeactivate;
        }

        private void OnDeactivate(object? sender, EventArgs e)
        {
            if (!DtmfPopup.Visible || !IsHandleCreated) { Released(); return; }
            // zwischen Hauptfenster und DTMF-Fenster gewechselt: weiter senden. Welches Fenster folgt, steht erst nach diesem Ereignis fest.
            BeginInvoke(() => { if (Form.ActiveForm is not { } next || next != DtmfPopup && next != form) Released(); });
        }

        private void Released() { voice.Abort(); Key.Release(); }

        private void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(() => { if (!IsDisposed) a(); }); }
            catch (InvalidOperationException) { } // Fenster wird gerade geschlossen
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { VoiceProcessor.Changed -= SaveProcessor; VoiceProcessor.Chosen = false; timer.Dispose(); voice.Abort(); microphone.Dispose(); tip.Dispose(); DtmfPopup.Dispose(); Dtmf.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Knopf nur für die Maus: Er nimmt nie die Eingabe an, sonst löste die Leertaste nach einem Klick das Senden noch einmal aus.</summary>
    internal sealed class MouseButton : ModernButton
    {
        internal MouseButton(string text) : base(text) { SetStyle(ControlStyles.Selectable, false); TabStop = false; }
        /// <summary>Klick im Selbsttest (PerformClick geht nur bei Knöpfen, die die Eingabe annehmen).</summary>
        internal void Press() { if (Enabled && Visible) OnClick(EventArgs.Empty); }
    }

    /// <summary>
    /// Taste zum Sprechen: Ein Klick sendet, der nächste beendet. Steht der Mauszeiger darauf, sendet auch die Leertaste, solange sie gehalten wird, egal wo
    /// gerade die Eingabe steht (Wunsch DG1MLK 2027-01-02). Verlässt der Zeiger die Taste, gilt die Leertaste als losgelassen.
    /// </summary>
    internal sealed class PttKey : Control, IMessageFilter
    {
        internal enum State { Ready, Waiting, Sending }
        /// <summary>Klick oder Leertaste gedrückt: Senden beginnen, läuft es schon, beenden.</summary>
        internal event Action? Toggled;
        /// <summary>Leertaste losgelassen oder Zeiger weg: Senden beenden.</summary>
        internal event Action? Released;
        /// <summary>Der Zeiger steht auf der sichtbaren Taste und das Fenster ist vorn. Im Selbsttest ersetzt.</summary>
        internal Func<bool> Over;

        private const int WmKeyDown = 0x100, WmKeyUp = 0x101, VkSpace = 0x20;
        private readonly Font big = new("Segoe UI Semibold", 18f), mid = new("Segoe UI Semibold", 10f), small = new("Segoe UI", 9f);
        private State state;
        private int seconds;
        /// <summary>Rest des Ruftons in Zehntelsekunden, 0 = keiner.</summary>
        private int call;
        /// <summary>Text während einer DTMF-Folge, sonst null.</summary>
        private string? tones;
        /// <summary>swallow: Dieser Druck der Leertaste gehört der Taste PTT, auch wenn der Zeiger sie inzwischen verlassen hat (sonst schriebe die Wiederholung Leerzeichen).</summary>
        private bool held, swallow, hover;

        internal PttKey()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);
            Cursor = Cursors.Hand;
            Over = PointerOver;
        }

        internal State Shown => state;

        internal void Set(State next, int seconds, double callSeconds = 0, string? toneText = null)
        {
            if (held && !Over()) Release();
            int tenths = (int)Math.Ceiling(callSeconds * 10);
            if (state == next && this.seconds == seconds && call == tenths && tones == toneText) return;
            (state, this.seconds, call, tones) = (next, seconds, tenths, toneText);
            Invalidate();
        }

        private bool PointerOver()
        {
            if (!Visible || FindForm() is not { } form || Form.ActiveForm != form) return false;
            var at = Cursor.Position;
            for (Control? c = this; c != null; c = c.Parent) // auch der herausgerollte Teil zählt nicht
                if (!c.RectangleToScreen(c.ClientRectangle).Contains(at)) return false;
            return true;
        }

        internal void Press() { if (Enabled) Toggled?.Invoke(); }

        /// <summary>Leertaste gilt als losgelassen.</summary>
        internal void Release() { if (!held) return; held = false; Invalidate(); Released?.Invoke(); }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg is not (WmKeyDown or WmKeyUp) || (int)m.WParam != VkSpace) return false;
            if (m.Msg == WmKeyUp)
            {
                if (!swallow) return false;
                swallow = false;
                Release();
                return true;
            }
            if (((long)m.LParam & 1 << 30) != 0) return swallow || Over(); // Tastenwiederholung
            Release(); // ein verlorenes Loslassen nachholen
            swallow = ModifierKeys == Keys.None && Over();
            if (!swallow) return false;
            if (Enabled) { held = true; Invalidate(); Toggled?.Invoke(); }
            return true;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Application.AddMessageFilter(this); }
        protected override void OnHandleDestroyed(EventArgs e) { Application.RemoveMessageFilter(this); Release(); base.OnHandleDestroyed(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Press(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; if (!Over()) Release(); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) Release(); Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnVisibleChanged(EventArgs e) { if (!Visible) Release(); base.OnVisibleChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? t.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool sending = state == State.Sending;
            var face = sending ? t.Danger : !Enabled ? Theme.Mix(t.Surface2, t.Surface, 0.55f) : hover || held ? t.Hover : t.Surface2;
            ModernButton.PaintFace(g, ClientRectangle, face, Px(10));
            var ink = sending ? Color.White : Enabled ? t.Text : t.Muted;
            string line = sending && call > 0 ? L.F("Rufton · noch {0:0.0} s", call / 10.0) : sending && tones != null ? tones : sending ? L.T("sendet") + " · " + seconds / 60 + ":" + (seconds % 60).ToString("00", CultureInfo.InvariantCulture) : state == State.Waiting ? L.T("schaltet um …") : L.T("Klick = senden");
            string below = sending ? held ? L.T("loslassen = Ende") : L.T("Klick = Ende") : state == State.Waiting ? "" : L.T("oder Leertaste halten");
            const TextFormatFlags Center = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (Height < Px(60)) // eine Zeile (Reiter Satelliten)
            {
                var flat = sending ? t.Danger : !Enabled ? Theme.Mix(t.Accent, t.Surface, 0.55f) : hover || held ? t.AccentHover : t.Accent;
                using (var b = new SolidBrush(Parent?.BackColor ?? t.Surface)) g.FillRectangle(b, ClientRectangle);
                ModernButton.PaintFace(g, ClientRectangle, flat, Px(6));
                TextRenderer.DrawText(g, sending ? line + "  ·  " + below : state == State.Waiting ? line : "PTT", sending || state == State.Waiting ? small : mid, ClientRectangle, Enabled || sending ? Color.White : t.Muted, Center | TextFormatFlags.VerticalCenter);
                return;
            }
            int top = Math.Max(0, (Height - Px(72)) / 2);
            TextRenderer.DrawText(g, "PTT", big, new Rectangle(0, top, Width, Px(34)), ink, Center | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, line, small, new Rectangle(Px(2), top + Px(35), Width - Px(4), Px(18)), sending ? Color.White : t.Muted, Center);
            TextRenderer.DrawText(g, below, small, new Rectangle(Px(2), top + Px(53), Width - Px(4), Px(18)), sending ? Theme.Mix(Color.White, t.Danger, 0.2f) : t.Muted, Center);
        }

        protected override void Dispose(bool disposing) { if (disposing) { big.Dispose(); mid.Dispose(); small.Dispose(); } base.Dispose(disposing); }
    }

    /// <summary>Pegelbalken von −60 bis 0 dBFS mit Marke bei −12, daneben der Wert.</summary>
    internal sealed class LevelBar : Control
    {
        private static readonly int TextWidth = Px(116);
        private const double LowDb = -60, MarkDb = -12;
        private readonly Font font = new("Segoe UI", 8.5f);
        private double level = double.NegativeInfinity;
        private string text = "";
        internal bool Sending;

        internal LevelBar() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }

        /// <param name="instead">Text statt des Werts, dann ist der Balken leer.</param>
        internal void Set(double db, string? instead)
        {
            if (instead != null) db = double.NegativeInfinity;
            string next = instead ?? (db < LowDb ? L.T("kein Ton") : Math.Round(db).ToString("0", CultureInfo.CurrentCulture).Replace('-', '−') + " dBFS");
            if (next == text && Math.Abs(Part(db) - Part(level)) < 0.004) return;
            (level, text) = (db, next);
            Invalidate();
        }

        private static double Part(double db) => double.IsNegativeInfinity(db) ? 0 : Math.Clamp((db - LowDb) / -LowDb, 0, 1);

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? t.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int width = Math.Max(Px(20), Width - TextWidth), y = Height / 2 - Px(4);
            using (var path = Theme.RoundRect(new RectangleF(0, y, width, Px(8)), Px(4)))
            {
                using (var b = new SolidBrush(t.Surface2)) g.FillPath(b, path);
                g.SetClip(path);
                using (var b = new SolidBrush(Sending ? t.Danger : level > -1 ? t.Warn : t.Success)) g.FillRectangle(b, 0, y, (float)(width * Part(level)), Px(8));
                using (var b = new SolidBrush(t.Muted)) g.FillRectangle(b, (float)(width * Part(MarkDb)), y, Px(2), Px(8));
                g.ResetClip();
            }
            TextRenderer.DrawText(g, text, font, new Rectangle(width + Px(8), 0, TextWidth - Px(8), Height), t.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing) { if (disposing) font.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Gemerkte Wahl je Fenster; Zeilen: Ausgabe, Lautstärke, Mikrofon, Verstärkung, Sprachprozessor fürs PC-Mikrofon (1 = ein) und seine Stufe; die letzten zwei fehlen in älteren Dateien.</summary>
    internal sealed class LiveAudioSettings(string? file)
    {
        internal string Output = "", Microphone = "";
        internal int Volume = 80, Gain = 50, ProcessorLevel = 5;
        internal bool Processor;

        internal void Load()
        {
            try
            {
                if (file is null || !File.Exists(file)) return;
                var l = File.ReadAllLines(file);
                if (l.Length < 4) return;
                (Output, Microphone) = (l[0], l[2]);
                (Volume, Gain) = (Percent(l[1], Volume), Percent(l[3], Gain, PcMicrophone.MaxGain));
                if (l.Length >= 6) (Processor, ProcessorLevel) = (l[4] == "1", Percent(l[5], ProcessorLevel, SpeechCompressor.MaxLevel));
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }

        private static int Percent(string text, int otherwise, int max = 100) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v <= max ? v : otherwise;

        internal void Save()
        {
            if (file is null) return;
            try { SafeFile.WriteAllLines(file, [Output, Volume.ToString(CultureInfo.InvariantCulture), Microphone, Gain.ToString(CultureInfo.InvariantCulture), Processor ? "1" : "0", ProcessorLevel.ToString(CultureInfo.InvariantCulture)]); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        }
    }
}
