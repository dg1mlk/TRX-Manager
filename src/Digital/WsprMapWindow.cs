// Eigenes Fenster für die Weltkarte der WSPR-Rapporte. Läuft mit der Liste mit, merkt sich Lage und Größe.
#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class WsprMapWindow : Form
{
    private readonly ModernButton world = new(L.T("Ganze Welt")), around = new(L.T("Auf Stationen zoomen")), smaller = new("−"), larger = new("+");
    private readonly Label state = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
    private readonly FlowLayoutPanel buttons = new() { Dock = DockStyle.Left, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
    private readonly Panel bar = new() { Dock = DockStyle.Top, Height = Px(50), Padding = new Padding(Px(10), Px(8), Px(10), Px(8)) };
    private readonly bool remember;
    internal WsprFilterBar Filters { get; } = new(24) { Height = Px(34), Margin = Padding.Empty };

    internal WsprMapView View { get; } = new(large: true) { Dock = DockStyle.Fill };
    private static string PlaceFile => AppPaths.WindowFile("wspr-karte.txt");

    /// <param name="remember">Lage und Größe lesen und speichern; aus bei Bildvorschau und Selbsttest.</param>
    internal WsprMapWindow(bool remember)
    {
        this.remember = remember;
        Font = new Font("Segoe UI", 9.5f);
        Icon = AppIcon.Shared;
        smaller.Width = larger.Width = Px(38);
        smaller.AccessibleName = L.T("Verkleinern");
        larger.AccessibleName = L.T("Vergrößern");
        buttons.Controls.AddRange([Filters, world, around, smaller, larger]);
        bar.Controls.AddRange([state, buttons]);
        Controls.AddRange([View, bar]);
        world.Click += (_, _) => View.ShowWorld();
        around.Click += (_, _) => View.ShowStations();
        smaller.Click += (_, _) => View.ZoomBy(1 / 1.5);
        larger.Click += (_, _) => View.ZoomBy(1.5);
        var tips = new ModernTip();
        foreach (var b in new[] { world, around, smaller, larger })
            tips.SetToolTip(b, L.T("Mausrad: Größe  ·  Ziehen: verschieben  ·  Doppelklick: ganze Welt\nKlick auf eine Station: in der Liste zeigen. Der dunkle Teil der Karte liegt in der Nacht."));
        // alle Bedienelemente ganz zu sehen, in jeder Sprache
        MinimumSize = new Size(buttons.Controls.Cast<Control>().Sum(c => c.Width + c.Margin.Horizontal) + Px(44), Px(360));
        Place();
        HandleCreated += (_, _) => Theme.ApplyTitleBar(this, Theme.Current.IsDark);
        FormClosing += (_, _) => Remember();
        ResizeEnd += (_, _) => Remember();
        ApplyTheme();
    }

    private void Place()
    {
        StartPosition = FormStartPosition.Manual;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var last = remember ? WindowPlacement.Parse(SafeFile.ReadLinesOrEmpty(PlaceFile).FirstOrDefault(), 1) : null;
        if (last is not null)
        {
            Bounds = WindowPlacement.Fit(last.Bounds, [.. Screen.AllScreens.Select(s => s.WorkingArea)], MinimumSize);
            if (last.Maximized) WindowState = FormWindowState.Maximized;
            return;
        }
        // Breite zu Höhe etwa wie die ganze Welt
        int w = Math.Max(MinimumSize.Width, Math.Min(Px(1200), area.Width * 85 / 100)), h = Math.Max(MinimumSize.Height, Math.Min(w * 62 / 100 + bar.Height, area.Height * 88 / 100));
        Bounds = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    internal void Remember()
    {
        if (!remember || !IsHandleCreated) return;
        var normal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        try { SafeFile.WriteAllLines(PlaceFile, [new WindowPlacement(normal, WindowState == FormWindowState.Maximized, 0).ToLine()]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal string StateText { get => state.Text; set => state.Text = value; }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = bar.BackColor = state.BackColor = t.Bg;
        ForeColor = t.Text;
        state.ForeColor = t.Muted;
        Filters.BackColor = t.Bg;
        ThemeControls.Apply(Filters);
        Theme.ApplyTitleBar(this, t.IsDark);
        Invalidate(true);
    }
}
