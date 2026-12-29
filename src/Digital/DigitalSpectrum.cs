#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class DigitalSpectrum : Control
{
    private const int Bins = 256;
    private const int History = 72;
    internal const int MaxHz = 5000;
    private readonly ToolTip tuningTip = new();
    private readonly Bitmap waterfall = new(Bins, History, PixelFormat.Format32bppArgb);
    private readonly int[] colors = new int[Bins];
    private readonly PointF[] trace = new PointF[Bins];
    private float[] levels = [];
    private int row;
    private float rms;
    private double firstTone, secondTone;
    private string radio = "";
    private bool tuningEnabled;
    private static readonly Color TxColor = Color.FromArgb(255, 122, 92);

    /// <summary>Zeigt gerade den eigenen Sendeton statt des Empfangs.</summary>
    internal bool Transmitting { get; private set; }

    /// <summary>Umschalten zwischen Empfang und eigenem Sendeton; der Wasserfall läuft weiter.</summary>
    internal void SetTransmitting(bool on)
    {
        if (Transmitting == on) return;
        Transmitting = on;
        levels = [];
        rms = 0;
        ShowTip();
        Invalidate();
    }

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
        Reset();
    }

    public void Reset()
    {
        levels = [];
        rms = 0;
        row = 0;
        MarkTones(0, 0);
        using var graphics = Graphics.FromImage(waterfall);
        graphics.Clear(BackColor);
        Invalidate();
    }

    public void UpdateData(float[] spectrum, float inputLevel)
    {
        levels = spectrum;
        rms = inputLevel;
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
        Invalidate();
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
        int waterfallHeight = Math.Min(2 * History, Height / 2);
        int plotHeight = Math.Max(1, Height - waterfallHeight - 22);
        var graphics = e.Graphics;
        using var grid = new Pen(Color.FromArgb(31, 66, 87));
        for (int i = 0; i <= 5; i++)
            graphics.DrawLine(grid, i * width / 5, 0, i * width / 5, plotHeight);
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

        graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        int firstHeight = (History - row) * waterfallHeight / History;
        if (firstHeight > 0) graphics.DrawImage(waterfall, new Rectangle(0, plotHeight, width + 1, firstHeight),
            0, row, Bins, History - row, GraphicsUnit.Pixel);
        if (row > 0) graphics.DrawImage(waterfall,
            new Rectangle(0, plotHeight + firstHeight, width + 1, waterfallHeight - firstHeight),
            0, 0, Bins, row, GraphicsUnit.Pixel);

        using var label = new SolidBrush(Color.FromArgb(178, 205, 220));
        for (int i = 0; i <= 5; i++)
            graphics.DrawString($"{i} kHz", Font, label, i * Math.Max(0, width - 35) / 5f, Height - 19);
        string title = Transmitting ? "TX-Audio" : "Audio";
        var readout = levels.Length > 0 ? $"{title} · {20 * Math.Log10(Math.Max(.0001, rms)):0} dBFS" : title;
        if (radio.Length > 0) readout += "  ·  " + radio;
        using var heading = new SolidBrush(Transmitting ? TxColor : label.Color);
        graphics.DrawString(readout, Font, heading, 8, 6);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tuningTip.Dispose();
            waterfall.Dispose();
        }
        base.Dispose(disposing);
    }

    private static float NormalizeLevel(float amplitude) =>
        Math.Clamp((20 * MathF.Log10(Math.Max(.0001f, amplitude)) + 70) / 70, 0, 1);
}

