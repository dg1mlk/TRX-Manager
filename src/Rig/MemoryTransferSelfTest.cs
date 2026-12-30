#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Speicherkanäle IC-705 → IC-7110: Übersetzung, Planung, Schreiben, Rücknahme und Assistent mit simulierten Geräten.</summary>
    public static class MemoryTransferSelfTest
    {
        private static TextWriter o = TextWriter.Null;
        private static bool ok;

        private static void Check(bool cond, string what) { if (!cond) { ok = false; o.WriteLine("  Kanalübertragung FEHLER: " + what); } }

        public static bool Run(TextWriter output)
        {
            o = output; ok = true;
            try { Codec(); Guard(); Placement(); Radio(); }
            catch (Exception ex) { ok = false; o.WriteLine("  Kanalübertragung FEHLER: " + ex); }
            o.WriteLine("Speicherkanäle IC-705 → IC-7110: übersetzen, planen, schreiben, zurücknehmen " + (ok ? "OK" : "FEHLER"));
            return ok;
        }

        private static MemoryChannel Fm(long hz, string name, int duplex = 0, long offset = 600000, ChannelTone tone = ChannelTone.Off)
        {
            var c = new MemoryChannel { Name = name, Rx = new ChannelSide { Hz = hz, Mode = ChannelMode.Fm, Duplex = duplex, OffsetHz = offset, Tone = tone } };
            c.Tx = c.Rx.Clone();
            return c;
        }

        private static string Address(string key) { return IcomBackup.ToHex(IcomBackup.ParseChannelKey(key)); }

        private static BackupData Read(SimulatedCivRadio sim, IcomProfile rig)
        {
            return new IcomBackup(new CivCatBridge(sim, rig), rig, null).Backup(false, true, (_, _) => { });
        }

        // ------------------------------------------------------------ Datensatz

        private static void Codec()
        {
            // Von Hand nach den Tabellen der beiden Handbücher zusammengesetzt (nicht mit Build): DB0XYZ 438,650 MHz FM FIL2, −7,6 MHz, TSQL 123,0 Hz, DTCS 754, ★2
            string side = "0000653804" + "05" + "02" + "00" + "12" + "00" + "000885" + "001230" + "100754" + "42" + "006007"
                + "4351435143512020" + "2020202020202020" + "2020202020202020";
            string hex = "02" + side + side + "44423058595A" + "20202020202020202020";
            var raw = IcomBackup.FromHex(hex);
            Check(raw.Length == 111, "Datensatz hat " + raw.Length + " Byte");
            foreach (var rig in new[] { RigProfiles.Ic705, RigProfiles.Ic7110 })
            {
                var c = IcomMemoryCodec.Parse(raw, rig);
                Check(c != null && c.Select == 2 && !c.Split && c.Name == "DB0XYZ" && c.Rx.Hz == 438650000 && c.Rx.Mode == ChannelMode.Fm && c.Rx.Filter == 2 && !c.Rx.Data
                    && c.Rx.Duplex == -1 && c.Rx.OffsetHz == 7600000 && c.Rx.Tone == ChannelTone.Tsql && c.Rx.RepeaterTone == 885 && c.Rx.SquelchTone == 1230
                    && c.Rx.Dtcs == 754 && c.Rx.DtcsTxReverse && !c.Rx.DtcsRxReverse && c.Rx.DigitalCode == 42 && c.Rx.Ur == "CQCQCQ", rig.Name + ": Datensatz gelesen");
                Check(c != null && IcomBackup.ToHex(IcomMemoryCodec.Build(c)) == IcomBackup.ToHex(raw), rig.Name + ": Datensatz unverändert zurückgebaut");
            }
            // Split: zweite Seite bleibt eigenständig
            var split = Fm(14250000, "DX Split"); split.Rx.Mode = split.Tx.Mode = ChannelMode.Usb; split.Split = true; split.Tx.Hz = 14255000; split.Tx.Data = true;
            var again = IcomMemoryCodec.Parse(IcomMemoryCodec.Build(split), RigProfiles.Ic7110);
            Check(again != null && again.SameAs(split) && again.Tx.Hz == 14255000 && again.Tx.Data, "Split mit eigener Sendeseite");
            // ohne Split: Sendeseite gleich der Empfangsseite
            var plain = Fm(145500000, "S20"); plain.Tx.Hz = 1;
            var p = IcomMemoryCodec.Build(plain);
            Check(p.Skip(1).Take(47).SequenceEqual(p.Skip(48).Take(47)), "ohne Split beide Seiten gleich");
            Check(IcomMemoryCodec.Parse(new byte[] { 0xFF }, RigProfiles.Ic705) == null && IcomMemoryCodec.Parse(raw.Take(64).ToArray(), RigProfiles.Ic7110) == null, "leer bzw. falsche Länge");

            // Tonmodi 4–7 erklärt nur das Handbuch des IC-7110
            var tone = (byte[])raw.Clone(); tone[9] = tone[56] = 0x16;
            Check(IcomMemoryCodec.Parse(tone, RigProfiles.Ic7110)!.Rx.Tone == ChannelTone.DtcsTxTsqlRx && IcomMemoryCodec.Parse(tone, RigProfiles.Ic705) is { ToneUnknown: true, Rx.Tone: ChannelTone.Off }, "unbekannte Ton-Einstellung");

            // Ampel
            Check(Level(Fm(145500000, "S20")) == TransferLevel.Ok, "Ampel grün");
            Check(Level(Fm(145500000, "Ein viel zu langer Name")) == TransferLevel.Adjusted && Level(Fm(145500000, "Würzburg")) == TransferLevel.Adjusted, "Ampel gelb (Name)");
            var odd = (byte[])raw.Clone(); odd[96] = 0xFC;
            Check(Level(IcomMemoryCodec.Parse(odd, RigProfiles.Ic705)!) == TransferLevel.Adjusted, "Ampel gelb (fremdes Zeichen)");
            Check(Level(IcomMemoryCodec.Parse(tone, RigProfiles.Ic705)!) == TransferLevel.Adjusted, "Ampel gelb (Ton)");
            Check(Level(Fm(300000000, "zu hoch")) == TransferLevel.Impossible && Level(new MemoryChannel { Rx = new ChannelSide { Hz = 7000000 } }) == TransferLevel.Impossible, "Ampel rot (Frequenz, Betriebsart)");
            var bad = Fm(145600000, "Relais", -1); bad.Rx.OffsetHz = -1;
            Check(Level(bad) == TransferLevel.Impossible, "Ampel rot (Ablage)");
            bad.Rx.Duplex = 0;
            Check(Level(bad) == TransferLevel.Ok, "unbenutzte Ablage stört nicht");
        }

        private static TransferLevel Level(MemoryChannel c) { MemoryConverter.Convert(c, RigProfiles.Ic7110, new List<string>(), out var l); return l; }

        // ------------------------------------------------------------ Sperre

        private static void Guard()
        {
            byte[] Clear(params int[] a) { return CivFrame.Build(0xBA, 0xE0, new byte[] { 0x1A, 0x00 }.Concat(a.Select(x => (byte)x)).Append((byte)0xFF).ToArray()); }
            var a = IcomBackup.ParseChannelKey("05-17");
            Check(!TxGuard.AllowCiv(Clear(0, 5, 0, 0x17)) && !TxGuard.WithMemoryClear(a, () => TxGuard.AllowCiv(Clear(0, 5, 0, 0x17))), "Löschen außerhalb der Rücknahme gesperrt");
            using (TxGuard.BeginCivRestore(new HashSet<int>()))
            {
                Check(!TxGuard.AllowCiv(Clear(0, 5, 0, 0x17)), "Löschen beim Schreiben gesperrt");
                Check(TxGuard.WithMemoryClear(a, () => TxGuard.AllowCiv(Clear(0, 5, 0, 0x17))) && !TxGuard.WithMemoryClear(a, () => TxGuard.AllowCiv(Clear(0, 5, 0, 0x18))), "nur genau der freigegebene Kanal löschbar");
                Check(!TxGuard.WithMemoryClear(a, () => TxGuard.AllowCiv(CivFrame.Build(0xBA, 0xE0, 0x0B))), "0B bleibt gesperrt");
                Check(!TxGuard.WithMemoryClear(IcomBackup.ParseChannelKey("100-02"), () => TxGuard.AllowCiv(Clear(1, 0, 0, 2))), "Anrufkanal nie löschbar");
                Check(!TxGuard.AllowCiv(Clear(0, 5, 0, 0x17)), "danach wieder gesperrt");
            }
        }

        // ------------------------------------------------------------ Planung

        private static BackupData Backup(IcomProfile rig, params (string Key, MemoryChannel C)[] channels)
        {
            var show = new IcomBackup(null, rig, null);
            var d = new BackupData { RadioId = rig.Id, Created = "2026-12-29T18:00:00" };
            foreach (var (key, c) in channels) d.Memories.Add(show.Decode(key, IcomMemoryCodec.Build(c)));
            return d;
        }

        private static string Places(List<TransferItem> items) { return string.Join(" ", items.Select(i => i.Write ? i.Target : i.Exists ? "=" + i.Target : "-")); }

        private static void Placement()
        {
            var src = Backup(RigProfiles.Ic705, ("00-01", Fm(145500000, "A")), ("00-02", Fm(145525000, "B")), ("00-03", Fm(145550000, "C")), ("99-99", Fm(145575000, "D")));
            var dst = Backup(RigProfiles.Ic7110, ("00-01", Fm(145500000, "A")), ("00-02", Fm(430000000, "alt")), ("99-99", Fm(431000000, "alt")), ("100-00", Fm(145500000, "Anruf")));
            var t = new MemoryTransfer(RigProfiles.Ic7110, dst);
            var items = MemoryTransfer.Load(src);
            Check(t.OccupiedCount == 3, "Anrufkanäle zählen nicht mit");

            t.Plan(items, new TransferPlacement());
            Check(Places(items) == "=00-01 00-04 00-03 99-00", "gleicher Platz, sonst ausweichen: " + Places(items));
            Check(items[1].Contested && items[1].Level == TransferLevel.Adjusted && !items[2].Contested && items[2].Level == TransferLevel.Ok, "Ampel bei belegtem Platz");
            foreach (var i in items) i.IfOccupied = OccupiedAction.Overwrite;
            t.Plan(items, new TransferPlacement());
            Check(Places(items) == "=00-01 00-02 00-03 99-99" && items[1].Old != null && items[2].Old == null, "überschreiben: " + Places(items));
            foreach (var i in items) i.IfOccupied = OccupiedAction.Skip;
            t.Plan(items, new TransferPlacement());
            Check(Places(items) == "=00-01 - 00-03 -", "überspringen: " + Places(items));
            // je Kanal verschieden
            items[1].IfOccupied = OccupiedAction.Overwrite; items[3].IfOccupied = OccupiedAction.NextFree; items[2].Skip = true;
            t.Plan(items, new TransferPlacement());
            Check(Places(items) == "=00-01 00-02 - 99-00", "je Kanal gewählt: " + Places(items));

            // der Reihe nach
            foreach (var i in items) { i.IfOccupied = OccupiedAction.NextFree; i.Skip = false; }
            t.Plan(items, new TransferPlacement { SamePlace = false, Group = 0, Channel = 1 });
            Check(Places(items) == "=00-01 00-03 00-04 00-05", "der Reihe nach: " + Places(items));
            t.Plan(items, new TransferPlacement { SamePlace = false, Group = 99, Channel = 98 });
            Check(Places(items) == "=00-01 99-98 - -" && items[3].Level == TransferLevel.Impossible, "am Ende kein freier Platz: " + Places(items));

            // Anrufkanäle der Quelle: nur auf Wunsch, auf freie normale Plätze, nie auf die Anrufkanäle des Ziels
            var calls = MemoryTransfer.Load(Backup(RigProfiles.Ic705, ("00-00", Fm(145525000, "B")), ("00-02", Fm(145550000, "C")), ("100-00", Fm(145500000, "Anruf")), ("100-03", Fm(433500000, "UHF"))));
            var callDst = Backup(RigProfiles.Ic7110, ("00-01", Fm(430000000, "alt")), ("100-00", Fm(145500000, "Anruf")), ("100-03", Fm(433000000, "eigen")));
            t = new MemoryTransfer(RigProfiles.Ic7110, callDst);
            t.Plan(calls, new TransferPlacement());
            Check(calls[2].IsCall && calls[2].From == "144 C1" && calls[3].From == "430 C2" && Places(calls) == "00-00 00-02 - -", "Anrufkanäle nicht vorausgewählt: " + Places(calls));
            foreach (var action in new[] { OccupiedAction.NextFree, OccupiedAction.Overwrite, OccupiedAction.Skip })
            {
                foreach (var i in calls) { i.Selected = true; i.IfOccupied = action; }
                t.Plan(calls, new TransferPlacement());
                Check(Places(calls) == "00-00 00-02 00-03 00-04" && calls[2].Level == TransferLevel.Ok && calls.All(i => i.Old == null), "Anrufkanäle auf freie Plätze (" + action + "): " + Places(calls));
            }
            foreach (var i in calls) i.IfOccupied = OccupiedAction.NextFree;
            t.Plan(calls, new TransferPlacement { SamePlace = false, Group = 7, Channel = 0 });
            Check(Places(calls) == "07-00 07-01 07-02 07-03", "Anrufkanäle der Reihe nach: " + Places(calls));

            // 500 Kanäle sind die Grenze des Geräts
            var full = Backup(RigProfiles.Ic7110, Enumerable.Range(0, 499).Select(n => ((10 + n / 100).ToString("00") + "-" + (n % 100).ToString("00"), Fm(430000000 + n * 12500, "K" + n))).ToArray());
            t = new MemoryTransfer(RigProfiles.Ic7110, full);
            t.Plan(items, new TransferPlacement());
            Check(items.Count(i => i.Write) == 1 && items.Count(i => i.Level == TransferLevel.Impossible) == 3, "Gerät voll: " + Places(items));

            var odd = Backup(RigProfiles.Ic7110, ("00-01", Fm(145500000, "A")));
            odd.Memories[0].Raw = odd.Memories[0].Raw.Substring(0, 128);
            Check(new MemoryTransfer(RigProfiles.Ic7110, odd).LayoutProblem != null, "abweichender Aufbau erkannt");
        }

        // ------------------------------------------------------------ Schreiben und zurücknehmen

        private static SimulatedCivRadio Target()
        {
            var sim = new SimulatedCivRadio(0xBA, 4, true);
            sim.Memories.Clear();
            sim.Memories[Address("00-02")] = IcomMemoryCodec.Build(Fm(430000000, "alt"));
            sim.Memories[Address("100-00")] = IcomMemoryCodec.Build(Fm(145500000, "Anruf"));
            return sim;
        }

        private static string State(SimulatedCivRadio sim) { return string.Join("|", sim.Memories.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + IcomBackup.ToHex(k.Value))); }

        private static BackupData Source()
        {
            var src = new SimulatedCivRadio(0xA4, 4);
            src.Memories.Clear();
            src.Memories[Address("00-01")] = IcomMemoryCodec.Build(Fm(145500000, "A"));
            src.Memories[Address("00-02")] = IcomMemoryCodec.Build(Fm(438650000, "DB0XYZ", -1, 7600000, ChannelTone.Tone));
            src.Memories[Address("07-42")] = IcomMemoryCodec.Build(Fm(145600000, "DB0ABC", -1));
            return Read(src, RigProfiles.Ic705);
        }

        private static void Radio()
        {
            Action<int, int> none = (_, _) => { };
            var src = Source();
            Check(src.Memories.Count == 3, "IC-705 gelesen");
            var sim = Target();
            string start = State(sim);
            var bridge = new CivCatBridge(sim, RigProfiles.Ic7110);
            var state = Read(sim, RigProfiles.Ic7110);
            var t = new MemoryTransfer(RigProfiles.Ic7110, state);
            var items = MemoryTransfer.Load(src);
            foreach (var i in items) i.IfOccupied = OccupiedAction.Overwrite;
            t.Plan(items, new TransferPlacement());
            sim.Written.Clear();
            var r = new TransferResult();
            t.Execute(bridge, items, r, _ => { }, () => false, none);
            Check(r.Written == 3 && r.Failed == 0 && r.Changes.Count == 3 && sim.Memories.Count == 4, "übertragen: " + r.Written + "/" + r.Failed);
            Check(sim.Written.Count == 3 && sim.Written.All(w => w.StartsWith("1A 00 00 ")), "nur drei Kanäle geschrieben, sonst nichts");
            Check(IcomMemoryCodec.Parse(sim.Memories[Address("00-02")], RigProfiles.Ic7110) is { Name: "DB0XYZ", Rx: { Duplex: -1, OffsetHz: 7600000, Tone: ChannelTone.Tone } }, "Relais angekommen");
            t.Plan(items, new TransferPlacement());
            Check(items.All(i => i.Exists && !i.Write), "zweiter Durchgang: alles schon vorhanden");
            var after = t.CurrentState(state);
            Check(after.Memories.Count == 4 && after.Memories.Last().Channel == "100-00" && after.Validate() == null, "Stand danach");

            // Rücknahme ohne Löschen: neue Kanäle bleiben stehen
            var u = new UndoResult();
            t.Undo(bridge, r, u, _ => { }, () => false, none);
            Check(u.Restored == 1 && u.Kept == 2 && u.Cleared == 0 && sim.Memories.Count == 4 && IcomMemoryCodec.Parse(sim.Memories[Address("00-02")], RigProfiles.Ic7110)!.Name == "alt", "Rücknahme, neue Kanäle behalten");
            // einer wird gelöscht, einer ist am Gerät geändert worden und bleibt trotz Auswahl
            foreach (var c in r.Changes) c.Clear = true;
            sim.Memories[Address("07-42")] = IcomMemoryCodec.Build(Fm(145600000, "von Hand"));
            u = new UndoResult();
            t.Undo(bridge, r, u, _ => { }, () => false, none);
            Check(u.Cleared == 1 && u.Changed.SequenceEqual(new[] { "07-42" }) && !sim.Memories.ContainsKey(Address("00-01")) && sim.Memories.ContainsKey(Address("07-42")), "gelöscht wird nur, was noch den übertragenen Inhalt hat");
            sim.Memories.Remove(Address("07-42"));
            Check(State(sim) == start, "alter Stand wiederhergestellt");

            // Anrufkanal der Quelle landet auf einem normalen Platz und lässt sich zurücknehmen
            var withCall = Backup(RigProfiles.Ic705, ("100-02", Fm(433500000, "UHF Anruf")));
            t = new MemoryTransfer(RigProfiles.Ic7110, state);
            var call = MemoryTransfer.Load(withCall);
            call[0].Selected = true;
            t.Plan(call, new TransferPlacement());
            sim.Written.Clear(); r = new TransferResult();
            t.Execute(bridge, call, r, _ => { }, () => false, none);
            Check(r.Written == 1 && sim.Written.Count == 1 && sim.Written[0].StartsWith("1A 00 00 00 00 00 ") && IcomMemoryCodec.Parse(sim.Memories[Address("00-00")], RigProfiles.Ic7110)!.Name == "UHF Anruf", "Anrufkanal auf normalen Platz geschrieben");
            r.Changes[0].Clear = true; u = new UndoResult();
            t.Undo(bridge, r, u, _ => { }, () => false, none);
            Check(u.Cleared == 1 && State(sim) == start, "Anrufkanal zurückgenommen, Anrufkanal des Ziels unverändert");

            // Kanal am Gerät geändert, nachdem die Vorschau stand: nicht überschreiben
            t = new MemoryTransfer(RigProfiles.Ic7110, state);
            t.Plan(items, new TransferPlacement());
            sim.Memories[Address("00-02")] = IcomMemoryCodec.Build(Fm(431000000, "von Hand 2"));
            r = new TransferResult();
            t.Execute(bridge, items, r, _ => { }, () => false, none);
            Check(r.Written == 2 && r.Failed == 1 && IcomMemoryCodec.Parse(sim.Memories[Address("00-02")], RigProfiles.Ic7110)!.Name == "von Hand 2", "zwischenzeitliche Änderung bleibt");

            // Abbruch nach dem ersten Kanal: Rest bleibt unberührt, Rücknahme kennt genau diesen Kanal
            sim = Target(); bridge = new CivCatBridge(sim, RigProfiles.Ic7110);
            t = new MemoryTransfer(RigProfiles.Ic7110, state);
            t.Plan(items, new TransferPlacement());
            r = new TransferResult(); int asked = 0;
            t.Execute(bridge, items, r, _ => { }, () => asked++ > 0, none);
            Check(r.Canceled && r.Written == 1 && r.Changes.Count == 1 && sim.Memories.Count == 3, "Abbruch");

            // Verbindung reißt gleich nach dem Schreiben ab: Zurückgenommen wird nur, was sicher von der Übertragung stammt
            foreach (var (place, had) in new[] { ("00-02", true), ("00-01", false) })
                foreach (bool byHand in new[] { true, false })
                {
                    string what = "keine Rückmeldung, " + (had ? "belegter" : "leerer") + " Platz, " + (byHand ? "danach von Hand geändert" : "unverändert");
                    var lost = Target(); string before = State(lost);
                    var lostBridge = new CivCatBridge(lost, RigProfiles.Ic7110);
                    t = new MemoryTransfer(RigProfiles.Ic7110, state);
                    t.Plan(items, new TransferPlacement());
                    lost.OffAfterMemoryWrite = true;
                    r = new TransferResult();
                    t.Execute(lostBridge, items.Where(i => i.Target == place), r, _ => { }, () => false, none);
                    Check(r.Stopped && r.Written == 0 && r.Changes.Count == 1 && r.Changes[0].After == null && State(lost) != before, what + ": geschrieben, Antwort fehlt");
                    lost.PoweredOff = lost.OffAfterMemoryWrite = false;
                    if (byHand) lost.Memories[Address(place)] = IcomMemoryCodec.Build(Fm(432000000, "von Hand 3"));
                    string now = State(lost);
                    foreach (var c in r.Changes) c.Clear = c.Before == null;
                    u = new UndoResult();
                    t.Undo(lostBridge, r, u, _ => { }, () => false, none);
                    if (byHand) Check(u.Unknown.SequenceEqual(new[] { place }) && u.Restored + u.Cleared == 0 && State(lost) == now, what + ": muss stehen bleiben");
                    else Check(u.Unknown.Count == 0 && u.Restored + u.Cleared == 1 && r.Changes.Count == 0 && State(lost) == before, what + ": zurücknehmen");
                }

            // Gerät antwortet nicht mehr: anhalten
            sim.PoweredOff = true;
            r = new TransferResult();
            t.Execute(bridge, items, r, _ => { }, () => false, none);
            Check(r.Stopped && r.Written == 0 && r.Failed == 1 && r.Changes.Count == 0, "keine Antwort");
            Check(!TxGuard.AllowCiv(CivFrame.Build(0xBA, 0xE0, new byte[] { 0x1A, 0x00, 0, 0, 0, 1 }.Concat(IcomMemoryCodec.Build(Fm(145500000, "A"))).ToArray())), "danach wieder gesperrt");
        }

        // ------------------------------------------------------------ Assistent (braucht Fenster)

        private static MemoryTransferDialog Dialog(string folder, SimulatedCivRadio sim, string file)
        {
            var lc = new LiveController(_ => new CivCatBridge(sim, RigProfiles.Ic7110), _ => { }, RigProfiles.Ic7110);
            var host = new MemoryTransferDialog.Host
            {
                Files = new BackupFileStore(() => folder), Cancel = () => lc.CancelExclusive(),
                Run = async (_, work) => { try { await lc.RunOnceAsync(work, _ => { }); return true; } catch (Exception ex) { Console.WriteLine("  " + ex.Message); return false; } }
            };
            return new MemoryTransferDialog(RigProfiles.Ic7110, host, file);
        }

        /// <summary>Den Assistenten mit simuliertem Gerät wirklich durchklicken, bei wanted &lt; 6 dort ein Bild speichern.</summary>
        internal static int Snapshot(string png, int wanted)
        {
            string folder = Path.Combine(Path.GetTempPath(), "trx-uebertragung-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var keep = RigProfiles.Current; int code = 1;
            try
            {
                RigProfiles.Current = RigProfiles.Ic7110;
                Theme.Current = Theme.Radio(0);
                var list = new List<(string, MemoryChannel)>
                {
                    ("00-01", Fm(145500000, "S20 Anruf")), ("00-02", Fm(438650000, "DB0XYZ", -1, 7600000, ChannelTone.Tone)), ("00-03", Fm(145600000, "DB0ABC", -1)),
                    ("01-00", Fm(145575000, "Würzburg")), ("01-01", Fm(300000000, "zu hoch"))
                };
                for (int n = 0; n < 15; n++) list.Add(("02-" + n.ToString("00"), Fm(430012500 + n * 25000, "Simplex " + (n + 1))));
                list.Add(("100-00", Fm(145500000, "2 m Anruf"))); list.Add(("100-02", Fm(433500000, "70 cm Anruf")));
                string file = Path.Combine(folder, "IC-705_Kanäle.json");
                var src = Backup(RigProfiles.Ic705, list.ToArray());
                foreach (var m in src.Memories.Where(m => m.Channel == "01-00")) m.Raw = m.Raw.Substring(0, 190) + "57FC727A62757267" + m.Raw.Substring(206); // „W·rzburg“ mit fremdem Zeichen
                // nicht erklärte Ton-Einstellung: Beispiel für „wird angepasst“
                foreach (var m in src.Memories.Where(m => m.Channel == "00-03")) m.Raw = m.Raw.Substring(0, 18) + "15" + m.Raw.Substring(20);
                BackupFileStore.WriteFile(src, file);
                var sim = Target();
                sim.Memories[Address("02-03")] = IcomMemoryCodec.Build(Fm(439000000, "DB0OLD", -1, 7600000));
                sim.Memories[Address("00-01")] = IcomMemoryCodec.Build(Fm(145500000, "S20 Anruf"));
                string start = State(sim);
                using var d = Dialog(folder, sim, file);
                d.StartPosition = FormStartPosition.Manual; d.Location = new Point(20, 20);
                d.Shown += async (_, _) =>
                {
                    try
                    {
                        await d.DemoTo(Math.Min(wanted, 3));
                        if (wanted > 3) { foreach (var i in d.Items) i.IfOccupied = OccupiedAction.Overwrite; d.DemoReplan(); await d.DemoTo(Math.Min(wanted, 5)); }
                        if (wanted >= 6)
                        {
                            bool sent = d.Done is { Written: 18, Failed: 0 };
                            await d.DemoUndo(true);
                            Console.WriteLine(d.ResultText);
                            bool same = State(sim) == start;
                            Console.WriteLine("Assistent: " + (sent && same ? "OK" : "FEHLER (geschrieben " + d.Done?.Written + ", alter Stand " + same + ")"));
                            code = sent && same ? 0 : 1;
                        }
                        else code = 0;
                        d.Activate(); Application.DoEvents(); await Task.Delay(400);
                        using var bmp = new Bitmap(d.Width, d.Height);
                        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(d.Location, Point.Empty, d.Size);
                        bmp.Save(png);
                    }
                    catch (Exception ex) { Console.WriteLine(ex); code = 1; }
                    d.Close();
                };
                Application.Run(d);
            }
            finally { RigProfiles.Current = keep; try { Directory.Delete(folder, true); } catch (IOException) { } }
            return code;
        }
    }
}
