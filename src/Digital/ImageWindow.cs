// Eigenes Fenster für das Wetterfax- oder SSTV-Bild: läuft beim Empfang mit
#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class ImageWindow : Form
{
    private readonly ModernButton fit = new(L.T("Einpassen")), original = new(L.T("Originalgröße"));
    private readonly ModernButton smaller = new("−"), larger = new("+");
    private readonly ModernButton left = new(L.T("↺  Links drehen")), right = new(L.T("↻  Rechts drehen"));
    private readonly ModernButton save = new(L.T("Bild speichern …")), folder = new(L.T("Ordner öffnen"));
    private readonly Label scale = new() { AutoSize = false, Width = Px(56), Height = Px(34), TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(0, 0, Px(8), 0) };
    private readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Px(10), Px(8), Px(2), Px(8)) };

    public ImageView View { get; } = new() { Dock = DockStyle.Fill, Interactive = true, EmptyText = L.T("Noch kein Bild empfangen.") };

    /// <summary>Drehknopf: +1 = rechts herum, −1 = links herum.</summary>
    public event Action<int>? RotateRequested;
    public event Action? SaveRequested;
    /// <summary>Ordner der selbsttätig gespeicherten Bilder zeigen.</summary>
    public event Action? FolderRequested;

    public ImageWindow()
    {
        StartPosition = FormStartPosition.CenterScreen;
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(Px(1200), screen.Width * 9 / 10), Math.Min(Px(900), screen.Height * 9 / 10));
        MinimumSize = new Size(Px(420), Px(320));
        Font = new Font("Segoe UI", 9.5f);
        Icon = AppIcon.Shared;

        smaller.Width = larger.Width = Px(38);
        foreach (var button in new[] { left, right, fit, original, smaller, larger, save, folder }) button.Margin = new Padding(0, 0, Px(8), Px(4));
        bar.Controls.AddRange([left, right, fit, original, smaller, scale, larger, save, folder]);
        Controls.AddRange([View, bar]);
        smaller.AccessibleName = L.T("Verkleinern");
        larger.AccessibleName = L.T("Vergrößern");
        new ModernTip().SetToolTip(View, L.T("Mausrad: Größe  ·  Ziehen: verschieben  ·  Doppelklick: Originalgröße oder einpassen"));

        left.Click += (_, _) => RotateRequested?.Invoke(-1);
        right.Click += (_, _) => RotateRequested?.Invoke(1);
        fit.Click += (_, _) => View.Fit();
        original.Click += (_, _) => View.ZoomTo(1);
        smaller.Click += (_, _) => View.ZoomBy(1 / 1.25);
        larger.Click += (_, _) => View.ZoomBy(1.25);
        folder.Click += (_, _) => FolderRequested?.Invoke();
        save.Click += (_, _) => SaveRequested?.Invoke();
        View.ViewChanged += ShowScale;
        HandleCreated += (_, _) => Theme.ApplyTitleBar(this, Theme.Current.IsDark);
        ApplyTheme();
        ShowScale();
    }

    public bool CanSave { set => save.Enabled = value; }

    private void ShowScale() => scale.Text = View.HasImage ? L.F("{0:0} %", View.Scaling * 100) : "";

    public void ApplyTheme()
    {
        var theme = Theme.Current;
        BackColor = bar.BackColor = theme.Bg;
        ForeColor = theme.Text;
        scale.ForeColor = theme.Muted;
        View.BackColor = theme.Surface;
        Theme.ApplyTitleBar(this, theme.IsDark);
        Invalidate(true);
    }
}
