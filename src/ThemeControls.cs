using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Bringt Standard-Steuerelemente ins Programmdesign, egal wo sie erzeugt werden:
    /// Auswahlfelder (Rahmen und Pfeil selbst gezeichnet, dunkle Klappliste), Bildlaufleisten (dunkel)
    /// und Reitersteuerelemente (Kopfzeile wie die Hauptreiter). Neue Kinder werden automatisch mit erfasst.
    /// </summary>
    public static class ThemeControls
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        private static readonly HashSet<Control> Hooked = new HashSet<Control>();
        private static readonly HashSet<Control> Painted = new HashSet<Control>();

        /// <summary>Ganzen Baum stylen und künftig hinzugefügte Kinder ebenfalls.</summary>
        public static void Apply(Control root)
        {
            Style(root);
            foreach (Control c in root.Controls) Apply(c);
            if (Hooked.Add(root))
            {
                root.ControlAdded += (s, e) => Apply(e.Control);
                root.Disposed += (s, e) => Hooked.Remove(root);
            }
        }

        private static void Style(Control c)
        {
            var t = Theme.Current;
            var cb = c as ComboBox;
            if (cb != null)
            {
                if (cb.FlatStyle != FlatStyle.Flat) cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = t.Surface2; cb.ForeColor = t.Text;
                WhenHandle(cb, () =>
                {
                    SetWindowTheme(cb.Handle, t.IsDark ? "DarkMode_CFD" : "CFD", null); // dunkle Klappliste
                    ComboPainter.Attach(cb);
                });
                return;
            }
            if (c is ScrollBar)
            {
                Action dark = () => SetWindowTheme(c.Handle, Theme.Current.IsDark ? "DarkMode_Explorer" : "Explorer", null);
                WhenHandle(c, dark);
                c.VisibleChanged += (s, e) => { if (c.IsHandleCreated) { dark(); c.Invalidate(); } };
                return;
            }
            var tc = c as TabControl;
            if (tc != null) { WhenHandle(tc, () => TabPainter.Attach(tc)); return; }
            var tb = c as TextBoxBase;
            if (tb != null && tb.BorderStyle == BorderStyle.Fixed3D) tb.BorderStyle = BorderStyle.None; // heller 3D-Rahmen passt nicht ins dunkle Design
            var lb = c as ListBox;
            if (lb != null && lb.BorderStyle == BorderStyle.Fixed3D) lb.BorderStyle = BorderStyle.None;
            if (c is TextBoxBase || c is ListBox || c is ListView || c is DataGridView || c is TreeView
                || (c is ScrollableControl && ((ScrollableControl)c).AutoScroll))
                WhenHandle(c, () => Theme.ApplyScrollbars(c, Theme.Current.IsDark));
        }

        private static void WhenHandle(Control c, Action a)
        {
            if (c.IsHandleCreated) a();
            c.HandleCreated += (s, e) => a();
        }

        // ---------------------------------------------------------------- Auswahlfeld: Rahmen und Pfeil

        private sealed class ComboPainter : NativeWindow
        {
            [DllImport("gdi32.dll")] private static extern int SetTextColor(IntPtr dc, int color);
            [DllImport("gdi32.dll")] private static extern int SetBkColor(IntPtr dc, int color);
            [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(int color);
            [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

            private readonly ComboBox box;
            private IntPtr disabledBrush;
            private Color brushColor;

            [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
            [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out WinRect r);
            [StructLayout(LayoutKind.Sequential)] private struct WinRect { public int Left, Top, Right, Bottom; }

            /// <summary>Den schmalen Rand um das gesperrte Eingabefeld füllt Windows ebenfalls weiß.</summary>
            private void FillAroundEdit(Graphics g, Rectangle all)
            {
                IntPtr edit = FindWindowEx(box.Handle, IntPtr.Zero, "EDIT", null);
                WinRect w;
                if (edit == IntPtr.Zero || !GetWindowRect(edit, out w)) return; // reine Auswahlliste
                using (var around = new Region(all))
                using (var b = new SolidBrush(box.BackColor))
                {
                    around.Exclude(box.RectangleToClient(Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom)));
                    g.FillRegion(b, around);
                }
            }

            private void FreeBrush() { if (disabledBrush != IntPtr.Zero) DeleteObject(disabledBrush); disabledBrush = IntPtr.Zero; }


            private ComboPainter(ComboBox b)
            {
                box = b;
                AssignHandle(b.Handle);
                b.HandleDestroyed += (s, e) => { ReleaseHandle(); FreeBrush(); Painted.Remove(b); };
            }

            public static void Attach(ComboBox b)
            {
                if (!Painted.Add(b)) return;
                new ComboPainter(b);
                b.MouseEnter += (s, e) => b.Invalidate();
                b.MouseLeave += (s, e) => b.Invalidate();
                b.Invalidate();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0138 /*WM_CTLCOLORSTATIC*/ && !box.Enabled)
                {
                    // gesperrtes Eingabefeld: Windows malt es sonst weiß, auch im dunklen Design
                    var back = box.BackColor;
                    SetTextColor(m.WParam, ColorTranslator.ToWin32(Theme.Current.Muted));
                    SetBkColor(m.WParam, ColorTranslator.ToWin32(back));
                    if (disabledBrush == IntPtr.Zero || brushColor != back) { FreeBrush(); disabledBrush = CreateSolidBrush(ColorTranslator.ToWin32(back)); brushColor = back; }
                    m.Result = disabledBrush;
                    return;
                }
                base.WndProc(ref m);
                if (m.Msg == 0x000F /*WM_PAINT*/ || m.Msg == 0x0085 /*WM_NCPAINT*/ || m.Msg == 0x0007 /*WM_SETFOCUS*/ || m.Msg == 0x0008 /*WM_KILLFOCUS*/)
                    Paint();
            }

            private void Paint()
            {
                if (!box.IsHandleCreated || box.Width <= 0) return;
                var t = Theme.Current;
                using (var g = Graphics.FromHwnd(box.Handle))
                {
                    var r = new Rectangle(0, 0, box.Width, box.Height);
                    int bw = SystemInformation.VerticalScrollBarWidth;
                    var btn = new Rectangle(r.Right - bw - 1, 1, bw, r.Height - 2);
                    if (!box.Enabled) FillAroundEdit(g, r);
                    bool hot = box.Focused || box.ClientRectangle.Contains(box.PointToClient(Cursor.Position));
                    using (var b = new SolidBrush(BarSurface.On(box) ? BarSurface.Field : box.Enabled ? t.Surface2 : t.Surface)) g.FillRectangle(b, btn);
                    float cx = btn.X + btn.Width / 2f, cy = btn.Y + btn.Height / 2f;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var p = new Pen(box.Enabled ? t.Muted : t.Border, Px(1.6f)))
                        g.DrawLines(p, new[] { new PointF(cx - Px(4), cy - Px(2)), new PointF(cx, cy + Px(2)), new PointF(cx + Px(4), cy - Px(2)) });
                    g.SmoothingMode = SmoothingMode.None;
                    using (var p = new Pen(box.BackColor, 2)) g.DrawRectangle(p, 1, 1, r.Width - 3, r.Height - 3);
                    if (BarSurface.On(box))
                    {
                        // auf der Bedienzeile runde Ecken wie die übrigen Felder
                        using (var path = FieldPanel.Outline(box.Size))
                        using (var corners = new Region(r))
                        {
                            corners.Exclude(path);
                            g.Clip = corners;
                            BarSurface.PaintBehind(g, box);
                            g.ResetClip();
                        }
                        FieldPanel.Border(g, box.Size, hot && box.Enabled);
                        return;
                    }
                    using (var p = new Pen(hot ? t.Accent : t.Border)) g.DrawRectangle(p, 0, 0, r.Width - 1, r.Height - 1);
                }
            }
        }

        // ---------------------------------------------------------------- Reitersteuerelement: Kopfzeile wie die Hauptreiter

        private sealed class TabPainter : NativeWindow
        {
            private readonly TabControl tabs;
            private readonly Font font = new Font("Segoe UI", 9.5f);

            private TabPainter(TabControl tc)
            {
                tabs = tc;
                AssignHandle(tc.Handle);
                tc.HandleDestroyed += (s, e) => { ReleaseHandle(); Painted.Remove(tc); };
            }

            public static void Attach(TabControl tc)
            {
                if (!Painted.Add(tc)) return;
                new TabPainter(tc);
                tc.SelectedIndexChanged += (s, e) => tc.Invalidate();
                foreach (TabPage pg in tc.TabPages) { pg.UseVisualStyleBackColor = false; pg.BackColor = Theme.Current.LogBg; pg.ForeColor = Theme.Current.Text; }
                tc.Invalidate();
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0014 /*WM_ERASEBKGND*/) { m.Result = (IntPtr)1; return; }
                base.WndProc(ref m);
                if (m.Msg == 0x000F) Paint();
            }

            private void Paint()
            {
                if (!tabs.IsHandleCreated || tabs.TabCount == 0) return;
                var t = Theme.Current;
                using (var g = Graphics.FromHwnd(tabs.Handle))
                {
                    int headH = tabs.GetTabRect(0).Bottom + Px(2);
                    var bg = tabs.Parent != null ? tabs.Parent.BackColor : t.Bg;
                    using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, 0, tabs.Width, headH);
                    var page = tabs.DisplayRectangle;
                    using (var outside = new Region(new Rectangle(0, headH, tabs.Width, tabs.Height - headH)))
                    using (var b = new SolidBrush(bg))
                    {
                        outside.Exclude(page);
                        g.FillRegion(b, outside); // heller Standardrahmen um die Seite
                    }
                    using (var p = new Pen(t.Border)) g.DrawLine(p, 0, headH - 1, tabs.Width, headH - 1);
                    for (int i = 0; i < tabs.TabCount; i++)
                    {
                        var r = tabs.GetTabRect(i);
                        bool sel = i == tabs.SelectedIndex;
                        TextRenderer.DrawText(g, tabs.TabPages[i].Text, font, r, sel ? t.Text : t.Muted,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        if (sel) using (var b = new SolidBrush(t.Accent)) g.FillRectangle(b, r.X + Px(8), headH - Px(3), r.Width - Px(16), Px(3));
                    }
                }
            }
        }
    }
}
