#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Ft991aBackup.Contests
{
    /// <summary>Conteste: gerechnete Termine gegen die Angaben der Veranstalter, Zeiten, Filter, Merkliste und Erinnerung, Band einstellen mit simuliertem Gerät.</summary>
    internal static class ContestSelfTest
    {
        /// <summary>Beginn und Ende, wie die Veranstalter sie nennen (gelesen 02.01.2027), UTC.</summary>
        private static readonly string[] Published =
        {
            "darc-10m 2027-01-10 09:00 2027-01-10 10:59", "darc-rtty 2027-01-12 18:00 2027-01-12 19:29", "darc-rtty 2027-04-13 18:00 2027-04-13 19:29", "darc-rtty 2027-07-13 18:00 2027-07-13 19:29",
            "darc-rtty 2027-10-12 18:00 2027-10-12 19:29", "darc-ft4 2027-02-09 19:00 2027-02-09 20:29", "darc-ft4 2027-05-11 19:00 2027-05-11 20:29", "darc-ft4 2027-08-10 19:00 2027-08-10 20:29",
            "darc-ft4 2027-11-09 19:00 2027-11-09 20:29", "darc-hell-kurz 2027-02-16 18:00 2027-02-16 18:59", "darc-hell-kurz 2026-11-17 18:00 2026-11-17 18:59", "darc-cwa 2026-09-08 18:00 2026-09-08 18:59",
            "darc-cwa 2027-03-09 18:00 2027-03-09 18:59", "darc-cwa 2027-09-07 18:00 2027-09-07 18:59", "darc-cwa 2027-12-07 18:00 2027-12-07 18:59", "darc-ostern 2027-03-29 15:00 2027-03-29 17:29",
            "darc-ostern 2026-04-06 15:00 2026-04-06 17:29", "darc-fd-cw 2027-06-05 15:00 2027-06-06 14:59", "darc-fd-ssb 2027-09-04 13:00 2027-09-05 12:59", "darc-wae-cw 2027-08-14 00:00 2027-08-15 23:59",
            "darc-wae-ssb 2027-09-11 00:00 2027-09-12 23:59", "darc-wae-rtty 2027-11-13 00:00 2027-11-14 23:59", "darc-hell 2027-10-02 16:00 2027-10-03 11:00", "darc-ac 2027-10-16 12:00 2027-10-16 14:29",
            "darc-wag 2027-10-16 15:00 2027-10-17 14:59", "darc-xmas 2027-12-26 08:30 2027-12-26 10:59", "darc-ukw-winter 2027-02-06 09:00 2027-02-07 12:59", "darc-ukw-03 2027-03-06 14:00 2027-03-07 13:59",
            "darc-ukw-04 2027-04-03 12:00 2027-04-03 15:59", "darc-ukw-05 2027-05-01 14:00 2027-05-02 13:59", "darc-ukw-06 2027-06-05 14:00 2027-06-06 13:59", "darc-ukw-07 2027-07-03 14:00 2027-07-04 13:59",
            "darc-ukw-sommer 2027-08-07 07:00 2027-08-08 11:59", "darc-ukw-09 2027-09-04 14:00 2027-09-05 13:59", "darc-ukw-10 2027-10-02 14:00 2027-10-03 13:59", "darc-ukw-11 2027-11-06 14:00 2027-11-07 13:59",
            "ft4-fd 2027-01-02 12:00 2027-01-03 12:00", "ha-dx 2027-01-16 12:00 2027-01-17 12:00", "bartg-sprint 2027-01-23 12:00 2027-01-24 11:59", "cq160-cw 2027-01-29 22:00 2027-01-31 22:00", "cq160-ssb 2027-02-26 22:00 2027-02-28 22:00",
            "uba-ssb 2026-01-31 13:00 2026-02-01 13:00", "uba-cw 2026-02-28 13:00 2026-03-01 13:00", "wpx-rtty 2026-02-14 00:00 2026-02-15 23:59", "pacc 2026-02-14 12:00 2026-02-15 12:00",
            "rdxc 2023-03-18 12:00 2023-03-19 11:59", "bartg 2027-03-20 02:00 2027-03-22 01:59", "bartg 2030-03-16 02:00 2030-03-18 01:59", "wpx-ssb 2026-03-28 00:00 2026-03-29 23:59",
            "sp-dx 2026-04-04 15:00 2026-04-05 14:59", "wpx-cw 2026-05-30 00:00 2026-05-31 23:59", "iota 2026-07-25 12:00 2026-07-26 12:00", "ww-digi 2026-08-29 12:00 2026-08-30 11:59",
            "cqww-rtty 2026-09-26 00:00 2026-09-27 23:59", "cqww-ssb 2026-10-24 00:00 2026-10-25 23:59", "okom-cw 2026-11-14 12:00 2026-11-15 11:59", "cqww-cw 2026-11-28 00:00 2026-11-29 23:59",
            // nie am 1. Januar; letztes volles Wochenende, wenn der Monat mit einem Samstag endet
            "arrl-rtty 2027-01-02 18:00 2027-01-03 23:59", "arrl-rtty 2028-01-08 18:00 2028-01-09 23:59", "cqww-ssb 2026-10-24 00:00 2026-10-25 23:59", "ref-cw 2026-01-24 06:00 2026-01-25 18:00"
        };

        internal static bool Run(TextWriter output)
        {
            var (current, selected) = (RigProfiles.Current, RigProfiles.Selected);
            try
            {
                Rules();
                Times();
                if (OperatingSystem.IsWindows()) { RigProfiles.Current = RigProfiles.Ic7110; Page(); }
                output.WriteLine("Conteste: Termine, Zeiten, Filter, Merkliste und Band einstellen OK");
                return true;
            }
            catch (Exception ex) { output.WriteLine("Conteste: FEHLER " + ex); return false; }
            finally { (RigProfiles.Current, RigProfiles.Selected) = (current, selected); }
        }

        private static void Check(string what, bool ok) { if (!ok) throw new InvalidOperationException(what); }
        private static DateTime Utc(string s) => DateTime.ParseExact(s, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        private static void Rules()
        {
            var all = ContestList.All;
            foreach (string line in Published)
            {
                var p = line.Split(' ');
                var c = all.Single(x => x.Id == p[0]);
                DateTime from = Utc(p[1] + " " + p[2]), to = Utc(p[3] + " " + p[4]);
                Check("Termin fehlt: " + line, ContestList.Dates(c, from.Year).Select(d => new Occurrence(c, d)).Any(o => o.Start == from && o.End == to));
            }
            Check("Kennungen doppelt", all.Select(c => c.Id).Distinct().Count() == all.Length);
            foreach (var c in all)
            {
                Check(c.Id + ": Adresse", Uri.TryCreate(c.Url, UriKind.Absolute, out var u) && u.Scheme == "https");
                Check(c.Id + ": Abschnitte", c.Sessions.All(s => s.To > s.From) && c.Sessions.Zip(c.Sessions.Skip(1)).All(s => s.First.To < s.Second.From));
                foreach (string mode in c.Modes)
                {
                    var spots = c.Bands.Select(b => ContestSpot.For(c, mode, b)).ToArray();
                    Check(c.Id + ": Bänder ohne Frequenz in " + mode, spots.Count(s => s != null) >= Math.Max(1, c.Bands.Length - 1)); // FT4 hat auf 160 m keine feste Frequenz
                    foreach (var s in spots) Check($"{c.Id}: {mode} {s?.Band} außerhalb", s == null || s.Contains(s.TuneHz) && (s.Band == "23 cm" || HamBand.Of(s.TuneHz)?.Name == s.Band));
                }
                for (int y = 2027; y < 2040; y++)
                    foreach (var d in ContestList.Dates(c, y)) Check(c.Id + ": falsches Jahr", d.Year == y);
            }
            Check("Ostern", ContestList.Easter(2027) == new DateTime(2027, 3, 28) && ContestList.Easter(2038) == new DateTime(2038, 4, 25) && ContestList.Easter(2024) == new DateTime(2024, 3, 31));
        }

        private static void Times()
        {
            Occurrence One(string id, string at) => ContestList.Between(Utc(at), Utc(at).AddDays(20)).First(o => o.Contest.Id == id);
            var rtty = One("arrl-rtty", "2027-01-02 12:00");
            Check("vor Beginn", !rtty.Running(Utc("2027-01-02 17:59")) && rtty.Running(Utc("2027-01-02 18:00")));
            Check("23:59 gehört noch dazu", rtty.Running(Utc("2027-01-03 23:59")) && !rtty.Running(Utc("2027-01-04 00:00")));
            var ha = One("ha-dx", "2027-01-10 00:00");
            Check("Ende 12:00", !ha.Running(Utc("2027-01-17 12:00")));
            var winter = One("darc-ukw-winter", "2027-02-01 00:00");
            Check("Pause in der Nacht", winter.Pause(Utc("2027-02-06 20:00")) && !winter.Running(Utc("2027-02-06 20:00")) && winter.Running(Utc("2027-02-07 09:30")));
            Check("über den Jahreswechsel", ContestList.Between(Utc("2026-12-31 12:00"), Utc("2027-01-20 00:00")).Any(o => o.Contest.Id == "arrl-rtty"));
            Check("vorbei fällt weg", ContestList.Between(Utc("2027-01-10 11:00"), Utc("2027-01-11 00:00")).All(o => o.Contest.Id != "darc-10m"));

            DateTime L0(string s) => DateTime.ParseExact(s, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            var weekend = (L0("2027-01-08 12:00"), L0("2027-01-11 06:00"));
            foreach (string at in new[] { "2027-01-04 06:00", "2027-01-06 12:00", "2027-01-10 23:00", "2027-01-11 05:59" }) Check("Wochenende am " + at, ContestPage.WeekendOf(L0(at)) == weekend);
            Check("nächstes Wochenende", ContestPage.WeekendOf(L0("2027-01-11 06:00")).From == L0("2027-01-15 12:00"));
        }

        /// <summary>Seite mit simuliertem IC-7110. Gesendet wird nie, gespeichert auch nichts.</summary>
        private static void Page()
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true) { FrequencyHz = 145500000 };
            var live = new LiveController(() => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            var rig = new RigControl(() => live);
            using var form = new Form { ClientSize = new Size(1300, 620), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
            bool Pump(Func<bool> done, int ms)
            {
                for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; Thread.Sleep(5)) { Application.DoEvents(); if (done()) return true; }
                return false;
            }
            try
            {
                var page = new ContestPage(rig);
                form.Controls.Add(page);
                form.Show();
                page.Demo();
                page.Visible = true;
                page.ApplyTheme();
                live.StatusChanged += st => { try { form.BeginInvoke(() => rig.OnStatus(st)); } catch (InvalidOperationException) { } };
                live.Start();
                Check("Gerätedaten", Pump(() => rig.LastStatus is { Valid: true }, 10000));

                string Ids(IEnumerable<Occurrence> o) => string.Join(" ", o.Select(x => x.Contest.Id));
                Check("Wochenende: " + Ids(page.Weekend), Ids(page.Weekend) == "ft4-fd arrl-rtty");
                Check("läuft " + page.Running, page.Running == 2 && page.Selected?.Contest.Id == "ft4-fd");
                Check("Liste: " + Ids(page.Later.Take(3)), Ids(page.Later.Take(3)) == "darc-10m darc-rtty ha-dx" && page.Later.Count > 50);
                page.Filter(3); Check("DARC", page.Weekend.Count == 0 && page.Later.All(o => o.Contest.Darc) && page.Selected == page.Later[0]);
                page.Filter(2); Check("UKW", page.Later.Count == 10 && page.Later.All(o => o.Contest.Vhf));
                page.Filter(1, 4); Check("Digital", page.Later.Count > 3 && page.Later.All(o => o.Contest.Digital));
                page.Filter(0, 1, 1); Check("CW auf 160 m", page.Later.Any(o => o.Contest.Id == "cq160-cw") && page.Later.All(o => o.Contest.Modes.Contains("CW") && o.Contest.Bands.Contains("160 m")));
                page.Filter(4); Check("Merkliste", page.Later.All(o => o.Contest.Id is "darc-10m" or "darc-rtty") && page.Later.Count == 5);

                page.Filter(0);
                page.Pick("arrl-rtty");
                Check("Bänder RTTY", string.Join(" ", page.Detail.BandNames) == "80 m 40 m 20 m 15 m 10 m");
                page.Detail.PressBand("20 m");
                Check("RTTY eingestellt: " + rig.CurrentFrequencyHz, Pump(() => rig.CurrentFrequencyHz == 14083000 && rig.LastStatus.Mode == '6', 8000));
                page.Pick("darc-10m");
                page.Detail.PressMode("SSB");
                page.Detail.PressBand("10 m");
                Check("SSB eingestellt: " + rig.CurrentFrequencyHz, Pump(() => rig.CurrentFrequencyHz == 28305000 && rig.LastStatus.Mode == '2', 8000));
                page.Pick("darc-ukw-03");
                Check("Betriebsart bleibt, 23 cm fehlt am IC-7110", page.Detail.Mode == "SSB" && string.Join(" ", page.Detail.BandNames) == "2 m 70 cm");
                Check("sendet nicht", !rig.Transmitting && !sim.Transmitting && sim.Shift == 0);

                var reminders = new List<string>();
                page.Remind += reminders.Add;
                page.Visible = false; // erinnert auch, wenn ein anderer Reiter offen ist
                page.Clock = Utc("2027-01-10 08:44"); Check("zu früh erinnert", reminders.Count == 0);
                page.Clock = Utc("2027-01-10 08:45"); page.Clock = Utc("2027-01-10 08:46");
                Check("einmal erinnert", reminders.Count == 1 && reminders[0].Contains("DARC 10-m-Contest"));
                page.Clock = Utc("2027-01-10 09:00"); Check("läuft", page.Running == 1);
                page.Visible = true;
                page.Clock = Utc("2027-01-10 11:00"); Check("vorbei", page.Running == 0 && page.Weekend.Any(o => o.Contest.Id == "darc-10m"));
                page.Clock = Utc("2027-01-11 12:00"); Check("nächstes Wochenende", Ids(page.Weekend) == "ha-dx" && page.Later[0].Contest.Id == "darc-rtty");
            }
            finally { live.Stop(); }
        }
    }
}
