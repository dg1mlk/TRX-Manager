#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalSpectrum : Control
{
    private const int Bins = 256;
    internal const int History = 72;
    /// <summary>Ende der Anzeige: Alle Decoder und Sendearten arbeiten darunter. Die Erkennung rechnet getrennt davon.</summary>
    internal const int MaxHz = 3000;
    private const int Ticks = MaxHz / 1000;
    private readonly ToolTip tuningTip = new ModernTip();
    private readonly Bitmap waterfall = new(Bins, History, PixelFormat.Format32bppArgb);
    private readonly int[] colors = new int[Bins];
    private readonly PointF[] trace = new PointF[Bins];
    private readonly SpectrumSmoother smoother = new();
    private SpectrumSpeed speed = SpectrumPace.Load();
    private readonly ContextMenuStrip speedMenu = new() { Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable()) };
    /// <summary>Kleine Auswahl oben rechts im Spektrum.</summary>
    private readonly Button speedButton = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlatStyle = FlatStyle.Flat, TabStop = false, Cursor = Cursors.Hand,
        ForeColor = Color.FromArgb(178, 205, 220), BackColor = Color.FromArgb(20, 38, 54), Padding = Padding.Empty, Margin = Padding.Empty
    };
    private float[] levels = [];
    private int row;
    private float rms;
    private double firstTone, secondTone;
    private string radio = "";
    private bool tuningEnabled;
    private static readonly Color TxColor = Color.FromArgb(255, 122, 92);

    /// <summary>DXpedition mit Fox/Hound: ihr Bereich, der Bereich zum Anrufen und der eigene Sendeton; 0 = aus.</summary>
    internal double CallTone { get => callTone; set { if (callTone == value) return; callTone = value; Invalidate(); } }
    private double callTone;
    /// <summary>Oberes Ende des Bereichs zum Anrufen.</summary>
    internal int CallTop { get => callTop; set { if (callTop == value) return; callTop = value; Invalidate(); } }
    private int callTop = FoxTone.CallTo;

    private void DrawDxpedition(Graphics g, int width, int plotHeight)
    {
        using var small = new Font("Segoe UI", 8.5f);
        Band(300, 900, Color.FromArgb(226, 166, 60), L.T("DXpedition"));
        Band(FoxTone.CallFrom, callTop, Color.FromArgb(143, 184, 250), L.T("hier anrufen"));
        float x = (float)(callTone * width / MaxHz);
        var red = Color.FromArgb(229, 83, 75);
        using (var pen = new Pen(red, 2)) g.DrawLine(pen, x, 46, x, plotHeight);
        string text = $"TX {callTone:0}";
        int w = TextRenderer.MeasureText(text, small, Size.Empty, TextFormatFlags.NoPadding).Width + 10;
        var r = new Rectangle((int)Math.Min(x + 4, width - w), 48, w, 17);
        using (var fill = new SolidBrush(red)) g.FillRectangle(fill, r);
        TextRenderer.DrawText(g, text, small, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        void Band(int from, int to, Color color, string name)
        {
            var area = Rectangle.FromLTRB(from * width / MaxHz, 27, to * width / MaxHz, 45);
            using (var fill = new SolidBrush(Theme.Mix(BackColor, color, 0.25f))) g.FillRectangle(fill, area);
            TextRenderer.DrawText(g, name, small, area, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Zeigt gerade den eigenen Sendeton statt des Empfangs.</summary>
    internal bool Transmitting { get; private set; }

    /// <summary>Bild vor dem Senden; null = leer.</summary>
    private (Bitmap Waterfall, float[] Levels, float Rms, int Row)? before;

    /// <summary>
    /// Umschalten zwischen Empfang und eigenem Sendeton. Am Ende steht wieder das Bild von vor dem Senden da; der Empfang setzt es fort.
    /// So bleibt das Sendesignal auch dann nicht stehen, wenn danach kein Ton mehr hereinkommt.
    /// </summary>
    internal void SetTransmitting(bool on)
    {
        if (Transmitting == on) return;
        Transmitting = on;
        if (on) before = ((Bitmap)waterfall.Clone(), levels, rms, row);
        levels = [];
        rms = 0;
        if (!on)
        {
            using (var graphics = Graphics.FromImage(waterfall))
            {
                graphics.Clear(BackColor);
                if (before is { } old)
                {
                    graphics.DrawImage(old.Waterfall, new Rectangle(0, 0, Bins, History), 0, 0, Bins, History, GraphicsUnit.Pixel);
                    (levels, rms, row) = (old.Levels, old.Rms, old.Row);
                }
            }
            Forget();
        }
        ShowTip();
        Invalidate();
    }

    private void Forget() { before?.Waterfall.Dispose(); before = null; }

    /// <summary>Für den Selbsttest: Kurve und Wasserfall als Vergleichswert.</summary>
    internal string Picture()
    {
        var hash = new HashCode();
        for (int y = 0; y < History; y++) for (int x = 0; x < Bins; x++) hash.Add(waterfall.GetPixel(x, (y + row) % History).ToArgb());
        foreach (float level in levels) hash.Add(level);
        return $"{hash.ToHashCode():X8} {levels.Length} {rms:0.0000}";
    }

    /// <summary>Für den Selbsttest: Frequenz der höchsten Stelle der Kurve, 0 = keine Kurve.</summary>
    internal double Peak => levels.Length == 0 ? 0 : (Array.IndexOf(levels, levels.Max()) + 1) * MaxHz / (double)Bins;

    private void ShowTip() => tuningTip.SetToolTip(this,
        Transmitting ? L.T("TX-Audio: der Ton, den das Programm an das Gerät schickt – nicht das, was das Gerät abstrahlt.")
        : tuningEnabled ? L.T("Klick: Tonfrequenz für den Decoder übernehmen") : null);

    internal event Action<double>? FrequencySelected;

    internal void EnableTuning(bool enabled)
    {
        tuningEnabled = enabled;
        Cursor = enabled ? Cursors.Cross : Cursors.Default;
        ShowTip();
    }

    internal static double FrequencyAt(int x, int width)
    {
        int right = Math.Max(1, width - 1);
        return MaxHz * (Math.Clamp(x, 0, right) / (double)right);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && tuningEnabled && ClientSize.Width > 1)
            FrequencySelected?.Invoke(FrequencyAt(e.X, ClientSize.Width));
    }

    public DigitalSpectrum()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Top;
        Height = 162;
        AccessibleName = L.T("Audio-Spektrum und Wasserfall");
        BackColor = Color.FromArgb(10, 18, 28);
        ForeColor = Color.FromArgb(90, 211, 250);
        speedButton.FlatAppearance.BorderSize = 0;
        speedButton.Click += (_, _) => OpenSpeedMenu();
        speedButton.SizeChanged += (_, _) => PlaceSpeed();
        tuningTip.SetToolTip(speedButton, L.T("Tempo von Spektrum und Wasserfall beim Empfang. Die Decoder arbeiten davon unabhängig."));
        Controls.Add(speedButton);
        ShowSpeed();
        Reset();
    }

    private static string SpeedName(SpectrumSpeed value) => value switch { SpectrumSpeed.Slow => L.T("langsam"), SpectrumSpeed.Fast => L.T("schnell"), _ => L.T("mittel") };

    private void ShowSpeed() { speedButton.Text = SpeedName(speed) + " ▾"; PlaceSpeed(); }

    internal void ApplyTheme()
    {
        speedButton.ForeColor = Color.FromArgb(178, 205, 220);
        speedButton.BackColor = BackColor;
        Invalidate();
    }

    private void PlaceSpeed() => speedButton.Location = new Point(Math.Max(0, ClientSize.Width - speedButton.Width - 2), 2);
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); PlaceSpeed(); }

    private void OpenSpeedMenu()
    {
        var t = Theme.Current;
        speedMenu.BackColor = t.Surface2;
        while (speedMenu.Items.Count > 0) speedMenu.Items[0].Dispose();
        foreach (var value in new[] { SpectrumSpeed.Slow, SpectrumSpeed.Medium, SpectrumSpeed.Fast })
            speedMenu.Items.Add(new ToolStripMenuItem(SpeedName(value), null, (_, _) => { Speed = value; SpectrumPace.Save(value); }) { Checked = value == speed, ForeColor = t.Text });
        speedMenu.Show(speedButton, 0, speedButton.Height);
    }

    /// <summary>Gilt sofort für die nächsten Zeilen, das bisherige Bild bleibt.</summary>
    internal SpectrumSpeed Speed { get => speed; set { speed = value; ShowSpeed(); } }

    public void Reset()
    {
        Forget();
        smoother.Reset();
        levels = [];
        rms = 0;
        row = 0;
        MarkTones(0, 0);
        using var graphics = Graphics.FromImage(waterfall);
        graphics.Clear(BackColor);
        Invalidate();
    }

    /// <summary>Eigener Sendeton: jedes Spektrum sofort zeigen.</summary>
    public void UpdateData(float[] spectrum, float inputLevel)
    {
        levels = spectrum;
        rms = inputLevel;
        AddLine(spectrum);
        Invalidate();
    }

    /// <summary>Empfang: im gewählten Tempo. time = Zeit im Empfangston in s.</summary>
    internal void Receive(float[] spectrum, float inputLevel, double time)
    {
        var (curve, level, line) = smoother.Add(spectrum, inputLevel, time, SpectrumPace.For(speed));
        if (curve is not null) (levels, rms) = (curve, level);
        if (line is not null) AddLine(line);
        if (curve is not null || line is not null) Invalidate();
    }

    private void AddLine(float[] spectrum)
    {
        for (int i = 0; i < Bins; i++)
        {
            float strength = NormalizeLevel(spectrum[i]);
            colors[i] = Transmitting ? Color.FromArgb((int)(37 + 218 * Math.Clamp(strength * 1.3f, 0, 1)), (int)(20 + 180 * strength * strength), (int)(24 + 110 * strength * strength)).ToArgb()
                : Color.FromArgb(
                (int)(15 + 240 * Math.Clamp((strength - .52f) * 2.1f, 0, 1)),
                (int)(24 + 230 * strength),
                (int)(37 + 200 * Math.Clamp(strength * 1.65f, 0, 1))).ToArgb();
        }
        row = (row + History - 1) % History;
        var pixels = waterfall.LockBits(new Rectangle(0, row, Bins, 1), ImageLockMode.WriteOnly, waterfall.PixelFormat);
        try { Marshal.Copy(colors, 0, pixels.Scan0, Bins); }
        finally { waterfall.UnlockBits(pixels); }
    }

    public void MarkTones(double primary, double secondary)
    {
        firstTone = primary;
        secondTone = secondary;
        Invalidate();
    }

    public void SetRadio(RadioStatus state)
    {
        string next = state.Valid ? $"{RigControl.FormatMHz(state.FrequencyHz)} MHz · {MemoryFields.ModeText(state.Mode)}" : "";
        if (next == radio) return;
        radio = next;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int width = Math.Max(1, ClientSize.Width - 1);
        int height = Height;
        int waterfallHeight = Math.Min(2 * History, height / 2);
        int plotHeight = Math.Max(1, height - waterfallHeight - 22);
        var graphics = e.Graphics;
        using var grid = new Pen(Color.FromArgb(31, 66, 87));
        for (int i = 0; i <= Ticks; i++)
            graphics.DrawLine(grid, i * width / Ticks, 0, i * width / Ticks, plotHeight);
        for (int i = 1; i < 4; i++)
            graphics.DrawLine(grid, 0, i * plotHeight / 4, width, i * plotHeight / 4);

        if (levels.Length == Bins)
        {
            for (int i = 0; i < Bins; i++)
                trace[i] = new PointF((i + 1) * width / (float)Bins, plotHeight * (1 - NormalizeLevel(levels[i])));
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Transmitting ? TxColor : ForeColor, 1.5f);
            graphics.DrawLines(pen, trace);
            graphics.SmoothingMode = SmoothingMode.None;
        }

        using var marker = new Pen(Color.FromArgb(255, 195, 86));
        foreach (double tone in new[] { firstTone, secondTone })
        {
            if (tone is <= 0 or > MaxHz) continue;
            float x = (float)(tone * width / MaxHz);
            graphics.DrawLine(marker, x, 0, x, plotHeight);
        }

        if (callTone > 0) DrawDxpedition(graphics, width, plotHeight);

        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        int firstHeight = (History - row) * waterfallHeight / History;
        if (firstHeight > 0) graphics.DrawImage(waterfall, new Rectangle(0, plotHeight, width + 1, firstHeight),
            0, row, Bins, History - row, GraphicsUnit.Pixel);
        if (row > 0) graphics.DrawImage(waterfall,
            new Rectangle(0, plotHeight + firstHeight, width + 1, waterfallHeight - firstHeight),
            0, 0, Bins, row, GraphicsUnit.Pixel);

        using var label = new SolidBrush(Color.FromArgb(178, 205, 220));
        for (int i = 0; i <= Ticks; i++)
            graphics.DrawString($"{i} kHz", Font, label, i * Math.Max(0, width - 35) / (float)Ticks, height - 19);
        string title = Transmitting ? "TX-Audio" : "Audio";
        var readout = levels.Length > 0 ? $"{title} · {20 * Math.Log10(Math.Max(.0001, rms)):0} dBFS" : title;
        if (radio.Length > 0) readout += "  ·  " + radio;
        using var heading = new SolidBrush(!Transmitting ? label.Color : TxColor);
        graphics.DrawString(readout, Font, heading, 8, 6);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tuningTip.Dispose();
            speedMenu.Dispose();
            waterfall.Dispose();
            Forget();
        }
        base.Dispose(disposing);
    }

    private static float NormalizeLevel(float amplitude) =>
        Math.Clamp((20 * MathF.Log10(Math.Max(.0001f, amplitude)) + 70) / 70, 0, 1);
}

