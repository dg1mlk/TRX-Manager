// Bakenseite: Feld mit dem mitgelesenen CW-Text der gewählten Dauerbake, neben der Liste oder darunter.
#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    internal sealed class BeaconCwPanel : Panel
    {
        /// <summary>So breit muss die Tabelle bleiben (alle Spalten und der Rollbalken).</summary>
        internal const int TableWidth = 955;
        private const int MinWidth = 270, MaxWidth = 640, StripHeight = 92, MinTableHeight = 160;
        private const int Pad = 12, Gap = 6;

        private readonly RichTextBox text = new RichTextBox
        { ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical, Font = new Font("Consolas", 11f), Visible = false, TabStop = false };
        private readonly Font callFont = new Font("Bahnschrift", 15f, FontStyle.Bold), smallFont = new Font("Segoe UI", 9f), headFont = new Font("Segoe UI Semibold", 9f);
        private string call = "", detail = "", status = "";
        private bool good;
        private Digital.BeaconText? shown;
        private int shownLength, shownMatches;

        /// <summary>true: als Streifen unter der Tabelle, sonst rechts daneben.</summary>
        internal bool Strip { get; private set; }
        internal string StatusText => status;
        internal bool Good => good;
        internal string ShownText => text.TextLength > 0 ? text.Text : "";

        public BeaconCwPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            Visible = false;
            Dock = DockStyle.Right;
            Controls.Add(text);
        }

        /// <summary>Platz nehmen, den die Tabelle nicht braucht: rechts, sonst als Streifen darunter; bei sehr niedrigem Fenster gar nicht.</summary>
        internal void Fit(Size area, bool wanted)
        {
            int free = area.Width - TableWidth;
            Strip = free < MinWidth;
            bool show = wanted && (!Strip || area.Height - StripHeight >= MinTableHeight);
            if (show)
            {
                Dock = Strip ? DockStyle.Bottom : DockStyle.Right;
                if (Strip) Height = StripHeight; else Width = Math.Min(free, MaxWidth);
            }
            Visible = show;
            PlaceText();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceText(); }

        private Rectangle Tile => Strip ? new Rectangle(Gap, Gap, Width - 2 * Gap, Height - Gap) : new Rectangle(Gap, Gap, Width - 2 * Gap, Height - 2 * Gap);

        private void PlaceText()
        {
            var r = Tile;
            int top = r.Y + (Strip ? 32 : 92);
            text.SetBounds(r.X + Pad, top, Math.Max(10, r.Width - 2 * Pad), Math.Max(10, r.Bottom - 8 - top));
        }

        /// <summary>Kopf des Felds; leeres call = noch keine Bake gewählt.</summary>
        internal void ShowState(string newCall, string newDetail, string newStatus, bool isGood)
        {
            if (newCall == call && newDetail == detail && newStatus == status && isGood == good) return;
            call = newCall; detail = newDetail; status = newStatus; good = isGood;
            Invalidate();
        }

        /// <summary>Text nachführen: nur Neues anhängen, das Rufzeichen der Bake grün. Solange jemand Text markiert hat, bleibt er stehen.</summary>
        internal void ShowText(Digital.BeaconText? source)
        {
            if (source != null && ReferenceEquals(source, shown) && text.Focused && text.SelectionLength > 0) return;
            int length = source?.Length ?? 0;
            bool fresh = !ReferenceEquals(source, shown) || length < shownLength; // andere Bake oder vorn gekürzt
            if (!fresh && length == shownLength) return;
            shown = source;
            text.Visible = length > 0;
            if (fresh) { text.Clear(); shownLength = shownMatches = 0; }
            if (source == null || length == 0) return;
            var t = Theme.Current;
            text.Select(text.TextLength, 0);
            text.SelectionColor = t.Text;
            text.AppendText(source.Text.Substring(shownLength));
            for (int i = Math.Min(shownMatches, source.Matches.Count); i < source.Matches.Count; i++)
            {
                text.Select(source.Matches[i].Start, source.Matches[i].Length);
                text.SelectionColor = t.Success;
            }
            text.Select(text.TextLength, 0);
            text.SelectionColor = t.Text;
            text.ScrollToCaret();
            shownLength = length;
            shownMatches = source.Matches.Count;
        }

        internal void ApplyTheme()
        {
            BackColor = Theme.Current.Surface;
            text.BackColor = Areas.Tile;
            Theme.ApplyScrollbars(text, Theme.Current.IsDark);
            var again = shown;
            shown = null;
            ShowText(again);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var r = Tile;
            Areas.Fill(e.Graphics, r, 8, Areas.Tile);
            var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            int x = r.X + Pad, w = r.Width - 2 * Pad;
            var color = good ? t.Success : t.Muted;
            if (Strip)
            {
                string head = call.Length > 0 ? call : L.T("CW mitlesen");
                int hw = TextRenderer.MeasureText(e.Graphics, head, headFont, new Size(int.MaxValue, 0), flags & ~TextFormatFlags.EndEllipsis).Width;
                TextRenderer.DrawText(e.Graphics, head, headFont, new Rectangle(x, r.Y + 9, hw + 4, 18), t.Text, flags);
                TextRenderer.DrawText(e.Graphics, status, smallFont, new Rectangle(x + hw + 14, r.Y + 9, w - hw - 14, 18), color, flags);
                return;
            }
            if (call.Length == 0)
            {
                TextRenderer.DrawText(e.Graphics, L.T("CW mitlesen"), headFont, new Rectangle(x, r.Y + 12, w, 18), t.Text, flags);
                TextRenderer.DrawText(e.Graphics, status, smallFont, new Rectangle(x, r.Y + 34, w, 60), color, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
                return;
            }
            int cw = TextRenderer.MeasureText(e.Graphics, call, callFont, new Size(int.MaxValue, 0), flags & ~TextFormatFlags.EndEllipsis).Width;
            TextRenderer.DrawText(e.Graphics, call, callFont, new Rectangle(x, r.Y + 10, cw + 4, 28), good ? t.Success : t.Text, flags);
            TextRenderer.DrawText(e.Graphics, detail, smallFont, new Rectangle(x + cw + 12, r.Y + 17, w - cw - 12, 18), t.Muted, flags);
            TextRenderer.DrawText(e.Graphics, status, smallFont, new Rectangle(x, r.Y + 44, w, 36), color, TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { callFont.Dispose(); smallFont.Dispose(); headFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
