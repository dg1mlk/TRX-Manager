// Bildanzeige für Wetterfax und SSTV: drehen, einpassen, vergrößern, verschieben – im Reiter Digital und im eigenen Fenster
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Zeigt ein fremdes Bitmap (gehört dem Aufrufer) gedreht und skaliert. Das Bitmap selbst bleibt unverändert.</summary>
internal sealed class ImageView : Control
{
    private const double MaxZoom = 8;

    private Bitmap? bitmap;
    private int rows;               // bisher empfangene Zeilen
    private double zoom;            // 0 = eingepasst
    private double centerX, centerY; // Bildpunkt in der Mitte der Anzeige (Bildkoordinaten, ungedreht)
    private int turns;
    private Point? dragFrom;

    /// <summary>Vergrößern und Verschieben mit der Maus (nur im eigenen Fenster).</summary>
    public bool Interactive { get; init; }
    /// <summary>Text, solange kein Bild da ist.</summary>
    public string EmptyText { get; init; } = "";
    /// <summary>Maßstab, Drehung oder Bild hat sich geändert.</summary>
    public event Action? ViewChanged;

    public ImageView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }

    /// <summary>Drehung in Vierteln im Uhrzeigersinn (0 … 3).</summary>
    public int Turns
    {
        get => turns;
        set
        {
            turns = value & 3;
            Changed();
        }
    }

    public bool Fitted => zoom == 0;
    public bool HasImage => bitmap is not null;
    /// <summary>Angezeigter Maßstab, 1 = Originalgröße.</summary>
    public double Scaling => zoom > 0 ? zoom : FitZoom;

    private bool Sideways => (turns & 1) == 1;

    private double FitZoom
    {
        get
        {
            if (bitmap is null || ClientSize.Width < 1 || ClientSize.Height < 1) return 1;
            double width = Sideways ? bitmap.Height : bitmap.Width, height = Sideways ? bitmap.Width : bitmap.Height;
            return Math.Min(ClientSize.Width / width, ClientSize.Height / height);
        }
    }

    /// <summary>Bild setzen. received = 0: neues Bild, Anzeige beginnt oben; sonst dasselbe Bild in größerem Bitmap, Ausschnitt bleibt.</summary>
    public void SetImage(Bitmap? value, int received)
    {
        bitmap = value;
        rows = received;
        if (received == 0) (centerX, centerY) = ((value?.Width ?? 0) / 2.0, 0);
        Changed();
    }

    /// <summary>Neue Zeilen sind da. War die letzte Zeile zu sehen, läuft der Ausschnitt mit.</summary>
    public void RowsReceived(int count)
    {
        double half = VisibleHalf().Height;
        bool followed = zoom > 0 && Math.Abs(rows - centerY) <= half + 1;
        rows = count;
        if (followed && rows > centerY + half) centerY = rows - half;
        ClampCenter();
        Invalidate();
    }

    public void Fit()
    {
        zoom = 0;
        Changed();
    }

    /// <summary>Maßstab setzen; der Bildpunkt unter anchor bleibt stehen (ohne anchor: Mitte der Anzeige).</summary>
    public void ZoomTo(double value, Point? anchor = null)
    {
        if (bitmap is null) return;
        double fit = FitZoom;
        value = Math.Clamp(value, Math.Min(fit, 1), Math.Max(fit, MaxZoom));
        if (value <= fit && fit <= 1) { Fit(); return; }
        // Aus der eingepassten Ansicht über die Knöpfe: auf den schon empfangenen Teil zielen, nicht auf leere Fläche
        if (anchor is null && zoom == 0 && rows > 0) centerY = rows / 2.0;
        else if (zoom == 0) (centerX, centerY) = (bitmap.Width / 2.0, bitmap.Height / 2.0);
        if (anchor is { } point)
        {
            var (x, y) = ToImage(point);
            var (dx, dy) = Unturn(point.X - ClientSize.Width / 2.0, point.Y - ClientSize.Height / 2.0);
            (centerX, centerY) = (x - dx / value, y - dy / value);
        }
        zoom = value;
        Changed();
    }

    public void ZoomBy(double factor, Point? anchor = null) => ZoomTo(Scaling * factor, anchor);

    /// <summary>Bildpunkt (ungedreht) unter einem Punkt der Anzeige.</summary>
    internal (double X, double Y) ToImage(Point point)
    {
        var (x, y) = Center();
        var (dx, dy) = Unturn(point.X - ClientSize.Width / 2.0, point.Y - ClientSize.Height / 2.0);
        return (x + dx / Scaling, y + dy / Scaling);
    }

    private (double X, double Y) Center() => zoom > 0 || bitmap is null ? (centerX, centerY) : (bitmap.Width / 2.0, bitmap.Height / 2.0);

    /// <summary>Strecke auf dem Bildschirm in die Richtung im ungedrehten Bild umrechnen.</summary>
    private (double X, double Y) Unturn(double x, double y) => turns switch
    {
        1 => (y, -x),
        2 => (-x, -y),
        3 => (-y, x),
        _ => (x, y)
    };

    /// <summary>Halbe Breite und Höhe des sichtbaren Ausschnitts in Bildpunkten (ungedreht).</summary>
    private (double Width, double Height) VisibleHalf()
    {
        double width = ClientSize.Width / 2.0 / Scaling, height = ClientSize.Height / 2.0 / Scaling;
        return Sideways ? (height, width) : (width, height);
    }

    private void ClampCenter()
    {
        if (bitmap is null || zoom == 0) return;
        var half = VisibleHalf();
        static double Axis(double center, double half, int size) => 2 * half >= size ? size / 2.0 : Math.Clamp(center, half, size - half);
        centerX = Axis(centerX, half.Width, bitmap.Width);
        centerY = Axis(centerY, half.Height, bitmap.Height);
    }

    private void Changed()
    {
        ClampCenter();
        if (Interactive && dragFrom is null) Cursor = zoom > 0 && bitmap is not null ? Cursors.SizeAll : Cursors.Default;
        Invalidate();
        ViewChanged?.Invoke();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Changed();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (bitmap is null)
        {
            TextRenderer.DrawText(g, EmptyText, Font, ClientRectangle, Theme.Current.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        var (x, y) = Center();
        double scale = Scaling;
        var half = VisibleHalf();
        // Nur den sichtbaren Ausschnitt zeichnen, mit etwas Rand für die Glättung
        var part = Rectangle.Intersect(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            Rectangle.FromLTRB((int)Math.Floor(x - half.Width) - Px(4), (int)Math.Floor(y - half.Height) - Px(4),
                (int)Math.Ceiling(x + half.Width) + Px(4), (int)Math.Ceiling(y + half.Height) + Px(4)));
        if (part.IsEmpty) return;
        // Verkleinert: gut mitteln, damit dünne Linien und kleine Schrift nicht ausfallen; Originalgröße und größer: scharfe Bildpunkte
        g.InterpolationMode = scale >= 1 ? InterpolationMode.NearestNeighbor
            : dragFrom is null ? InterpolationMode.HighQualityBicubic : InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        // Mitte bei Originalgröße auf ganze Bildschirmpunkte legen
        g.TranslateTransform(ClientSize.Width / 2, ClientSize.Height / 2);
        g.RotateTransform(90 * turns);
        g.ScaleTransform((float)scale, (float)scale);
        if (scale == 1) (x, y) = (Math.Floor(x), Math.Floor(y));
        g.TranslateTransform((float)-x, (float)-y);
        g.DrawImage(bitmap, part, part, GraphicsUnit.Pixel);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        // Mausrad ohne vorherigen Klick; ein Fenster im Hintergrund dadurch nicht nach vorn holen
        if (Interactive && FindForm() is { } form && form == Form.ActiveForm) Focus();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Interactive)
        {
            ZoomBy(Math.Pow(1.25, e.Delta / 120.0), e.Location);
            if (e is HandledMouseEventArgs handled) handled.Handled = true;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Interactive) return;
        Focus();
        if (e.Button == MouseButtons.Left && zoom > 0) dragFrom = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom is not { } from) return;
        var (dx, dy) = Unturn(e.X - from.X, e.Y - from.Y);
        centerX -= dx / Scaling;
        centerY -= dy / Scaling;
        dragFrom = e.Location;
        ClampCenter();
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        EndDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    private void EndDrag()
    {
        if (dragFrom is null) return;
        dragFrom = null;
        Invalidate(); // jetzt wieder mit voller Güte
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!Interactive || e.Button != MouseButtons.Left) return;
        if (Fitted) ZoomTo(1, e.Location);
        else Fit();
    }
}
