// Plastische Trennung der Bereiche im Reiter „Digital“, vom Nutzer umschaltbar.
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Bereiche mit Kopfzeile wie die Bedienzeile, erhaben, versenkt oder ohne Rahmen wie früher.</summary>
internal enum ReliefStyle { Header, Raised, Sunken, Flat }

/// <summary>
/// Rahmen um die Bereiche (Wunsch DG1MLK 2026-12-29: alle Entwürfe zum Umschalten). Gezeichnet wird vom Behälter um den Inhalt herum;
/// der Inhalt bleibt rechteckig und hält <see cref="Edge"/> als Abstand ein. Darunter braucht der Rahmen <see cref="Shadow"/> für den Schatten.
/// </summary>
internal static class Relief
{
    internal static ReliefStyle Style { get; set; } = Load();
    internal static bool Flat => Style == ReliefStyle.Flat;
    internal static bool Heads => Style == ReliefStyle.Header;

    /// <summary>Breite des Rahmens auf allen Seiten und Platz für den Schatten darunter.</summary>
    internal static int Edge => Style switch { ReliefStyle.Flat => 0, ReliefStyle.Header => 1, ReliefStyle.Raised => 2, _ => 3 };
    internal static int Shadow => Style switch { ReliefStyle.Flat => 0, ReliefStyle.Sunken => 1, _ => 4 };
    /// <summary>Rahmen und Schatten als Innenabstand eines Behälters.</summary>
    internal static Padding Around => new(Edge, Edge, Edge, Edge + Shadow);

    /// <summary>Fläche zwischen den Bereichen; bei versenkten Feldern das Gehäuse.</summary>
    internal static Color Ground => Style == ReliefStyle.Sunken ? Theme.Current.TabBar : Theme.Current.Bg;
    /// <summary>Listen und Karten.</summary>
    internal static Color Field => Style == ReliefStyle.Sunken && Theme.Current.IsDark ? Theme.Mix(Theme.Current.Bg, Color.Black, 0.3f) : Theme.Current.Surface;
    /// <summary>Zeilen im Rahmen, die nicht zu einer Liste gehören.</summary>
    internal static Color Inside => Flat ? Theme.Current.Bg : Field;
    /// <summary>Kacheln auf einem Feld.</summary>
    internal static Color Tile => Flat || Style == ReliefStyle.Sunken && Theme.Current.IsDark ? Theme.Current.Surface : Theme.Current.Bg;

    /// <summary>Rahmen um content zeichnen.</summary>
    internal static void Paint(Graphics g, Rectangle content)
    {
        if (Flat || content.Width <= 0 || content.Height <= 0) return;
        var t = Theme.Current;
        var r = Rectangle.Inflate(content, Edge, Edge);
        if (Style == ReliefStyle.Header)
        {
            Shade(g, r, 0, t.IsDark ? 110 : 34);
            using var pen = new Pen(t.IsDark ? t.Border : Theme.Mix(t.Border, Color.Black, 0.1f));
            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
            using var fill = new SolidBrush(Field);
            g.FillRectangle(fill, content);
            return;
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Style == ReliefStyle.Raised)
        {
            Shade(g, r, 6, t.IsDark ? 130 : 40);
            Fill(g, r, 6, Theme.Mix(Field, t.IsDark ? Color.White : Color.Black, t.IsDark ? 0.16f : 0.17f));
            Fill(g, new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 5, Field);
            // Lichtkante oben
            using var light = new Pen(Theme.Mix(Field, Color.White, t.IsDark ? 0.34f : 1f));
            g.DrawLine(light, r.X + 5, r.Y + (t.IsDark ? 0.5f : 1.5f), r.Right - 6, r.Y + (t.IsDark ? 0.5f : 1.5f));
        }
        else
        {
            // Lichtkante unter der Vertiefung, darin von außen nach innen heller werdend
            Fill(g, new Rectangle(r.X, r.Y + 1, r.Width, r.Height), 6, Theme.Mix(Ground, Color.White, t.IsDark ? 0.2f : 0.9f));
            float[] depth = t.IsDark ? [0.75f, 0.6f, 0.35f] : [0.36f, 0.2f, 0.09f];
            for (int i = 0; i < Edge; i++)
                Fill(g, new Rectangle(r.X + i, r.Y + i, r.Width - 2 * i, r.Height - 2 * i), 6 - i, Theme.Mix(Field, Color.Black, depth[i]));
            Fill(g, content, 3, Field);
        }
        g.SmoothingMode = SmoothingMode.None;
    }

    private static void Fill(Graphics g, Rectangle r, float radius, Color color)
    {
        if (r.Width < 2 * radius || r.Height < 2 * radius) return;
        using var path = Theme.RoundRect(new RectangleF(r.X - 0.5f, r.Y - 0.5f, r.Width, r.Height), radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>Schatten unter einem Feld, nach außen schwächer.</summary>
    private static void Shade(Graphics g, Rectangle r, int inset, int strength)
    {
        for (int i = 0; i < Shadow; i++)
        {
            using var pen = new Pen(Color.FromArgb(strength * (Shadow - i) / Shadow, 0, 0, 0));
            g.DrawLine(pen, r.X + inset / 2 + i, r.Bottom + i, r.Right - 1 - inset / 2 - i, r.Bottom + i);
        }
    }

    /// <summary>Titelzeile eines selbst gezeichneten Bereichs: Verlauf wie die Bedienzeile, sonst nichts.</summary>
    internal static void Head(Graphics g, int width, int height) { if (Heads) TabStrip.PaintBar(g, width, 0, height); }

    // ---------------------------------------------------------------- Auswahl

    internal static string Name(ReliefStyle style) => style switch
    {
        ReliefStyle.Raised => L.T("Erhabene Felder"),
        ReliefStyle.Sunken => L.T("Versenkte Felder"),
        ReliefStyle.Flat => L.T("Flach"),
        _ => L.T("Kopfzeilen")
    };

    /// <summary>Bewusst kein Feld: Style lädt beim ersten Zugriff, ein weiter unten stehendes Feld wäre dann noch null (Absturz beim Start in 0.19).</summary>
    private static string[] Keys => ["kopfzeilen", "erhaben", "versenkt", "flach"];
    private static string StyleFile => AppPaths.WindowFile("digital-darstellung.txt");

    internal static ReliefStyle Parse(string? key) => Array.IndexOf(Keys, key?.Trim()) is > 0 and var i ? (ReliefStyle)i : ReliefStyle.Header;

    private static ReliefStyle Load()
    {
        try { return File.Exists(StyleFile) ? Parse(File.ReadAllText(StyleFile)) : ReliefStyle.Header; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ReliefStyle.Header; }
    }

    internal static void Save(ReliefStyle style)
    {
        try { SafeFile.WriteAllLines(StyleFile, [Keys[(int)style]]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Titelzeile eines Bereichs; in der Darstellung „Kopfzeilen“ mit dem Verlauf der Bedienzeile.</summary>
internal sealed class HeadPanel : Panel, IBarSurface
{
    public HeadPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    public int BarSize => Relief.Heads ? Height : 0;
    public int SecondBar => 0;
    /// <summary>Hintergrund für Beschriftungen und Gruppen darauf.</summary>
    internal static Color On => Relief.Heads ? Color.Transparent : Relief.Inside;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        Relief.Head(e.Graphics, Width, Height);
    }
}
