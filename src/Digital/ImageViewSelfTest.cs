// Selbsttest „Bildfenster“: drehen, vergrößern, mitlaufen, gedreht speichern. Öffnet kein sichtbares Fenster.
#nullable enable
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

internal static class ImageViewSelfTest
{
    public static bool Run(TextWriter log)
    {
        bool ok = true;
        void Check(bool condition, string what)
        {
            if (condition) return;
            ok = false;
            log.WriteLine("  Bildfenster FEHLER: " + what);
        }
        static bool Near((double X, double Y) point, double x, double y) => Math.Abs(point.X - x) < 1.5 && Math.Abs(point.Y - y) < 1.5;
        try
        {
            using (var bitmap = new Bitmap(100, 40))
            using (var view = new ImageView { Interactive = true, Size = new Size(400, 400), BackColor = Color.Black })
            {
                // Merkpunkte: oben links rot, oben rechts blau
                using (var g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    g.FillRectangle(Brushes.Red, 0, 0, 10, 10);
                    g.FillRectangle(Brushes.Blue, 90, 0, 10, 10);
                }
                view.SetImage(bitmap, 40);
                Check(view.Fitted && Math.Abs(view.Scaling - 4) < 1e-9, "eingepasst");
                // Bildecke oben links liegt nach 0, 1, 2, 3 Vierteln (rechts herum) oben links, oben rechts, unten rechts, unten links
                Point[] corner = [new(4, 124), new(275, 4), new(395, 275), new(124, 395)];
                Point[] other = [new(395, 124), new(275, 395), new(4, 275), new(124, 4)];
                using var shot = new Bitmap(400, 400);
                for (int turns = 0; turns < 4; turns++)
                {
                    view.Turns = turns;
                    Check(Near(view.ToImage(corner[turns]), 0, 0) && Near(view.ToImage(other[turns]), 100, 0), $"Drehung {turns}: Lage");
                    view.DrawToBitmap(shot, view.ClientRectangle);
                    Check(shot.GetPixel(corner[turns].X, corner[turns].Y).ToArgb() == Color.Red.ToArgb()
                        && shot.GetPixel(other[turns].X, other[turns].Y).ToArgb() == Color.Blue.ToArgb(), $"Drehung {turns}: gezeichnetes Bild");
                    // Vergrößern an der Mausposition: der Punkt darunter bleibt stehen
                    var mouse = new Point(200, 210);
                    var before = view.ToImage(mouse);
                    view.ZoomTo(16, mouse);
                    Check(Near(view.ToImage(mouse), before.X, before.Y), $"Drehung {turns}: Punkt unter der Maus wandert");
                    view.Fit();
                }
                view.Turns = -1;
                Check(view.Turns == 3, "links herum");
            }

            using var page = new DigitalPage(new RigControl(() => null)) { Dock = DockStyle.None, Size = new Size(1140, 560) };
            page.ApplyTheme();
            Check(page.ImageSnapshot() is null, "ohne Bild nichts zu speichern");
            page.StartImage(300, 0, "Fax");
            var line = new byte[300];
            for (int row = 0; row < 900; row++) page.AddImageLine(row, line); // Bitmap wächst zweimal
            using (var upright = page.ImageSnapshot()) Check(upright is { Width: 300, Height: 900 }, "Speichern: nur empfangene Zeilen");
            page.TurnImage(-1);
            using (var turned = page.ImageSnapshot()) Check(turned is { Width: 900, Height: 300 }, "Speichern: gedreht");
            page.StartImage(300, 0, "Fax");
            page.AddImageLine(0, line);
            using (var next = page.ImageSnapshot())
                Check(next is { Width: 1, Height: 300 } && next.GetPixel(0, 0).R == 0, "Drehung bleibt beim nächsten Fax");
            page.StartImage(320, 256, "Martin M1");
            page.AddImageLine(0, new byte[960]);
            using (var sstv = page.ImageSnapshot()) Check(sstv is { Width: 320, Height: 256 }, "SSTV beginnt ungedreht");

            // Ausschnitt läuft mit, solange die letzte Zeile zu sehen ist
            using var tall = new Bitmap(200, 2000);
            using var follow = new ImageView { Interactive = true, Size = new Size(200, 300) };
            follow.SetImage(tall, 0);
            follow.ZoomTo(1);
            for (int rows = 1; rows <= 1500; rows++) follow.RowsReceived(rows);
            Check(Math.Abs(follow.ToImage(new Point(100, 300)).Y - 1500) < 1.5, "neue Zeilen: Ausschnitt läuft nicht mit");
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        log.WriteLine("Bildfenster: Drehen, Vergrößern, Mitlaufen, Speichern " + (ok ? "OK" : "FEHLER"));
        return ok;
    }
}
