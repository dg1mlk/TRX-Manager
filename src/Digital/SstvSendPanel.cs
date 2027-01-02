// „Sendebild“ im Reiter Digital bei SSTV (Entwurf, Auswahl DG1MLK 2026-12-30): Bild wählen, Ausschnitt, Platz des Textes, Vorschau und Fortschritt.
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal sealed class SstvSendPanel : Panel
{
    private static readonly int Pad = Px(14), Gap = Px(8), LowHeight = Px(210);
    private readonly PreviewBox preview = new();
    private readonly Label title = new() { Text = L.T("Sendebild"), AutoSize = true, Font = new Font("Segoe UI Semibold", 10f) };
    private readonly ModernButton choose = new(L.T("Bild wählen …")), paste = new(L.T("Einfügen")), received = new(L.T("Empfangenes Bild"));
    private readonly ModernButton fill = Choice(L.T("Füllen")), whole = Choice(L.T("Ganzes Bild")), above = Choice(L.T("oben")), below = Choice(L.T("unten"));
    private readonly SegmentBar crop = Bar(L.T("Ausschnitt")), place = Bar(L.T("Textplatz"));
    private readonly Label cropLabel = Caption(L.T("Ausschnitt")), placeLabel = Caption(L.T("Textplatz"));
    private readonly Label info = new() { AutoSize = false, AutoEllipsis = true, Font = new Font("Segoe UI", 9f) };
    private readonly System.Windows.Forms.Timer progress = new() { Interval = 200 };
    /// <summary>Auswahl des Verfahrens; sie steht in der Bedienzeile.</summary>
    internal readonly ModernCombo Format = new() { Width = Px(172), ItemHeight = DigitalTransmitPanel.FieldItemHeight, Margin = new Padding(0, 0, Px(12), 0), AccessibleName = L.T("Verfahren (Senden)"), Visible = false };

    /// <summary>Liefert das zuletzt empfangene Bild (gehört dann dem Aufrufer), null = keines.</summary>
    internal Func<Bitmap?> Received = () => null;
    /// <summary>Bild, Verfahren oder Darstellung geändert.</summary>
    internal event Action? Changed;
    /// <summary>Meldung für die Statuszeile (Warnung).</summary>
    internal event Action<string>? Problem;

    private Bitmap? source, shown;
    private string name = "", caption = "", detail = "";
    private bool fits = true, loading;
    private Func<TxTiming?>? timing;

    internal SstvSendPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        foreach (var name in SstvEncoder.SendModes) Format.Items.Add($"{name}  ·  {L.F("{0} min", Length(SstvEncoder.Find(name)!))}");
        crop.Controls.AddRange([fill, whole]);
        place.Controls.AddRange([above, below]);
        Controls.AddRange([title, preview, choose, paste, received, cropLabel, crop, placeLabel, place, info]);
        Load();

        var tip = new ModernTip();
        tip.SetToolTip(choose, L.T("Bilddatei öffnen (JPG, PNG, BMP, GIF, TIFF). Ein Bild lässt sich auch hierher ziehen."));
        tip.SetToolTip(paste, L.T("Bild aus der Zwischenablage nehmen."));
        tip.SetToolTip(received, L.T("Das links angezeigte Bild zum Senden übernehmen, zum Beispiel als Antwort."));
        tip.SetToolTip(fill, L.T("Das Bild füllt das ganze Format, Überstehendes wird abgeschnitten."));
        tip.SetToolTip(whole, L.T("Das ganze Bild senden, mit schwarzen Rändern."));
        tip.SetToolTip(Format, L.T("Gilt nur für das Senden. Martin und Scottie sind auf Kurzwelle am üblichsten. Die Gegenstation erkennt das Verfahren selbst."));

        choose.Click += (_, _) => Choose();
        paste.Click += (_, _) => Paste();
        received.Click += (_, _) => { if (Received() is { } picture) Take(picture, L.T("Empfangenes Bild")); else Problem?.Invoke(L.T("Es ist noch kein Bild empfangen worden.")); };
        fill.Click += (_, _) => Pick(fill, whole);
        whole.Click += (_, _) => Pick(whole, fill);
        above.Click += (_, _) => Pick(above, below);
        below.Click += (_, _) => Pick(below, above);
        Format.SelectedIndexChanged += (_, _) => { if (loading) return; Compose(); };
        Format.SelectionChangeCommitted += (_, _) => Save();
        progress.Tick += (_, _) => ShowProgress();
        ApplyTheme();
    }

    private static ModernButton Choice(string text) => new(text, ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6) };
    private static SegmentBar Bar(string name) => new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, AccessibleName = name };
    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Font = new Font("Segoe UI", 9f) };

    internal SstvModeSpec Mode => SstvEncoder.Find(SstvEncoder.SendModes[Math.Max(0, Format.SelectedIndex)])!;
    /// <summary>Dauer als m:ss.</summary>
    internal static string Length(SstvModeSpec mode) => TimeSpan.FromSeconds(Math.Ceiling(SstvEncoder.Seconds(mode))).ToString("m\\:ss", CultureInfo.InvariantCulture);
    internal bool HasPicture => source is not null;
    internal bool Sending => timing is not null;

    /// <summary>Für den Selbsttest: Verfahren wählen, ohne die Einstellung des Nutzers zu speichern.</summary>
    internal void TestMode(string name) => Format.SelectedIndex = Array.IndexOf(SstvEncoder.SendModes, name);

    /// <summary>Text im Bild.</summary>
    internal string PictureText { get => caption; set { if (caption == value) return; caption = value; Compose(); } }

    /// <summary>Signal für das angezeigte Bild; null mit Grund.</summary>
    internal TxSignal? CreateSignal(out string error)
    {
        error = shown is null ? L.T("Zum Senden bitte zuerst ein Bild wählen.") : fits ? "" : L.T("Der Text im Bild ist zu lang, bitte kürzen.");
        return error.Length > 0 ? null : TxSignal.Picture(Mode, SstvPicture.Rgb(shown!));
    }

    /// <summary>Sendung beginnt: Das Bild bleibt bis zum Ende, wie es ist.</summary>
    internal void Begin(Func<TxTiming?> read)
    {
        timing = read;
        SetEnabled();
        ShowProgress();
        progress.Start();
    }

    internal void End()
    {
        if (timing is null) return;
        timing = null;
        progress.Stop();
        preview.Sent = -1;
        SetEnabled();
        Compose(); // inzwischen geänderter Text
    }

    private void SetEnabled()
    {
        foreach (Control c in new Control[] { choose, paste, received, crop, place, Format }) c.Enabled = !Sending;
    }

    private void ShowProgress()
    {
        if (timing is null || shown is null) return;
        int rows = timing() is { Keyed: true, Start: { } start } ? SstvEncoder.RowsAt(Mode, (TimeSync.UtcNow - start).TotalSeconds) : 0;
        preview.Sent = rows / (double)Mode.Height;
        ShowInfo(L.F("{0} von {1} Zeilen gesendet", rows, Mode.Height));
    }

    private void Choose()
    {
        using var dialog = new OpenFileDialog { Filter = L.T("Bilder|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff"), Title = L.T("Bild zum Senden wählen") };
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) Open(dialog.FileName);
    }

    internal void Open(string file)
    {
        try { Take(SstvPicture.Load(file), Path.GetFileName(file)); }
        // GDI+ meldet unbekannte Bildformate auch als OutOfMemoryException
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException or ExternalException)
        {
            Problem?.Invoke(L.F("{0} lässt sich nicht als Bild öffnen.", Path.GetFileName(file)));
        }
    }

    private void Paste()
    {
        try
        {
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is { Count: > 0 } files && files[0] is { } file) { Open(file); return; }
            using var image = Clipboard.GetImage();
            if (image is not null) { Take(SstvPicture.Copy(image), L.T("aus der Zwischenablage")); return; }
        }
        catch (Exception ex) when (ex is ExternalException or ThreadStateException) { } // Zwischenablage gerade von einem anderen Programm belegt
        Problem?.Invoke(L.T("In der Zwischenablage ist kein Bild."));
    }

    /// <summary>Bild übernehmen; es gehört dann dieser Anzeige.</summary>
    internal void Take(Bitmap picture, string from)
    {
        if (Sending) { picture.Dispose(); return; }
        source?.Dispose();
        (source, name) = (picture, from);
        Compose();
    }

    private void Pick(ModernButton on, ModernButton off)
    {
        if (on.Checked) return;
        (on.Checked, off.Checked) = (true, false);
        on.Invalidate();
        off.Invalidate();
        Save();
        Compose();
    }

    /// <summary>Bild so zusammensetzen, wie es gesendet wird.</summary>
    private void Compose()
    {
        if (Sending) return;
        var mode = Mode;
        var old = shown;
        fits = true;
        shown = source is null ? null : SstvPicture.Compose(source, mode.Width, mode.Height, fill.Checked, caption, below.Checked, out fits);
        preview.Show(shown, new Size(mode.Width, mode.Height));
        old?.Dispose();
        ShowInfo(source is null ? L.T("Bild wählen oder hierher ziehen.")
            : fits ? L.F("So geht das Bild auf Sendung: {0} × {1} Bildpunkte.", mode.Width, mode.Height) : L.T("Der Text im Bild ist zu lang, bitte kürzen."));
        PerformLayout();
        Changed?.Invoke();
    }

    private void ShowInfo(string value)
    {
        detail = value;
        info.Text = name.Length > 0 ? name + "\n" + detail : detail;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (info is null || ClientSize.Width < Px(100)) return;
        bool low = ClientSize.Height < LowHeight;
        title.Visible = cropLabel.Visible = placeLabel.Visible = !low;
        title.Location = new Point(Pad - Px(3), Px(11));
        int top = low ? Px(10) : Px(42), height = Math.Max(Px(20), ClientSize.Height - top - Px(12));
        var ratio = Mode;
        // Rechts brauchen die Knöpfe Platz; im schmalen Fenster wird das Bild kleiner
        int right = Math.Min(choose.Width + paste.Width + Gap, ClientSize.Width / 2);
        int width = Math.Clamp(height * ratio.Width / ratio.Height, Px(40), Math.Max(Px(40), ClientSize.Width - 3 * Pad - right));
        preview.SetBounds(Pad, top, width, Math.Min(height, width * ratio.Height / ratio.Width));
        int left = preview.Right + Pad, end = ClientSize.Width - Pad, x = left, y = top;
        void Next(Control c)
        {
            if (x > left && x + c.Width > end) (x, y) = (left, y + c.Height + Px(6));
            c.Location = new Point(x, y);
            x += c.Width + Gap;
        }
        foreach (var b in new[] { choose, paste, received }) Next(b);
        (x, y) = (left, y + choose.Height + (low ? Px(5) : Px(10)));
        if (low) { Next(crop); Next(place); y += crop.Height + Px(5); }
        else
        {
            int fields = left + Math.Max(cropLabel.Width, placeLabel.Width) + Gap;
            foreach (var (label, bar) in new[] { (cropLabel, crop), (placeLabel, place) })
            {
                label.Location = new Point(left - Px(3), y + (bar.Height - label.Height) / 2);
                bar.Location = new Point(fields, y);
                y += bar.Height + Px(6);
            }
            y += Px(4);
        }
        info.SetBounds(left - Px(3), y, Math.Max(Px(10), end - left), Math.Max(0, Math.Min(ClientSize.Height - y - Px(6), 3 * info.Font.Height + Px(4))));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Areas.Ground);
        Areas.Fill(e.Graphics, ClientRectangle, Areas.Radius, Areas.Field);
    }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = Areas.Field; // Farbe hinter den Knöpfen; der Grund um die runden Ecken wird selbst gemalt
        title.ForeColor = t.Text;
        cropLabel.ForeColor = placeLabel.ForeColor = info.ForeColor = BarSurface.Caption;
        foreach (Control c in new Control[] { title, cropLabel, placeLabel, info, preview, crop, place }) c.BackColor = Areas.Field;
        Invalidate(true);
    }

    // ---------------------------------------------------------------- Bild hierher ziehen

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) AllowDrop = true; // sonst verweigert Windows das Ziehen mit einer Ausnahme
    }

    private static string? Dropped(DragEventArgs e) => (e.Data?.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault();

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = !Sending && Dropped(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (!Sending && Dropped(e) is { } file) Open(file);
    }

    // ---------------------------------------------------------------- Einstellungen: Verfahren, Ausschnitt, Textplatz

    private static string SettingsFile => AppPaths.WindowFile("digital-sstv.txt");

    private void Load()
    {
        loading = true;
        var lines = Array.Empty<string>();
        try { lines = SafeFile.ReadLinesOrEmpty(SettingsFile).ToArray(); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        Format.SelectedIndex = lines.Length > 0 ? Math.Max(0, Array.IndexOf(SstvEncoder.SendModes, lines[0])) : 0;
        whole.Checked = lines.Length > 1 && lines[1] == "ganz";
        fill.Checked = !whole.Checked;
        below.Checked = lines.Length > 2 && lines[2] == "unten";
        above.Checked = !below.Checked;
        loading = false;
        Compose();
    }

    /// <summary>Nur nach einer Bedienung aufgerufen, der Selbsttest ändert also keine Einstellungen des Nutzers.</summary>
    private void Save()
    {
        try { SafeFile.WriteAllLines(SettingsFile, [Mode.Name, whole.Checked ? "ganz" : "füllen", below.Checked ? "unten" : "oben"]); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            progress.Dispose();
            preview.Show(null, Size.Empty);
            source?.Dispose();
            shown?.Dispose();
            source = shown = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>Vorschau; beim Senden ist der noch nicht gesendete Teil abgedunkelt.</summary>
    private sealed class PreviewBox : Control
    {
        private Bitmap? picture;
        private Size format;
        private double sent = -1;

        internal PreviewBox() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        /// <summary>Gesendeter Anteil 0 … 1, unter 0 = es wird nicht gesendet.</summary>
        internal double Sent { set { if (sent == value) return; sent = value; Invalidate(); } }

        internal void Show(Bitmap? value, Size size) { (picture, format) = (value, size); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var t = Theme.Current;
            g.Clear(Areas.Field);
            var area = ClientRectangle;
            if (picture is null)
            {
                Areas.Fill(g, area, Px(6), Areas.Tile);
                TextRenderer.DrawText(g, $"{format.Width} × {format.Height}", Font, area, t.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(picture, area);
            if (sent < 0) return;
            int line = (int)(area.Height * Math.Min(1, sent));
            using (var veil = new SolidBrush(Color.FromArgb(175, t.Bg))) g.FillRectangle(veil, 0, line, area.Width, area.Height - line);
            using (var mark = new SolidBrush(t.Danger)) g.FillRectangle(mark, 0, Math.Clamp(line - 1, 0, Math.Max(0, area.Height - Px(2))), area.Width, Px(2));
        }
    }
}
