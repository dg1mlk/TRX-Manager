# Anleitung TRX-Manager

## Überblick
Der TRX-Manager (bis Version 0.0.10 „FT-991A Manager“) bedient und sichert den Yaesu FT-991A über das USB-Kabel (CAT-Schnittstelle), außerdem Icom IC-7300, IC-705 und IC-7110 (USB, IC-705/IC-7110 auch über WLAN), den Icom IC-910H (CI-V-Kabel), den Kenwood TS-590S und den Empfänger Icom IC-R8500 (RS-232, auch übers Netzwerk).

Was das Programm kann:
- **Live-Betrieb:** Speicherkanäle aufrufen und alle wichtigen Funktionen (Filter, DNR, ATT, Leistung, CW …) vom PC aus schalten.
- **DX-Cluster:** DX-Meldungen empfangen und per Klick die Frequenz einstellen.
- **Digital:** CW, RTTY, Wetterfax, SSTV und WSPR über die USB-Soundkarte des Geräts dekodieren.
- **Logbuch:** Funkkontakte aus dem Reiter Digital von selbst eintragen, andere von Hand, und als ADIF-Datei ausgeben.
- **KW-Hörplan:** deutschsprachige Kurzwellensendungen anzeigen und per Klick einstellen.
- **Satelliten:** Überflüge der Amateurfunksatelliten am eigenen Standort anzeigen, Empfang einstellen und dem Doppler nachführen.
- **Conteste:** Termine der Conteste mit Ortszeit, Austausch und Bändern anzeigen, Band per Klick einstellen, an gemerkte erinnern.
- **Speicherkanäle und Menü-Einstellungen:** aus dem Gerät lesen, bearbeiten, als Datei sichern und zurückschreiben.

Das Programm sendet nur auf ausdrückliche Anforderung (Reiter **Digital** oder Knopf **TX** oben rechts) und nur mit eingetragenem Rufzeichen. Mehr dazu im Kapitel „Sicherheit“.

Die Reiter oben wählen den Bereich, „Speicherkanäle“ und „Menü-Einstellungen“ stehen rechts. Rechts in der Reiterzeile stehen „Verbindung“, Sprache (🌐), „Hilfe“ und „Info“. Unten läuft das **Protokoll** mit allen Meldungen. Beim ersten Start ist es zugeklappt; ein Klick auf „PROTOKOLL“ klappt es auf und wieder zu, das Programm merkt sich die Wahl. Ist es zu, erscheint die letzte Störung oder Ablehnung farbig neben der Überschrift. Größe, Lage und Reiter des Fensters merkt sich das Programm bis zum nächsten Start.

**Notebook bleibt wach:** Solange das Programm läuft, auch ohne Live-Betrieb, schaltet Windows den Bildschirm nicht von selbst ab und geht nicht in den Energiesparmodus oder Ruhezustand. Nach dem Beenden gelten wieder die Einstellungen von Windows; das Programm ändert sie nicht. Weiter wirksam bleiben der zugeklappte Deckel, die Ein/Aus-Taste, „Energie sparen“ im Startmenü und das Abschalten bei fast leerem Akku. Soll das Notebook auch zugeklappt weiterlaufen, in der Systemsteuerung unter „Energieoptionen“ beim Zuklappen „Nichts unternehmen“ wählen.

## Installation und Updates
**Installieren:** `TRX-Manager-Setup-….exe` von dg1mlk.de ausführen. Administratorrechte sind nicht nötig. Das Programm braucht die kostenlose **.NET 10 Desktop Runtime** (x64); fehlt sie, öffnet das Setup die Download-Seite.

**USB-Treiber:** Für den FT-991A muss der Yaesu-USB-Treiber (Silicon Labs CP210x) installiert sein. Er legt zwei COM-Ports an; das Programm verwendet den „Enhanced COM Port“.

**Updates:**
- Das Programm sieht beim Start und danach alle 3 Stunden auf dg1mlk.de nach einer neuen Version.
- Gibt es eine, erscheint oben rechts ein Update-Knopf und einmal das Update-Fenster mit den Änderungen.
- „Jetzt installieren“ lädt das Setup, prüft die SHA-256-Prüfsumme und startet es.
- Läuft gerade ein Lese- oder Schreibvorgang am Gerät, wartet der Hinweis, bis er fertig ist.
- Nach dem Update zeigt das Programm einmal „Neu in Version …“.
- Abschalten lässt sich die automatische Suche unter **Info**. Dort gibt es auch „Jetzt nach Updates suchen“.

**Eigene Daten** liegen in `%APPDATA%\TRX-Manager` (Einstellungen, DX-Cluster-Zugang, KW-Sendeplan mit Senderstandorten, eigener Locator, letzte Frequenz je Band). Sicherungen landen standardmäßig in `Dokumente\FT991A-Backup`. Eine Deinstallation lässt beides stehen.

## Verbindung zum Gerät
Normalerweise ist nichts einzustellen:
- Beim Start sucht das Programm den „Enhanced COM Port“ des FT-991A, prüft die Verbindung und startet den Live-Betrieb.
- Wird das USB-Kabel später eingesteckt, erkennt es das ebenfalls.
- Antwortet das Gerät nicht, probiert es die Baudraten 4800, 9600, 19200 und 38400 durch und übernimmt die passende.
- Der Punkt im Knopf **„Verbindung“** zeigt den Zustand: grün = verbunden.

**Manuell einstellen** (Knopf „Verbindung“), nur wenn die Automatik nicht klappt:
- **COM-Port:** im Windows-Geräte-Manager unter „Anschlüsse“ der „Enhanced COM Port“.
- **Baudrate:** muss zu Menü **031 CAT RATE** am Gerät passen (ab Werk 4800; 38400 empfohlen).
- **Stoppbits:** 1; wenn keine Antwort kommt, 2 ausprobieren.
- **Simulation:** alles ohne Funkgerät ausprobieren. Beim ersten Start geht das auch mit der Schaltfläche **„Simulation ausprobieren“** im Reiter Live-Betrieb.

**Eigene Station:** Links unten im Fenster hinter dem Zahnrad stehen das eigene Rufzeichen und der Locator. Das Rufzeichen ist nötig zum Senden und für den DX-Cluster, der Locator für Entfernungen und für WSPR. Beides lässt sich weiterhin auch in den Reitern DX-Cluster, KW-Hörplan und Baken eintragen, es sind dieselben Angaben.

**Andere CAT-Programme** (WSJT-X, Logbuch, ADMS) können den COM-Port nicht gleichzeitig benutzen. Entweder diese vorher schließen oder oben rechts **„Live“** drücken; dann ist der Port frei.

**Icom IC-910H** (2 m, 70 cm und mit der Einheit UX-910 auch 23 cm): bisher nur mit simuliertem Gerät geprüft.
- **Kabel:** ein USB-CI-V-Kabel (oder der Pegelwandler CT-17) an die 3,5-mm-Buchse **REMOTE** auf der Rückseite. Es überträgt nur die Steuerung, keinen Ton.
- **Am Gerät**, Set-Modus: CI-V-Baudrate **Auto** oder **19200**, CI-V-Adresse **60h** (ab Werk).
- **Im Programm:** unter ⚙ das Gerät **IC-910H** anlegen und den COM-Port des Kabels wählen. Baudrate 19200 und Adresse 60 sind schon eingetragen.
- Gesteuert wird das Hauptband (MAIN). Liegt die gewünschte Frequenz im Nebenband (SUB), tauscht das Programm beide. Ein Band, das in keinem von beiden gewählt ist, musst du am Gerät wählen, falls es die Frequenz nicht annimmt.
- Es gibt LSB, USB, CW und FM. Einen Datenmodus hat das Gerät nicht, digital wird deshalb in USB gesendet. Der Ton dafür muss über die DATA-Buchse des Geräts kommen.
- Manche Werte kann man laut Handbuch nur setzen, nicht abfragen. Antwortet das Gerät darauf nicht, zeigt das Programm den zuletzt hier gesetzten Wert, vorher „–“. Meldet es nicht, ob Split oder Ablage eingeschaltet ist, sendet das Programm nicht.
- Nicht möglich sind Ein- und Ausschalten, Band-Scope, das Lesen der Speicherkanäle und der Menü-Einstellungen sowie das Senden auf 23 cm vom Programm aus. Der Satellitenmodus des Geräts (MAIN und SUB gekoppelt) wird nicht gesteuert.

## IC-R8500 und Netzwerk (seriell über TCP)
Der IC-R8500 hat eine RS-232C-Buchse. Es gibt zwei Wege:
- **Am PC:** USB-RS232-Adapter an die Buchse, unter ⚙ das Gerät **IC-R8500** anlegen, Verbindung **USB** und den COM-Port des Adapters wählen.
- **Übers Netzwerk:** Der Adapter steckt an einem Raspberry Pi beim Empfänger. Dort reicht das Programm **ser2net** die Daten ins Netzwerk weiter. Verbindung **„Netzwerk (seriell über TCP)“** wählen, Adresse des Pi und TCP-Port eintragen. Diese Verbindungsart gibt es nur für den IC-R8500.

**Raspberry Pi einrichten:**
1. `sudo apt install ser2net`
2. Adapter einstecken; er heißt meist `/dev/ttyUSB0`. Dauerhaft gleich bleibt der Name unter `/dev/serial/by-id/`.
3. Am Ende von `/etc/ser2net.yaml` diese eine Zeile anfügen (ser2net ab Version 4): `connection: &r8500 {accepter: "tcp,4000", connector: "serialdev,/dev/ttyUSB0,19200n81,local", options: {kickolduser: true}}`
4. `sudo systemctl restart ser2net`

- Der Zugang muss `tcp` heißen, nicht `telnet`.
- Die Baudrate steht in dieser Datei, nicht im Programm. Am Empfänger im Set-Modus **CIV BAUD** auf AUTO oder 19200 und **CIV ADRS** auf 4A lassen.
- Die Verbindung ist unverschlüsselt und hat kein Kennwort. Den Port nur im eigenen Netz oder über VPN benutzen, nicht ins Internet freigeben.
- Der Empfangston wird nicht übertragen.

**Was geht:** Frequenz von 0,1 bis 2000 MHz, Betriebsarten LSB, USB, CW, FM, FM-N, WFM (ab 30 MHz), AM und AM-N, S-Meter, Filter (FIL), Speicher sowie Ein- und Ausschalten. Frequenzen ab 1000 MHz mit Einheit eingeben, z. B. `1296 MHz`.

**Speicher:** **BANK** wählt eine der Bänke 00 bis 19, **▲/▼** ruft darin die belegten Kanäle 00 bis 39 auf, solange die Speicherliste links leer ist, sonst geht es durch die Liste. „Aus Gerät lesen“ sichert die Kanäle aller 20 Bänke in eine Datei, „Ins Gerät schreiben“ spielt sie zurück. Die Sonderbänke (FREE, AUTO, SKIP, PROG, PRIO) und die Namen der Bänke sind nicht dabei. Danach stehen die Kanäle in der Speicherliste links, „03-12“ heißt Bank 03, Kanal 12.

**Was das Gerät nicht meldet:** Lautstärke, Rauschsperre, IF-Shift, APF, AGC, NB, Abschwächer und die gewählte Bank lassen sich nur einstellen, nicht abfragen. Das Programm zeigt „–“, bis du den Wert dort zum ersten Mal setzt, danach den zuletzt gesetzten. Drehst du am Gerät, merkt das Programm das nicht. Menüs, Bandscope und eine stufenlose Bandbreite gibt es über CI-V nicht.

Das S-Meter ist nur ein Anhaltswert: Das Handbuch nennt keine Zuordnung zu S-Stufen, angenommen ist die Skala des IC-7300. Auch die Hz-Angabe beim IF-Shift ist angenommen.

## Mehrere Geräte gleichzeitig
Der Knopf mit dem kleinen Fenster und dem Plus, oben rechts über dem Zahnrad, zeigt die anderen gespeicherten Geräte. Ein Klick öffnet das gewählte Gerät in einem eigenen Fenster und verbindet es. Der Fenstertitel beginnt mit dem Gerätenamen.
- **Ein Gerät, ein Fenster:** Dasselbe Funkgerät lässt sich nicht in zwei Fenstern öffnen. Ist es schon offen, kommt das vorhandene Fenster nach vorn. Startet man das Programm ein zweites Mal, fragt es, welches freie Gerät es öffnen soll.
- **Getrennt je Fenster:** Verbindung, Bandspeicher, Ansichten und Sendepegel. Das weitere Fenster merkt sich diese Werte je Gerät. Den Sendepegel dort beim ersten Mal neu einmessen.
- **Gemeinsam:** Geräteliste, Rufzeichen, Cluster-Adresse, Sprache und KW-Hörplan. Eine Änderung an Rufzeichen oder Sprache übernimmt ein schon offenes anderes Fenster erst beim nächsten Start.
- **Ton:** „Ton am PC“ gilt je Fenster. Ist er in beiden eingeschaltet, hört man beide Geräte gemischt.
- **Senden:** Jedes Fenster sendet für sich, das Programm verhindert gleichzeitiges Senden nicht. **Esc** beendet nur das Senden im vorderen Fenster. Bei nahe beieinander stehenden Antennen auf den Empfänger des anderen Geräts achten.
- **Zwei Geräte an USB:** Beide melden sich in Windows als „USB Audio CODEC“. Digital und Spektrum nehmen den ersten Eingang; bitte prüfen, ob es das richtige Gerät ist. Über WLAN tritt das nicht auf.
- **Update:** Vorher die weiteren Fenster schließen, das Programm weist darauf hin. Nach Updates sucht nur das erste Fenster.

## Kopfbereich
Oben im Fenster zeigt das Programm laufend den Zustand des Geräts:
- **Frequenzanzeige:** VFO, MEM oder MT (Memory Tune), Kanal, Frequenz und Betriebsart. Darunter leuchtet links ein rotes **TX**, solange das Gerät sendet, egal ob mit dem Knopf TX, der PTT-Taste am Mikrofon, VOX oder digital. Das Programm fragt den Zustand laufend ab, die Anzeige folgt deshalb mit kurzer Verzögerung. Ohne Verbindung und während Lesen oder Schreiben einer Sicherung ist der Zustand unbekannt, dann bleibt sie aus.
- **S-Meter:** vier Ansichten (klassisch beleuchtet, dunkel mit Zahlenwert, Doppelskala S/PO, Kantenzeiger) und „Balken“. Ein **Doppelklick** schaltet weiter, die Wahl bleibt gespeichert. Beim Senden zeigt der Zeiger die Ausgangsleistung auf einer Watt-Skala unter der S-Skala, darunter stehen Leistung und SWR als Zahl. Die Skala reicht bis zur Höchstleistung von Gerät und Band; kleine Leistungen sind gespreizt, damit auch 1 W ablesbar ist. In der Ansicht „Balken“ zeigt der Balken PO die Leistung.
- **PO, SWR und ALC** als Balken.
- **NF-Spektrum mit Wasserfall** (0–3 kHz aus dem USB-Audio). Ein Klick schaltet es ein oder aus.
- **Audio-Scope** rechts daneben: Oszilloskop, NF-Kurve, NF-Pegel mit Spitzenwert oder Equalizer (LED-Balken). In AM und FM reichen Spektrum, Kurve und Equalizer bis 5 kHz, sonst bis 3 kHz. Ein **Doppelklick** schaltet weiter, die Wahl bleibt gespeichert. Im Oszilloskop stellt das **Mausrad** die Zeitbasis ein (von wenigen bis über 100 ms, je nach Breite der Anzeige); die Zeitspanne steht in der Beschriftung.
- **Empfängerleiste** darunter: AF GAIN, Rauschsperre (SQL), AGC, ATT, IPO/AMP, NAR, Bandbreite (BW), NOTCH, DNF, DNR und NB – in jedem Reiter erreichbar. DNR und NB (bei Icom NR und NB) zeigen ihre Stufe auf der Taste: Ein Klick links schaltet, der Pfeil rechts, ein Rechtsklick oder Alt+Pfeil ab öffnet den Regler. Schalter sind blau, wenn sie eingeschaltet sind; IPO/AMP zeigt die aktive Stufe; angeboten werden nur Stufen, die das Gerät auf dem Band kennt (IC-705 und IC-7110: P.AMP2 nicht auf 2 m und 70 cm, IC-705: ATT nur bis 50 MHz). **AGC** zeigt den Wert (z. B. „AGC MID“), ein Klick öffnet die Auswahl.
- **− und + an jedem Regler**, auch in den anderen Reitern: Ein Klick ändert die Anzeige um einen Schritt, z. B. 1 %, 1 W oder die nächste Bandbreite, die das Gerät kennt. Gedrückt halten läuft weiter. Grau sind sie, solange der Wert vom Gerät noch nicht bekannt ist.
- **Tasten neben der Frequenz:** oben **Stumm** (durchgestrichener Lautsprecher) und, bei Verbindung über WLAN, **Ton am PC** (Laptop mit Lautsprecher), unten **TX** und **VOX**. Beim IC-R8500 gibt es nur Stumm.
- **Senden** (nicht beim IC-R8500), TX und VOX neben der Frequenz, RF PWR und MIC GAIN am rechten Rand der Empfängerleiste:
  - **TX** schaltet das Gerät auf Senden, nochmal klicken oder **Esc** zurück auf Empfang. Solange gesendet wird, ist der Knopf rot. Betriebsart und Frequenz bleiben, der Ton kommt vom Mikrofon bzw. dem am Gerät eingestellten Modulationseingang. Gesendet wird nur mit eigenem Rufzeichen (fehlt es, fragt das Programm danach), nur in Amateurfunkbändern und höchstens 3 Minuten am Stück. Bei Split oder Relaisablage wird die wirkliche Sendefrequenz geprüft, wenn das Gerät sie meldet.
  - **VOX** (blau = ein): Das Gerät sendet von selbst, sobald es Ton hört, auch den eigenen Lautsprecher oder PC-Ton. Einschalten geht nur mit Rufzeichen und nur, wenn die Sendefrequenz in einem Amateurfunkband liegt. Danach prüft das Programm Band und Sendezeit nicht mehr. VOX bleibt am Gerät eingeschaltet, auch wenn das Programm endet. Beim TS-590S schaltet derselbe Befehl in CW das Break-in.
  - **RF PWR**: Sendeleistung in Watt, bis zur Höchstleistung von Gerät und Band.
  - **MIC GAIN**: Mikrofonverstärkung. Beide Regler lassen sich auch während des Sendens verstellen.
  - **COMP** (Icom) oder **PROC** (FT-991A, TS-590S): Sprachprozessor, hebt die mittlere Lautstärke der Stimme an. Die Taste steht nur in Betriebsarten da, in denen er wirkt: in SSB, beim TS-590S auch in FM und AM. Ein Klick links schaltet ein und aus, der Pfeil rechts öffnet den Regler für den Pegel. Beim IC-7110, IC-705 und IC-7300 den Pegel so wählen, dass das COMP-Instrument am Gerät beim Sprechen 10 bis 20 dB zeigt. Diese drei schalten ihn im Datenmodus ab: FT8 und die anderen digitalen Betriebsarten bleiben unverzerrt, er wirkt aber auch nicht bei **PTT** mit dem Mikrofon am PC. Dafür verdichtet das Programm selbst: Ist im Live-Reiter ein Mikrofon am PC gewählt, heißt die Taste **COMP PC** (ab Werk aus, nur wenn das Gerät in USB oder LSB steht). Der Pfeil zeigt dann zwei Zeilen, **Mikrofon am PC** und **Mikrofon am Gerät**, jede mit eigenem Schalter und Pegel. Es wirkt immer nur einer. Zuerst die Verstärkung des Mikrofons einstellen, dann COMP PC; Stufe 3 bis 5 ist ein guter Anfang, 10 klingt deutlich dichter. Beim Senden steht neben PTT zum Beispiel „COMP 5 im Programm“. Bei FT-991A, TS-590S und IC-910H bitte vor dem digitalen Senden ausschalten; ist er noch an, steht ein Hinweis im Protokoll.

**Frequenz und Betriebsart direkt in der Anzeige:**
- **Klick auf die Frequenz** öffnet ein Eingabefeld. Eingabe z. B. `7074` (kHz), `7,074` oder `145.500` (MHz), `145.500.00` (wie angezeigt), `14.230,5` (kHz) oder mit Einheit (`7074 kHz`). **Enter** stellt ein, **Esc** bricht ab.
- **Mausrad über einer Ziffer** stimmt in deren Schritt ab – über der letzten Ziffer 10 Hz, über den kHz-Stellen 1, 10 oder 100 kHz usw. Neben den Ziffern gilt 1 kHz.
- **Klick auf die Betriebsart** (rechts, mit ▾) öffnet die Auswahl. Angeboten wird nur, was das Gerät kann, mit den Namen vom Gerät:
  - FT-991A: LSB, USB, CW-U, CW-L, FM, FM-N, AM, AM-N, RTTY-LSB, RTTY-USB, DATA-LSB, DATA-USB, DATA-FM, C4FM.
  - IC-7110 und IC-705: LSB, USB, CW, CW-R, FM, FM-N, AM, WFM, DV, RTTY, RTTY-R, LSB-D, USB-D, FM-D, AM-D. WFM ist der UKW-Rundfunk (nur Empfang, 74,8 bis 108 MHz), DV ist D-STAR.
  - IC-7300: wie IC-7110, ohne WFM und DV.
  - TS-590S: LSB, USB, CW, CW-R, FM, FM-NAR, AM, FSK, FSK-R, LSB-DATA, USB-DATA, FM-DATA.
  - IC-910H: LSB, USB, CW, FM. IC-R8500: LSB, USB, CW, FM, FM-N, WFM, AM, AM-N.
  - Steht das Gerät in einer anderen Betriebsart, zeigt das Programm sie trotzdem an.
- **Darunter steht der gewählte Filter** mit seiner Bandbreite, soweit das Gerät sie nennt, z. B. „FIL2 10k“; beim FT-991A „WIDE“ oder „NAR“. Ein Klick darauf öffnet die Auswahl.
- **FM-N bei IC-7110, IC-705 und IC-7300** ist FM mit dem Filter FIL2 (10 kHz) oder FIL3 (7 kHz). Laut Handbuch sendet das Gerät dann auch mit schmalem Hub. FM stellt auf FIL1 (15 kHz) zurück. Wechselst du danach zu SSB oder CW, gilt dort wieder der Filter von vorher.
- **DV (D-STAR):** Gesendet wird mit dem Mikrofon am Gerät. Das Mikrofon am PC und die digitalen Betriebsarten senden in DV nicht.
- Steht das Gerät auf einem Speicherkanal, schaltet das Programm vorher in den VFO. Der Speicherkanal bleibt unverändert.
- Angenommen werden nur Frequenzen im Empfangsbereich des FT-991A (0,03–56 MHz, 118–164 MHz, 420–470 MHz).

Bei schmalem Fenster bleibt nur das S-Meter sichtbar. Die Farben folgen der Display-Farbe des Geräts (Menü 006 DISPLAY COLOR).

## Live-Betrieb
Im ersten Reiter bedienst du das Gerät während des Funkbetriebs vom PC aus.

**Frequenz und Betriebsart (oben rechts):**
- Frequenz eingeben (wie in der Kopfanzeige) und **Enter** oder **„Einstellen“**.
- **− / +** stimmt um die gewählte Schrittweite ab (10 Hz bis 100 kHz); im Eingabefeld gehen auch die **Pfeiltasten ↑ ↓**.
- Rechts daneben wählen zwei Auswahlfelder **Band** und **Betriebsart**. Die Frequenz bleibt beim Umschalten der Betriebsart exakt.
- **▾** blendet zusätzlich die Knopfreihen für alle Betriebsarten und Bänder ein, **▴** wieder aus.
- Ein Band (160 m bis 70 cm) springt – auf die dort zuletzt benutzte Frequenz und Betriebsart, beim ersten Mal auf einen üblichen Startwert (z. B. 40 m: 7,100 MHz LSB).
- Aktuelle Betriebsart und aktuelles Band sind blau hervorgehoben.

**Filter (Leiste oben und Karte „Filter“, beim IC-7110 und IC-705 „Empfang und Filter“):**
- **Bandbreite:** Regler **BW** in der Leiste oben. Das **Mausrad** stellt die nächste Stufe des Geräts ein, der Regler **ganz links** die Grundeinstellung der Betriebsart (FT-991A). Beliebige Werte nimmt das FT-991A nicht an, nur seine festen Stufen. Der Bereich, der gerade gilt, erscheint, wenn die Maus auf dem Regler steht.
- **SSB:** schmal (NAR an) 200 – 1800 Hz, breit 1800 – 3200 Hz.
- **CW, RTTY und DATA:** schmal 50 – 500 Hz, breit 500 – 3000 Hz.
- **NAR** (Leiste oben) schaltet zwischen schmalen und breiten Stufen um.
- **AM und FM** haben keine einstellbare Bandbreite, nur schmal (NAR, AM-N, FM-N) oder breit.
- **FIL1, FIL2, FIL3** (IC-7110, IC-705, IC-7300; Karte „Filter“): drei Tasten nebeneinander, der gewählte Filter ist blau. Auf jeder Taste steht die Bandbreite. In FM und DV ist sie fest: 15, 10 und 7 kHz. In SSB, CW, RTTY und AM meldet das Gerät nur die Breite des gewählten Filters; die der anderen erscheint, sobald sie einmal gewählt waren.
- **IF-Shift** (Karte „Filter“) verschiebt den Durchlassbereich um bis zu ±1200 Hz in 20-Hz-Schritten. Ein Klick auf den Wert rechts stellt ihn auf 0.
- Feiner beschneiden lässt sich der Ton mit den Menüpunkten **LCUT/HCUT** (je Betriebsart, 50-Hz-Schritte) im Reiter Menü-Einstellungen.

**Speicher (links):**
- Ein Klick auf einen Kanal ruft ihn am Gerät auf. Im Speicher des Geräts ändert sich dabei nichts.
- „▲ Kanal“ und „▼ Kanal“ wechseln zum Kanal darüber bzw. darunter, bei Icom und Kenwood in der angezeigten Liste.
- **Suchlauf:** „▶ Suchlauf“ ruft die Kanäle der angezeigten Auswahl der Reihe nach auf und hält, sobald die Rauschsperre öffnet. Dafür muss SQL zugedreht sein, bei SQL 0 hält er auf jedem Kanal. „Bei Signal“ legt fest, wie lange: „bis Signalende“ bleibt, solange der Kanal belegt ist, und 3 Sekunden danach; „3 s“, „15 s“ und „30 s“ gehen nach dieser Zeit weiter, auch wenn noch Signal da ist.
- „Weiter“ verlässt den gehaltenen Kanal sofort, „Überspringen“ lässt ihn ab jetzt aus. Ein Rechtsklick auf einen Kanal nimmt ihn aus dem Suchlauf oder wieder auf. Übersprungene Kanäle sind grau und tragen das Zeichen ⊘, ihre Zahl steht unter der Liste. Beides merkt sich das Programm je Gerät.
- Der Suchlauf endet mit „Stopp“, Esc, einem Klick auf einen Kanal, beim Drehen am Gerät und beim Senden. Hält er gerade, sendet TX auf diesem Kanal; wechselt er gerade, wird nur der Suchlauf beendet, und du drückst noch einmal.
- In der Mitte jeder Zeile steht, was im Kanal sonst noch gespeichert ist: die Ablage in MHz („−7,6“), bei Split die Sendefrequenz („TX 431,0500“), und bei FM der Ton: „T 88,5“ nur beim Senden, „TSQ 88,5“ auch als Tonsquelch, „DCS 023“ digital. Der FT-991A gibt nur die Art von Ton und Ablage heraus. Ist es eng, hat der Name Vorrang; alle Angaben zeigt der Mauszeiger auf der Zeile. Unter der Liste steht, wie viele Kanäle einen Ton haben. Stammt die Liste aus einer früheren Version, steht dort stattdessen, dass Ton und Ablage fehlen: Dann die Kanäle einmal neu lesen.
- Über dem Kanal-Verzeichnis lässt sich nach Band filtern. „KW“, „2 m“ und „70 cm“ schaltest du einzeln zu und weg, zum Beispiel 2 m und 70 cm zusammen; Liste, ▲▼ und Suchlauf gehen dann durch beide. „Alle“ hebt die Wahl auf. Das Programm merkt sie sich je Gerät. Kanäle außerhalb von KW, 2 m und 70 cm (z. B. 6 m, Flugfunk) stehen nur unter „Alle“.
- Die Liste stammt aus der geöffneten Sicherung oder aus „Aus Gerät lesen“ (Reiter Speicherkanäle). Beim Lesen wächst sie mit; aufrufen lassen sich die Kanäle erst danach. Beim IC-7110 und IC-705 liest „Schnell lesen“ nur die Gruppen, in denen schon einmal etwas stand, dazu die Anrufkanäle. Am Gerät gelöschte Kanäle verschwinden dabei, Kanäle in einer bisher leeren Gruppe findet nur das vollständige Lesen. Speichern, Zurückschreiben und Übertragen gehen erst nach vollständigem Lesen.
- Nach dem Programmstart zeigt die Liste die zuletzt gelesenen Kanäle des Geräts, darunter steht „Zuletzt gelesen am …“. Was seitdem am Gerät geändert wurde, fehlt darin, bis du neu liest. Die Reiter Speicherkanäle und Menü-Einstellungen bleiben bis dahin leer, ein alter Stand gelangt so nie ins Gerät.
- IC-705 und IC-7110: „02-05“ heißt Gruppe 02, Kanal 05. Die Anrufkanäle stehen als „144 C1“ bis „430 C2“ am Ende.
- Hervorgehoben ist der zuletzt hier aufgerufene Kanal. Icom und Kenwood melden nicht, wenn du am Gerät selbst einen anderen Kanal wählst.

**Funktionen (rechts, in Karten):** Hier steht nur, was nicht schon im Kopf oder in der Leiste oben ist. Beim FT-991A:
- **Filter:** IF-Shift (siehe oben); CONT, APF.
- **Senden:** MONI-Pegel; PROC, MIC-EQ, MONI.
- **FM, CW und Anzeige:** SPEED, PITCH; Ton-Modus, Tonfrequenz, Ablage, METER, Tuner, KEYER, BK-IN.
- Andere Geräte zeigen ihre eigenen Funktionen, zum Beispiel RF GAIN unter **Empfang** und FIL unter **Filter**. Beim IC-7110 und IC-705 ist beides eine Karte.

Bedienung:
- Regler stehen oben in jeder Spalte, darunter die Schalter als Knöpfe. Ein blauer Knopf ist eingeschaltet. Knöpfe mit Wert (z. B. „METER SWR“) öffnen beim Klick eine Auswahl.
- Pegel per Schieberegler oder Mausrad. Der Wert ändert sich am Gerät schon beim Ziehen.

**Averaging im Band-Scope (IC-7110, IC-705, IC-7300):** Der Knopf **„AVG“** neben VBW schaltet die Mittelung am Gerät um: OFF, 2, 3, 4 Durchläufe. OFF zeigt die meisten Einzelheiten, 4 die ruhigste Kurve. Das ist eine Menüeinstellung des Geräts; mit **„↺“** daneben lässt sie sich zurücksetzen (siehe „Geänderte Geräteeinstellungen zurücksetzen“ bei den Menü-Einstellungen).

**Referenzpegel im Band-Scope:** Mit **„Auto“** (ab Werk an) stellt das Programm REF am Gerät so nach, dass das Rauschen gerade sichtbar ist. Auch das Scope auf dem Display des Geräts ändert sich dadurch, Empfang und Ton nicht. Ausschalten bringt den vorher eingestellten Wert zurück. **−** und **+** stellen von Hand ein und schalten die Automatik aus.

**Ton am PC und PTT (IC-7110 und IC-705 über WLAN):** Links unter „Empfang und Filter“ steht der Empfang, rechts daneben das Senden. Reicht die Höhe des Fensters nicht, wird zuerst das Band-Scope etwas niedriger, danach lassen sich die Karten rollen.
- **Empfang (RX):** Ausgabegerät und Lautstärke am PC. Ein und aus geht der Ton mit der Taste **„Ton am PC“** im Kopf. AF am Gerät bleibt davon unberührt.
- **Senden (TX):** Zuerst das Mikrofon wählen. Es läuft nur, solange dieser Reiter zu sehen und das Gerät verbunden ist. Die Verstärkung so einstellen, dass der Pegel beim Sprechen etwa den Strich im Balken erreicht und die ALC gerade nicht anzeigt. In SSB entsteht ohne ausreichend lauten Ton keine Sendeleistung; ist das Mikrofon zu leise, nennt das Programm den passenden Wert.
- **PTT:** Ein Klick startet das Senden, der nächste beendet es. Oder den Mauszeiger auf PTT stellen und die **Leertaste** halten; loslassen oder den Zeiger wegbewegen beendet. Steht der Zeiger woanders, schreibt die Leertaste wie gewohnt. Das Gerät schaltet in den Datenmodus derselben Betriebsart (USB wird USB-D, FM wird FM-D), nach dem Senden zurück. Das geht in SSB und FM. DATA MOD muss am Gerät auf Wi-Fi bzw. WLAN stehen (Knopf im Reiter Digital). Der Ton kommt rund 0,3 Sekunden verzögert an.
- **Relais (nur in FM):** **„Rufton 1750 Hz“** sendet den Ton 1,5 Sekunden lang und geht von selbst zurück auf Empfang, auch ohne gewähltes Mikrofon. Läuft PTT schon, geht der Ton so lange statt des Mikrofons hinaus. **„CTCSS“** schaltet den Ton beim Senden am Gerät ein (blau) und aus, daneben steht seine Frequenz. Eine andere Frequenz zu wählen schaltet ihn nicht ein. „vom Kanal“ heißt: Der Speicherkanal hat den Ton mitgebracht. Was man hier ändert, gilt nur im Moment, der Kanal bleibt gespeichert, wie er ist. War TSQL oder DTCS eingestellt, kommt es beim nächsten Klick auf „CTCSS“ zurück.
- **DTMF (nur in FM):** Ganz rechts steht die Tastatur für Relaisbefehle und Echolink. Die Tasten oder die PC-Tastatur füllen das Feld, **„Senden“** schaltet auf Senden, wartet eine halbe Sekunde, gibt die Folge aus und geht zurück auf Empfang. Ein Mikrofon ist dafür nicht nötig. **„Stopp“** oder Esc bricht ab. Läuft PTT schon, geht jede Taste sofort hinaus, das Mikrofon ist so lange stumm. Hinter **▾** stehen gespeicherte Folgen: **„Eingabe speichern …“** legt eine an, ein Klick darauf füllt das Feld, gesendet wird erst mit „Senden“. Erkennt ein Relais die Töne schlecht, dort **„Töne langsamer (200 ms)“** einschalten. Ist das Fenster zu schmal für drei Karten, steht in der Zeile „Relais“ der Knopf **„DTMF“**; er öffnet die Tastatur in einem kleinen Fenster, das sich verschieben lässt.
- Gesendet wird nur mit Rufzeichen, nur in Amateurfunkbändern und höchstens 3 Minuten. **Esc**, ein anderes Fenster oder ein anderer Reiter beenden das Senden sofort. Der Lautsprecher am PC ist beim Senden stumm.
- Der Knopf **TX** im Kopf sendet weiter mit dem Mikrofon am Gerät.

**Relaiskennung (nur in FM):** Viele Relais geben ihr Rufzeichen ab und zu in CW durch. Auf 2 m, 70 cm, 23 cm sowie im oberen Teil von 10 m und 6 m liest das Programm diese Kennung von selbst mit und zeigt sie bei der Frequenz. Dafür muss der Ton des Geräts am PC ankommen (USB oder WLAN), der Reiter Digital muss nicht offen sein.
- **Grüner Punkt:** Die Kennung wurde gehört. Dahinter stehen Standort, Uhrzeit und wie oft. Die Anzeige erscheint etwa 10 bis 15 Sekunden nach der Durchgabe.
- **Grauer Kreis:** Das Relais steht für diese Frequenz in der Liste, seine Kennung wurde aber noch nicht gehört. Auf vielen Frequenzen arbeiten mehrere Relais, es kann also auch ein anderes sein.
- **Orange mit Fragezeichen:** Undeutlich gehört. Das Programm wartet auf die nächste Durchgabe.
- Den Standort liefert die Relaisliste von 12db.de. Dorthin geht nur die Frequenz. Entfernung und Richtung rechnet das Programm selbst aus deinem Locator; nicht jedes Relais hat dort eine Position. Ohne Internet erscheint nur das Rufzeichen.
- **Aufnahmen nach Rufton (ab Werk aus):** Auf die Relaiskennung klicken und **„Nach Rufton 1750 Hz Ton aufnehmen“** einschalten; das Programm merkt sich das. Nach „Rufton 1750 Hz“ speichert es dann den Empfangston 45 Sekunden lang als WAV, mit einer Textdatei daneben (Frequenz, Filter, erkannte Kennung). Die letzten 10 bleiben, ältere löscht es. **„Aufnahmen nach Rufton zeigen …“** öffnet den Ordner. Nichts davon verlässt den PC. Ausschalten löscht nichts. Die Relaiskennung selbst wird auch ohne Aufnahme erkannt; ist sie ausgeschaltet, wird auch nicht aufgenommen.
- Sonst bleibt der Ton nur wenige Sekunden im Arbeitsspeicher, wird beim Frequenzwechsel verworfen und nicht gespeichert. Gemerkt werden nur Frequenz, Rufzeichen und Standort eines gehörten Relais.
- Erkannt werden deutsche Relaisrufzeichen (DB0…, DM0… usw.). Ein Klick auf die Anzeige schaltet die Erkennung aus und wieder ein.

Der Live-Betrieb startet nach dem Programmstart von selbst, sobald die Verbindung steht. Die Taste **„Live“** oben rechts zeigt in jedem Reiter den Zustand und schaltet um: Grün **„⏸ Live“** heißt verbunden, ein Klick pausiert und gibt den COM-Port frei, z. B. für WSJT-X. Blau **„▶ Live“** heißt aus, ein Klick verbindet wieder. Orange **„Keine Antwort“** heißt: Der Live-Betrieb läuft, aber das Gerät meldet sich nicht (aus, Kabel oder WLAN getrennt). In der Simulation steht „⏸ Simulation“ darauf. Mit der Maus auf der Taste erscheint der genaue Grund. Der Schalter ⏻ darunter zeigt bei laufendem Live-Betrieb, ob das Gerät ein- oder ausgeschaltet ist, und schaltet es um. Ohne Live-Betrieb steht dort nur das Symbol in Grau, weil der Zustand dann nicht bekannt ist. Beim Lesen und Schreiben einer Sicherung pausiert Live automatisch.

## DX-Cluster
Der Reiter zeigt DX-Meldungen eines Clusters (Telnet).

**Einrichten:**
1. **Cluster** als `host:port` eintragen, z. B. `dxc.ve7cc.net:23`.
2. **Eigenes Rufzeichen** eintragen – damit meldet sich das Programm an.
3. **„Verbinden“** drücken.

Beides wird sofort gespeichert. Das Programm belegt nichts vor. Das Rufzeichen ist dasselbe wie unter „Eigene Station“ (Zahnrad oben rechts).

**Meldungen:**
- Neueste stehen oben.
- Filter nach Band, Betriebsart (CW, SSB, FT8, FT4, RTTY, PSK, Digital, FM) und Rufzeichen; „nur letzte 30 min“ blendet ältere aus. Blenden die Filter alles aus, steht das über der Liste, mit **„Filter zurücksetzen“**.
- Rechts die **Cluster-Konsole** für eigene Befehle, z. B. `sh/dx/50` für die letzten 50 Meldungen.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

**Klick auf eine Meldung** stellt den FT-991A ein (Live-Betrieb muss laufen):
- FT8/FT4 auf die übliche Dial-Frequenz in DATA-USB.
- PSK 1 kHz tiefer, RTTY in RTTY-LSB, CW in CW-U.
- SSB unter 10 MHz in LSB, sonst USB.
- Steht das Gerät im Speicherbetrieb, wechselt das Programm vorher in den VFO. Es wird kein Speicherkanal überschrieben.
- Danach liest das Programm Frequenz und Betriebsart zurück und meldet im Protokoll „✓ Gerät bestätigt“ oder eine Abweichung.

## Digital
Der Reiter dekodiert digitale Betriebsarten aus dem Empfangston des FT-991A. CW, RTTY, SSTV, PSK31, MFSK, Olivia, FT8, FT4, JS8 und WSPR lassen sich auch senden (siehe „Senden“ weiter unten).

**Betriebsart und Frequenz:**
- Oben links die Umschaltleiste **Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, JS8, PSK31, MFSK, Olivia**, bei FT8 daneben der Knopf **„DXpedition“**, bei JS8 die Geschwindigkeit, rechts die Bandauswahl sowie die Haken **„Decoder mitschalten“** und **„Filter automatisch“**. Die Zeile bleibt immer sichtbar; in einem schmalen Fenster bricht sie um.
- Darunter links die Tabelle mit üblichen Frequenzen für die gewählte Betriebsart, wahlweise für ein Band, rechts Spektrum und Wasserfall. Die Ergebnisse stehen darunter: links alle Meldungen, rechts der eigene Funkverkehr (nur CW, RTTY, PSK31, MFSK, Olivia, FT8, FT4 und JS8; bei SSTV steht dort das Sendebild, sonst volle Breite). Bei WSPR stehen die Ergebnisse in einem breiten Fenster oben zwischen Tabelle und Spektrum. Bei FT8, FT4 und JS8 stehen in einem großen Fenster die Bedienzeilen oben und die Meldungen rechts über die ganze Höhe; in der Mitte sind das Spektrum und darunter der eigene Funkverkehr, links unter der Tabelle die Kacheln oder die Schritte des Kontakts. In der geteilten Anordnung lässt sich die Trennlinie mit der Maus verschieben. In einem niedrigen Fenster wird die Tabelle kleiner und rollt in sich.
- **„Einstellen“** setzt Frequenz und Betriebsart am Gerät. Mit „Decoder mitschalten“ wechselt auch der Decoder.
- **„Filter automatisch“** stellt die Filterbandbreite am Gerät passend ein: FT8, FT4, JS8 und Automatik 3000 Hz, WSPR, PSK31, MFSK, Olivia, RTTY, Wetterfax und SSTV 2400 Hz, CW 500 Hz (bzw. die nächste Stufe des Geräts). Das geschieht einmal beim Wählen der Betriebsart und bei „Einstellen“; ein verschobener Durchlass (SHIFT, Icom Twin PBT) kommt dabei in die Mitte. Danach regelt das Programm nicht nach, du kannst also von Hand enger stellen.
  - Passt die Betriebsart am Gerät nicht, z. B. Decoder CW bei DATA-USB, bleibt der Filter, bis das Gerät umgeschaltet wird.
  - Die vorherige Bandbreite steht kurz in der Meldungszeile und im Protokoll. Das Programm merkt sie sich je Betriebsart und Filterwahl (FIL). **Haken entfernen** stellt sie wieder ein, für andere Betriebsarten, sobald das Gerät dorthin wechselt. Beim Verlassen des Reiters bleibt der Filter, weil der Empfang weiterläuft.
  - IC-R8500: Dafür gibt es keinen Befehl, bitte am Gerät wählen.

**Empfang:**
- Der Empfang startet von selbst, sobald der Reiter zum ersten Mal geöffnet wird, und läuft danach auch in anderen Reitern weiter. Reißt der Ton ab, versucht das Programm es von selbst weiter und nennt in der Statuszeile, was fehlt. Bisherige Ergebnisse bleiben stehen.
- **Audio (Feld mit dem Lautsprecher):** Ein Feld wählt den Ton vom und zum Gerät gemeinsam: „Icom WLAN Audio“ oder „USB Audio CODEC“. Fährt man mit der Maus darüber, stehen dort beide Windows-Geräte. **„Getrennt wählen …“** zeigt zwei Felder, RX für den Empfang und TX für das Senden; zurück geht es mit „Gemeinsam: …“ in der RX-Liste. Gehören Ein- und Ausgang nicht sicher zusammen, etwa bei einer eigenen Soundkarte oder zwei Funkgeräten am USB, erscheinen die zwei Felder von selbst.
- **Audioeingang:** Bei WLAN und beim „USB Audio CODEC“ des Geräts wählt ihn das Programm selbst, sonst bitte einmal auswählen; die Wahl bleibt gespeichert. Andere Programme können denselben Eingang gleichzeitig benutzen, solange keines ihn in Windows exklusiv belegt.
- In der Empfängerleiste oben lassen sich AF GAIN und Rauschsperre (SQL) einstellen, „Stumm“ neben der Frequenz schaltet den Lautsprecher ab.

**Anzeige:**
- **Spektrum und Wasserfall** des Empfangstons: grüne Linie, darunter der Wasserfall von Dunkelblau (kein Signal) über Blau, Hellblau und Gelb bis Rot (stark), mit denselben Farben wie im Kopf und im Band-Scope. Ein **Klick ins Spektrum** übernimmt die angeklickte Tonfrequenz für den Decoder (CW-Ton, RTTY-Mitte, PSK31-Ton, in der Automatik als Suchhilfe). Die gelbe Linie zeigt die Stelle. Oben rechts im Spektrum steht das **Tempo**: „langsam“ (20 Sekunden im Wasserfall, ruhige Kurve), „mittel“ (10 Sekunden, voreingestellt) oder „schnell“ (rund 6 Sekunden, ohne Mittelung). Es bleibt gespeichert und ändert nichts an den Decodern.
- **Automatik:** Das Programm erkennt CW, RTTY, Wetterfax, SSTV und WSPR selbst. „Erkennung neu starten“ beginnt von vorn, z. B. nach einem Frequenzwechsel. Bei WSPR, FT8, FT4 und JS8 gibt es den Knopf nicht, dort beginnt die Auswertung in jedem Takt neu.
- **RTTY:** Die Lage von Mark und Space richtet sich nach dem Seitenband am Gerät (LSB oder USB) und nach der Art des Signals: Amateurfunk (170 Hz) oder DWD (450 Hz). In der Automatik erkennt das Programm sie am Signal. Für Conteste gibt es neben den Betriebsarten den Knopf **„Contest“**, siehe „RTTY-Contest“ weiter unten.
- **PSK31:** Signal im Spektrum anklicken. Der Decoder führt die Frequenz um bis zu ±80 Hz nach.
- **MFSK und Olivia:** die Mitte des Signals anklicken, zwei Linien zeigen seine Breite; bis etwa 45 Hz (MFSK) bzw. 70 Hz (Olivia) daneben ist in Ordnung. Das Feld **„Variante“** muss zur Gegenstation passen und gilt für Empfang und Senden: bei MFSK 16, 32 oder 64, bei Olivia Zahl der Töne / Bandbreite (üblich 8/250). Wegen des Fehlerschutzes erscheint der Text einige Sekunden später. Das Gerät muss im oberen Seitenband stehen. Bilder innerhalb von MFSK liest das Programm nicht.
- **FT8:** Der Decoder wertet alle 15 Sekunden den ganzen Bereich 200–3000 Hz aus, kein Anklicken nötig. Die Meldungen stehen im Unterreiter **Meldungen** als Tabelle: Uhrzeit (UTC), Signal-Rausch-Abstand in dB (bezogen auf 2500 Hz wie bei WSJT-X), Zeitversatz DT in Sekunden, Tonfrequenz, Text und – mit eigenem Locator – Entfernung und Richtung zum Locator in der Meldung. In breiten Listen steht dazwischen das Land des Absenders, bestimmt aus dem Rufzeichen. CQ-Rufe sind grün. Geht die PC-Uhr mehr als eine halbe Sekunde falsch (Abfrage eines Zeitservers), erscheint über den Ergebnissen ein roter Hinweis mit dem Knopf **„Zeit korrigieren“**. Er stellt die Zeit nur für das Programm, die Windows-Uhr bleibt unverändert.
- **FT4:** wie FT8, aber im 7,5-Sekunden-Takt (Contest-Betriebsart).
- **SSTV:** Das Programm erkennt das Verfahren (Martin, Scottie, Robot, PD) selbst, am Kopf am Anfang jedes Bildes. Über dem Bild stehen dann Verfahren und Uhrzeit. Ist ein Bild schon unterwegs, fehlt der Kopf: Dann über dem Bild unter **„Verfahren (Empfang)“** das Verfahren wählen. Das Programm steigt nach einigen Zeilen ein, das Bild beginnt dabei oben mit der ersten empfangenen Zeile. Bilder mit erkanntem Kopf haben weiter Vorrang und kommen im richtigen Verfahren, auch wenn die Wahl stehen bleibt. Nach einem Wechsel der Betriebsart und beim Programmstart steht die Wahl wieder auf „Automatisch“.
- **JS8:** freie Texte mit der Empfindlichkeit von FT8, siehe „JS8“ weiter unten.
- Es erscheinen nur die passenden Unterreiter: **Text** für CW, RTTY, PSK31, MFSK und Olivia, **Bild** für Wetterfax und SSTV, **WSPR** für WSPR, **Meldungen** für FT8 und FT4; bei Automatik alle. Ist FT8 oder FT4 fest gewählt, entfällt der Unterreiter, die Anzahl der Meldungen steht dann im Tabellenkopf.
- Unterreiter **WSPR**: jede empfangene Bake als Zeile mit Uhrzeit (UTC), Rufzeichen, Locator, Leistung in Watt und dBm, Tonfrequenz, Drift (Frequenzänderung in Hz vom Anfang bis zum Ende der Sendung) und Sync-Güte. Ist unter „Mein Locator“ (Reiter KW-Hörplan oder Baken) der eigene Locator eingetragen, stehen auch Entfernung und Richtung dabei. Die neueste Meldung steht oben.
- **WSPR, „Rapporte: Wer hat mich gehört?“:** Ist WSPR fest gewählt, stehen darunter die Stationen, die das eigene Signal in den letzten 24 Stunden gemeldet haben: Zeit der Sendung (UTC), Rufzeichen, Land, Ortszeit, Locator, Entfernung und Richtung vom gesendeten Locator aus, SNR beim Empfänger, Drift, Frequenz und gesendete Leistung in Watt und dBm. In schmalen Fenstern entfallen einige Spalten, SNR und Drift bleiben.
  - **Land** folgt aus dem Rufzeichen. Kennungen ohne gültiges Rufzeichen und unbekannte Präfixe bleiben leer („–“). **Ortszeit** ist die Uhrzeit bei der Station zum Zeitpunkt der Sendung, mit Sommerzeit; (+1) heißt am nächsten Tag. In Ländern mit mehreren Zeitzonen entscheidet der Locator, nahe einer Zonengrenze steht „ca.“ davor. Passen Rufzeichen und Locator nicht zusammen, bleibt die Ortszeit leer.
  - **Drift** ist die Frequenzänderung in Hz vom Anfang bis zum Ende einer Sendung (knapp 2 Minuten), + steigend, - fallend. Mehr als ±1 kommt meist vom Sender. Die Empfänger melden ganze Zahlen; 0 heißt meist weniger als 1 Hz, kann aber auch „nicht gemessen“ bedeuten.
  - Die Zeile über der Liste nennt die **Drift des eigenen Signals**: den Median aller Rapporte, umgerechnet auch in Hz je Minute, und wie viele Rapporte überhaupt eine Drift melden.
  - **Filter:** In der Zeile über der Liste und in der Großansicht wählst du **Zeitraum** (5, 15, 30 Minuten, 1, 3, 6, 12, 24 Stunden) und **Band**. Beides gilt für Liste, Zusammenfassung und Karten zugleich und bleibt gemerkt. Der Zeitraum zählt ab dem Ende der Sendung. Die Empfänger melden erst einige Minuten später, deshalb sind 5 und 15 Minuten oft leer; dann steht dort, wann die letzte gehörte Sendung war, und ein Klick zeigt wieder alle Rapporte. Zur Wahl stehen die Bänder, auf denen Rapporte vorliegen.
  - Die **Weltkarte** rechts neben der Liste zeigt je Station eine Linie auf dem kürzesten Weg, gefärbt nach dem besten SNR. Der dunkle Teil liegt in der Nacht. Der Mauszeiger auf einer Station nennt Rufzeichen, Land, Entfernung, Richtung und SNR, ein Klick wählt sie auch in der Liste (liegen mehrere übereinander, wählt jeder weitere Klick die nächste). **Mausrad** vergrößert, **Ziehen** verschiebt.
  - **„Karte vergrößern“** oder ein Doppelklick auf die Karte öffnet ein eigenes Fenster mit Rufzeichen an den Stationen; es läuft mit der Liste mit und merkt sich Lage und Größe. Ist neben der Liste kein Platz, steht dort nur der Knopf **„Karte“**. Stationen ohne Locator fehlen auf der Karte.
  - Abgefragt wird beim ersten Öffnen, etwa 2, 5 und 10 Minuten nach jeder eigenen WSPR-Sendung und mit **„Aktualisieren“**. Ist die Liste leer, steht der Grund dort.
  - Die Daten kommen von **wspr.live**, einem freiwillig betriebenen Dienst mit den Meldungen von wsprnet.org, ohne Gewähr. Übertragen wird nur das eigene Rufzeichen; eigene Empfangsmeldungen lädt das Programm nicht hoch.
- **Wetterfax und SSTV vergrößern und drehen:** **„Vergrößern“** über dem Bild oder ein Doppelklick darauf öffnet ein eigenes Fenster, das sich z. B. auf einen zweiten Bildschirm legen lässt. Neue Zeilen erscheinen dort während des Empfangs. **Mausrad** ändert die Größe, **Ziehen** verschiebt den Ausschnitt, **Doppelklick** wechselt zwischen Originalgröße und eingepasst. Ist die neueste Zeile zu sehen, läuft der Ausschnitt mit.
- **↺ und ↻** drehen die Ansicht um je 90°, im Reiter und im Fenster gemeinsam. Die Drehung bleibt für die nächsten Bilder erhalten. **„Bild speichern …“** speichert das Bild zusätzlich an einem Ort nach Wahl als PNG, so gedreht, wie es angezeigt wird. Den Knopf gibt es nur bei Wetterfax und SSTV, in der Automatik, sobald ein Bild da ist.
- **Empfangene Bilder werden von selbst gespeichert**, ohne Klick und ohne Einstellung, im Ordner **Bilder\TRX-Manager**. **„Ordner öffnen“** über dem Bild oder im Bildfenster zeigt ihn. Der Dateiname nennt Beginn (UTC), Betriebsart und Frequenz, z. B. `2026-12-31_15-11-03_UTC_SSTV-Martin-M1_14230kHz.png`.
  - Gespeichert wird, sobald ein SSTV-Bild vollständig ist oder 5 Sekunden lang keine neue Zeile kommt, außerdem beim Wechsel von Betriebsart oder Frequenz, vor dem nächsten Bild und beim Schließen des Programms. Ein laufendes Wetterfax wird zusätzlich alle 2 Minuten gesichert.
  - Fehlstarts, Rauschen und sehr kurze Anfänge (unter etwa 20 Zeilen Wetterfax bzw. 12 Synchronimpulsen bei SSTV) werden nicht gespeichert. Selbst gesendete Bilder gehören nicht dazu.
  - Wird das angezeigte Bild gedreht, dreht sich auch seine Datei. Hat man sie inzwischen selbst bearbeitet oder gelöscht, bleibt es dabei. Vorhandene Dateien werden nie überschrieben.
  - Geht das Speichern nicht, etwa weil der Datenträger voll ist, steht der Grund in der Statuszeile und im Protokoll. Solange das Bild angezeigt wird, versucht es das Programm alle 30 Sekunden wieder.

**Senden (CW, RTTY, SSTV, PSK31, MFSK, Olivia, FT8, FT4, JS8, WSPR):**
- Die Sendeelemente sind immer sichtbar. In einem breiten Fenster steht alles in einer Zeile, sonst in zwei; bei CW, RTTY, PSK31, MFSK, Olivia und JS8 geht das breite Textfeld vor. In Automatik und Wetterfax sind sie gesperrt. Gesendet wird nur mit einem gültigen eigenen Rufzeichen (Zahnrad oben rechts, „Eigene Station“; fehlt es, fragt das Programm danach), und nur nach einem Klick auf **„Senden“** (oder Enter im Textfeld). Jeder Klick ist genau ein Durchgang. Ausnahme ist ein Kontakt in FT8/FT4: Dort folgen die weiteren Meldungen von selbst, begrenzt auf drei Versuche je Meldung (siehe „Rufe beantworten“). Bei WSPR gilt ein Klick für fünf Sendungen, bei JS8 für alle Teile der Meldung. Solange gesendet, auf den Takt gewartet oder ein Kontakt weitergeführt wird, steht auf derselben Schaltfläche **„Stopp (Esc)“**. Ein Klick darauf oder **Esc** bricht sofort ab, Esc auch aus anderen Reitern. In der ersten Sekunde nach dem Ende löst ein Klick nichts aus, damit ein spätes „Stopp“ nicht neu sendet.
- **Vorbereitung am Gerät:** Der Sendeton kommt vom PC. Am Icom muss der Modulationseingang für den Datenmodus (DATA MOD) auf USB bzw. bei Betrieb über WLAN auf WLAN stehen, am FT-991A Menü 070 DATA IN SELECT auf REAR und 072 DATA PORT SELECT auf USB. Split und Sende-Clarifier ausschalten. Unbedingt auch die **Sendezeitbegrenzung des Geräts** (Time-Out Timer, FT-991A: Menü 036 TX TOT) einschalten: Stürzt der PC ab oder reißt die Verbindung, kann nur das Gerät selbst das Senden beenden.
- **Ablage und Split:** Oben über der Frequenz steht dann klein DUP−, DUP+ oder SPLIT mit der Sendefrequenz. Während des Sendens steht die Sendefrequenz groß. Mit eingeschalteter Ablage (DUP−, DUP+) oder Split sendet das Gerät nicht auf der angezeigten Frequenz. Digital sendet das Programm dann nicht, eine rote Warnung nennt die Sendefrequenz. Am Icom steht daneben ein Knopf, z. B. „DUP− ausschalten“. Beim Einstellen einer Frequenz aus den Listen schaltet das Programm am Icom eine noch eingeschaltete Ablage aus, z. B. vom Speicherkanal davor; in FM bleibt sie für den Relaisbetrieb. Beim Knopf TX und beim Einschalten von VOX muss die wirkliche Sendefrequenz in einem Amateurfunkband liegen; Relaisbetrieb mit Ablage geht damit wie gewohnt.
- **Verstellen beim Senden:** „Pegel“, RF PWR und MIC GAIN lassen sich auch während einer Sendung verstellen, außer beim Einmessen. In WSPR nennt die laufende Sendung noch die alte Leistung, erst die nächste die neue.
- **DATA MOD prüfen (IC-7110, IC-705):** Neben der Meldungszeile bzw. hinter den Einstellungen steht, welchen Eingang das Gerät im Datenmodus benutzt und mit welchem Pegel, z. B. „DATA MOD Wi-Fi · 50 %“. Ab Werk ist USB eingestellt. Passt der Eingang nicht zur Tonausgabe, erscheint dort ein Knopf, der ihn umstellt; der neue Wert wird vom Gerät zurückgelesen. Am Gerät: MENU » SET > Connectors > MOD Input > DATA MOD.
- **Kommt Leistung heraus?** PO im Kopf und die rote Leiste zeigen beim Senden die gemessene Leistung. Bleibt sie etwa 3 Sekunden bei 0 W, erscheint eine Warnung mit den üblichen Ursachen. Sehr kleine Leistungen zeigt das Messinstrument des Geräts nur grob an.
- **Frequenz:** Liegt das Gerät bei WSPR, FT8, FT4 oder JS8 neben den üblichen Bereichen, erscheint ein Hinweis. Ein zweiter Klick auf „Senden“ sendet trotzdem dort.
- **Tonausgabe (Feld mit dem Lautsprecher, bei getrennter Wahl „TX“):** das Wiedergabegerät des Funkgeräts, meist „USB Audio CODEC“, oder „Icom WLAN Audio“. Windows darf dieses Gerät nicht als Standardgerät benutzen, sonst gehen Systemtöne auf Sendung. Für WLAN muss das Rufzeichen schon beim Verbinden eingetragen sein.
- **Pegel einmessen:** Sendeleistung einstellen, am besten eine Kunstantenne anschließen und neben dem Pegel auf **„Einmessen“** klicken. Das Gerät sendet dann höchstens 10 Sekunden einen langsam lauter werdenden Ton; Regler, Leistung und ALC laufen dabei sichtbar mit. Sobald die ALC eingreift, hört er auf, und das Programm übernimmt den Pegel, bei dem sie noch nicht ausschlug. Am Gerät verstellt es nichts, Stopp oder Esc bricht ab und lässt den Pegel, wie er war. Ebenso bricht das Programm selbst ab, wenn das **SWR über 3** steigt, und nennt den gemessenen Wert in einer Warnung; ein einzelner Ausreißer zählt nicht. Meldet das Gerät kein SWR, steht das bei „Pegel eingemessen“ dabei. Bei normalen Sendungen überwacht das Programm das SWR nicht (Ausnahme: WSPR-Serie und mehrteilige JS8-Meldungen). Nach einem Wechsel von Band oder Sendeleistung weist das Programm darauf hin, neu einzumessen. Während echter Sendungen regelt es den Pegel nicht nach. Eine Messung gilt für CW, RTTY, SSTV, PSK31, MFSK, Olivia, FT8, FT4, JS8 und WSPR. PSK31 und Olivia haben einen eigenen, etwas kleineren Pegel, weil die ALC dort das Signal verzerren würde.
- **Pegel von Hand:** Mit **„Pegelton 10 s“** einen Dauerton senden und den Pegel zwischen den Versuchen so einstellen, dass die ALC gerade nicht ausschlägt. Steht die ALC beim Senden anhaltend über 50 % (bei PSK31 über 10 %), erscheint in der roten Leiste „ALC hoch: Pegel senken“. Den Pegel ändert das Programm nicht selbst.
- **Sendetext:** In CW, RTTY, PSK31, MFSK, Olivia und JS8 freier Text (MFSK und Olivia höchstens 120 s am Stück), in FT8/FT4 eine übliche Meldung oder höchstens 13 Zeichen. Das leere Feld zeigt ein Beispiel, **„Vorlage“** rechts im Feld setzt einen CQ-Ruf ein. Bei **WSPR** ist der Text festgelegt (Rufzeichen, Locator, Leistung in dBm); das Programm setzt ihn selbst ein. Die dBm-Zahl folgt der am Gerät eingestellten Sendeleistung, gerundet auf die bei WSPR erlaubten Stufen; nach dem Klick auf „Senden“ steht der Text dieser Sendung fest. Wer mit Endstufe arbeitet, trägt die Zahl selbst ein, sie bleibt dann stehen („Vorlage“ schaltet zurück). Beim IC-705 (Leistung je nach Stromversorgung) und beim IC-7300 auf 70 MHz ist die Leistung nicht sicher bekannt, dort bitte selbst ergänzen (23 = 0,2 W, 37 = 5 W). Der Locator kommt aus „Eigene Station“. Selbst Geschriebenes bleibt stehen.
- **Eigener Text (CW, RTTY, PSK31, MFSK, Olivia):** Neben „Anruf“, „Rapport“, „73“ und „CQ“ steht **„Text“**. Beim ersten Klick gibst du deinen Text ein, er bleibt gespeichert und gilt für alle diese Betriebsarten. Danach setzt ihn jeder Klick auf „Text“ in das Sendefeld, gesendet wird erst mit „Senden“. **„✎“** daneben ändert ihn. Enthält er Zeichen, die die gewählte Betriebsart nicht senden kann, steht das schon bei der Eingabe unter dem Feld.
- **Zwei Ansichten für FT8/FT4:** Über der Liste schalten **„Kontakt“** und **„CQ-Kacheln“** um. Die Wahl bleibt gespeichert.
  - **Kontakt:** alle Meldungen, daneben die Gegenstation mit allen Schritten und den fertigen Sendetexten und der Verlauf wie ein Gespräch: Empfangenes links, eigene Sendungen rechts, die neueste unten. Oben rechts steht bei Empfangenem der Signal-Rausch-Abstand in dB, bei eigenen Sendungen nach ihrem Ende die höchste gemessene Leistung in Watt und dahinter in dBm. „einst.“ davor heißt: Es gab keinen Messwert, das ist die am Gerät eingestellte Leistung. In der Kachelansicht steht die Leistung rechts in der Zeile.
  - **CQ-Kacheln:** Stationen, die gerade CQ rufen, stehen als Kacheln neben der Liste, mit Signalstärke, Locator, Entfernung und Richtung. Vor dem Rufzeichen steht die Flagge des Landes, sofern es sich aus dem Rufzeichen sicher bestimmen lässt. Ein Klick auf eine Kachel bereitet die Antwort vor, genau wie ein Klick in der Liste. Ein **Doppelklick** auf eine Kachel ruft die Station sofort an, als hättest du danach „Senden“ gedrückt. Erscheint beim Klick eine Warnung, etwa weil die Station schon im Logbuch steht, wird erst mit „Senden“ gesendet. Rufen mehr Stationen, als Kacheln Platz haben, wechseln sie am Taktende durch: Wer schon mit jemand anderem arbeitet (grau), macht sofort Platz, die übrigen nach einer Minute. Neu gehörte Stationen kommen zuerst dran und sind mit „neu“ gekennzeichnet. Die Kachel unter dem Mauszeiger und die eigene Gegenstation bleiben stehen. Das **Mausrad** oder ein Klick auf **„+… weitere“** blättert durch alle Rufer; 30 Sekunden, nachdem die Maus die Kacheln verlassen hat, erscheint wieder die erste Seite. Nach etwa sechs Takten ohne neuen CQ-Ruf verschwindet eine Station. Je nach Breite sind es drei, zwei oder eine Spalte, in einem schmalen Fenster bleibt nur die Liste.
  - **„CQ only“:** Mit Haken zeigt die Liste nur CQ-Rufe (auch „CQ DX“, „CQ POTA“ und ähnliche) und Meldungen an dein Rufzeichen. Im Kopf der Liste steht, wie viele es von allen sind, etwa „12 von 44“. Empfangen wird weiter alles: Kacheln, Kontakt und Logbuch ändern sich nicht, und ohne Haken sind auch die älteren Meldungen wieder da. Die Wahl bleibt gespeichert und gilt für FT8 und FT4.
  - **Farben:** CQ grün, Meldungen an das eigene Rufzeichen rot hinterlegt, eigene Sendungen orange. Bei Meldungen zwischen anderen steht der Absender fett. Eine feine Linie trennt die Takte.
  - **Stand des Kontakts:** Gesendete Schritte haben einen Haken. Der aktuelle Schritt ist blau, solange er nur vorbereitet ist („bereit“), und orange mit Punkten für die Versuche, wenn der Ablauf läuft. Ein Klick auf einen Schritt setzt dessen Meldung in das Sendefeld. Ist wenig Platz, erscheint die Karte in kompakter Form über der Liste.
- **Rufe beantworten (FT8/FT4):** CQ-Rufe sind grün, Meldungen an das eigene Rufzeichen rot hinterlegt. Ein **Klick auf eine Meldung** wählt die Gegenstation, setzt die passende Antwort in das Sendefeld und stellt den Gegentakt ein. Bei einem CQ oder einer Meldung an andere übernimmt er auch die Tonfrequenz der Station; bei einem Ruf an das eigene Rufzeichen bleibt die eigene Sendefrequenz. Gesendet wird erst mit **„Senden“**, dann im nächsten passenden Takt.
  - Antwortet die Gegenstation, steht die nächste Meldung schon im Sendefeld (Anruf mit Locator, Rapport, R+Rapport, RR73, 73). Nach dem ersten „Senden“ gehen die weiteren Meldungen bis 73 von selbst hinaus. Der Klick auf eine Meldung allein sendet nie.
  - Kommt keine passende Antwort, wird dieselbe Meldung höchstens **dreimal** gesendet. Danach bleibt es still, und rechts erscheint die Rückfrage **„Weiter versuchen“** oder **„Abbrechen“**. „Weiter versuchen“ gibt wieder drei Versuche. Ohne Antwort auf die Rückfrage wird nichts gesendet.
  - Antwortet die Gegenstation jemand anderem, kommt die Rückfrage sofort. Bleibt der Empfang aus, hält der Ablauf nach etwa einer Minute (FT4: halbe Minute) ebenfalls an.
  - Der Ablauf endet auch, wenn du den Sendetext oder die Frequenz änderst, eine andere Meldung anklickst, einen anderen Schritt wählst oder die Betriebsart wechselst.
  - Ein CQ-Ruf oder selbst geschriebener Text geht je Druck auf „Senden“ genau einmal hinaus. Selbst geschriebener Text wird nur durch einen Klick ersetzt.
  - Die meisten Meldungen stehen schon kurz vor dem Ende ihres Taktes da. Wer zügig „Senden“ drückt, antwortet noch im direkt folgenden Takt: bei FT8 bis etwa 1,5 Sekunden nach dem regulären Sendebeginn, bei FT4 bis zum Sendebeginn. Setzt der Ton verspätet ein, fehlt nur sein Anfang, das gleicht die Fehlerkorrektur der Gegenstation aus. Ist es zu spät, wartet das Programm auf den nächsten Takt gleicher Lage (FT8 30, FT4 15 Sekunden später).
  - Rechts unter **„Eigener Funkverkehr“** stehen Gegenstation, Entfernung und Richtung, die Meldungen als Knöpfe zum Selbstwählen und alle Meldungen von und an die Gegenstation.
- **DXpedition mit Fox/Hound anrufen (nur FT8):** Manche DXpeditionen arbeiten im Modus Fox/Hound auf einer eigenen Frequenz mit vielen Stationen zugleich. Schalte dafür neben den Betriebsarten **„DXpedition“** ein.
  - Die Tabelle zeigt dann häufig benutzte Frequenzen. Es gilt immer die Frequenz, die die DXpedition ankündigt. Auf den normalen FT8-Frequenzen ist Fox/Hound nicht vorgesehen, dort warnt das Programm.
  - Klick eine Meldung der DXpedition an und drück **„Senden“**. Gerufen wird zwischen 1000 und höchstens 2840 Hz. Liegt dein Ton auf einem anderen Anrufer oder darunter, sucht das Programm eine freie Stelle.
  - Ein Druck auf „Senden“ gibt höchstens **vier Anrufe** in zwei Minuten, dann kommt die Rückfrage. Gerufen wird nur in Takten, in denen die DXpedition zu lesen war. Ist sie eine Minute lang nicht zu lesen, hält der Ablauf an. Dass sie anderen antwortet, hält ihn hier nicht an.
  - Kommt dein Rapport, wechselt der Sendeton auf die Frequenz, auf der dich die DXpedition gerufen hat, und R+Rapport geht hinaus, höchstens dreimal. Der zweite Versuch liegt 300 Hz daneben. Mit dem RR73 der DXpedition ist der Kontakt fertig und steht im Logbuch, ein 73 wird nicht gesendet.
  - Eine Meldung wie „K1ABC RR73; W9XYZ <T88XYZ> -12“ gilt zwei Stationen: K1ABC ist fertig, W9XYZ bekommt den Rapport -12.
  - Das Gerät muss Töne ab 300 Hz senden. Darum kümmert sich das Programm beim IC-7110, IC-705, IC-7300 und TS-590S selbst: Beginnt die Sendebandbreite im Datenbetrieb höher, stellt es sie mit dem Einschalten von „DXpedition“ auf 300 Hz und danach wieder zurück, auch beim Trennen. Ab Werk passt sie schon, dann ändert es nichts. Über der Frequenztabelle steht, was eingestellt ist. Bricht die Verbindung ab, stellt es den Wert mit dem nächsten Verbinden zurück; von Hand geht das mit „Änderungen zurücksetzen …“. Beim FT-991A ist keine solche Einstellung bekannt.
  - Gerufen wird nur bis knapp unter die obere Grenze der Sendebandbreite, ab Werk also bis 2640 Hz.
  - **SuperFox** kann das Programm nicht lesen. DXpeditionen mit Mehrfachsendung aus MSHV arbeiten mit normalem FT8, dafür ist der Modus nicht nötig.
- **Schon gearbeitet:** Rufst du eine Station an, mit der in den letzten sieben Tagen auf demselben Band ein Kontakt im Logbuch steht, erscheint gleich beim Anklicken eine rote Warnung mit Datum, Band und Betriebsart. Die Betriebsart spielt dafür keine Rolle. Die Antwort ist trotzdem vorbereitet, „Senden“ ruft die Station an. Ruft die Station dich, gibt es keine Warnung. Ohne Verbindung zum Gerät ist das Band nicht bekannt, dann entfällt sie.
- **Rufe beantworten (CW, RTTY, PSK31, MFSK, Olivia):** Ein Klick auf ein Rufzeichen im empfangenen Text (der Mauszeiger wird zur Hand) setzt einen Anruf in das Sendefeld. Rechts lassen sich Anruf, Rapport, 73 oder CQ wählen. Der Rapport 599 ist nur ein Vorschlag, bitte anpassen.
- **WSPR** ist Bakenbetrieb, dort gibt es keine Antworten.
- **Live-Anzeige** unter den Sendeelementen: beim Empfang die Restzeit des laufenden Zyklus (WSPR, FT8, FT4, JS8), nach „Senden“ in Orange die Zeit bis zum Sendebeginn, beim Senden in Rot die Restzeit der Sendung und die gemessene Leistung. CW, RTTY, PSK31 und der Pegelton haben keinen Zyklus.
- **Audio-Spektrum beim Senden:** Es zeigt in Rot unter „TX-Audio“ den Ton, den das Programm an das Gerät schickt, danach wieder das Bild von vorher, das der Empfang fortsetzt. Was das Gerät daraus macht und abstrahlt, zeigt es nicht. Der Decoder wertet während der eigenen Sendung nichts aus.
- **WSPR:** Eine Sendung beginnt mit einer geraden Minute und dauert 111 Sekunden. Ein Klick auf „Senden“ gilt für fünf Sendungen, dazwischen wird empfangen, danach schaltet sich das Senden von selbst ab.
  - **„Takt“** bestimmt den Zyklus: „nächster“ (ab der nächsten geraden Minute, dann jeder zweite Zyklus), Minute 00, 04, 08 …, Minute 02, 06, 10 … oder „zufällig“ (im Mittel jeder vierte Zyklus). Zwei Sendungen direkt hintereinander gibt es nie. Du kannst den Takt auch während der Serie ändern; eine laufende Sendung geht normal zu Ende, die nächste richtet sich nach der neuen Wahl.
  - Die Statuszeile nennt, die wievielte Sendung als nächste kommt und wann sie beginnt (UTC).
  - „Stopp (Esc)“ beendet die Serie jederzeit, auch beim Empfang. Sie endet ebenso, wenn du Frequenz oder Betriebsart wechselst, am Gerät Ablage oder Split eingeschaltet ist, das SWR während einer Sendung über 3 lag, eine Sendung fehlschlägt oder die Verbindung zum Gerät getrennt wird. Das gilt auch schon, solange die erste Sendung noch auf ihren Beginn wartet.
- **SSTV:** Rechts neben dem empfangenen Bild steht das **Sendebild**, genau so, wie es hinausgeht.
  - Das Bild kommt mit **„Bild wählen …“** aus einer Datei, mit **„Einfügen“** aus der Zwischenablage, mit **„Empfangenes Bild“** vom Empfang oder durch Ziehen aus dem Explorer.
  - **„Füllen“** schneidet Überstehendes ab, **„Ganzes Bild“** lässt schwarze Ränder. Was im Feld **„Text im Bild“** steht, erscheint oben oder unten im Bild. Ohne eigenes Rufzeichen im Text fragt das Programm vor dem Senden nach.
  - **„Verfahren (Senden)“** gilt nur für das eigene Bild und nennt auch die Dauer. Üblich sind auf Kurzwelle Martin und Scottie. Die Gegenstation erkennt das Verfahren am Signal.
  - Während der Sendung zeigt das Bild, wie weit es schon gesendet ist. SSTV sendet die ganze Zeit mit voller Leistung, je nach Verfahren rund eine halbe bis über zwei Minuten. Über 50 W rät das Programm deshalb zu weniger.
- **CW:** wird als Ton im Datenmodus gesendet, nicht über die Taste. Steht das Gerät in CW, liegt der Ton genau auf der angezeigten Frequenz.
- Das Programm schaltet zum Senden selbst auf DATA-USB bzw. DATA-LSB und danach zurück. Außerhalb der Amateurfunkbänder und bei Durchgängen über 125 Sekunden (mit 3 Sekunden Reserve), bei SSTV über 135 Sekunden, sendet es nicht. Während des Sendens nimmt das Gerät keine anderen Befehle an.

**JS8:**
JS8 überträgt freie Texte mit fast derselben Empfindlichkeit wie FT8. Lange Meldungen gehen in mehreren Teilen hinaus. Üblich sind die Frequenzen in der Tabelle, z. B. 14,078 und 7,078 MHz.
- **Empfang:** Das Programm liest den ganzen Bereich 200–3000 Hz und alle Geschwindigkeiten gleichzeitig (Teile von 6, 10, 15 und 30 Sekunden). Rechts stehen alle Meldungen, neueste oben: Zeit, Signal-Rausch-Abstand, Tonfrequenz, Absender, Text und Land. Eine Meldung aus mehreren Teilen wächst in ihrer Zeile, „…“ heißt: Es kommt noch etwas, oder ein Teil fehlt. CQ ist grün, Meldungen an das eigene Rufzeichen sind rot hinterlegt, eigene orange.
- **„Lebenszeichen (HB) zeigen“:** Viele Stationen senden von selbst kurze Lebenszeichen (Heartbeat). Ohne Haken blendet die Liste sie und die Antworten darauf aus.
- **Gehörte Stationen** (großes Fenster, links unten): Kacheln mit Flagge, Signalstärke und der Zeit seit der letzten Meldung. Mausrad oder „+… weitere“ blättert. Nach einer Stunde ohne Meldung verschwindet eine Station.
- **Gespräch:** Ein Klick auf eine Station oder eine Meldung wählt die Gegenstation und setzt ihr Rufzeichen in das Sendefeld, bei einem CQ-Ruf gleich mit dem Rapport. Den Text dahinter selbst schreiben oder einen der Knöpfe nehmen: **Rapport**, **SNR?** (wie hörst du mich?), **Locator**, **QSL**, **73**, **Wiederholen?**. Gesendet wird erst mit „Senden“. Rechts oben im Gespräch steht, mit welchem Rapport die Station dich hört.
- **Geschwindigkeit der eigenen Sendungen:** „Normal“ (15 Sekunden je Teil), „Schnell“ (10) oder „Langsam“ (30, reicht am weitesten). Die Wahl bleibt gespeichert.
- **Senden:** Im Textfeld steht vorher, wie viele Teile es werden und wie lange das dauert, z. B. „4 Teile · 1:00“; erlaubt sind höchstens 5 Minuten. Ein Klick auf „Senden“ schickt alle Teile hintereinander, zwischen den Teilen geht das Gerät kurz auf Empfang. „Stopp (Esc)“ beendet die ganze Meldung sofort. Sie endet auch, wenn Frequenz oder Betriebsart gewechselt werden oder das SWR über 3 steigt. Umlaute gehen als AE, OE, UE hinaus, alles in Großbuchstaben. Das eigene Rufzeichen fügt JS8 selbst hinzu.
- **Keine Automatik:** Das Programm antwortet nicht von selbst auf Anfragen und sendet keine Lebenszeichen. Das Weiterleiten von Nachrichten und Relaisbetrieb gibt es nicht.

**RTTY-Contest:**
- RTTY wählen und daneben auf **„Contest“** klicken. Die Frequenztabelle macht dann Platz für Empfang, Kontakt, Texte und Contest-Log. Ein zweiter Klick oder eine andere Betriebsart beendet den Modus, beim Programmstart ist er aus.
- **Contest wählen:** Vorgeschlagen wird der laufende oder der nächste. Daneben stehen die Restzeit und was du gibst. In den **„Contest-Einstellungen“** trägst du einmal deinen DOK, deine CQ-Zone und die Angaben für die Cabrillo-Datei ein, sofern der Contest sie braucht.
- **F1 bis F8 senden sofort.** Ein Druck auf die Taste oder ein Klick auf das Feld ist eine Sendung, **Esc** hält sie an. Eine gehaltene Taste sendet nicht noch einmal, von selbst geht nichts hinaus. Fehlt eine Angabe, sendet das Programm nicht und sagt, was fehlt. F1 ist im Contest-Modus CQ, die Hilfe öffnet dann der Knopf „Hilfe“ oben.
- **Ablauf, wenn du CQ rufst:** F1 ruft CQ. Ein Klick auf das Rufzeichen im Empfang übernimmt es, F2 gibt Rapport und Nummer. Ein Klick auf die empfangene Nummer trägt sie ein, F3 bestätigt und schreibt den Kontakt nach der vollständigen Sendung ins Log. Unter **„Ich suche“** liegen eigene Texte; F3 trägt dort nur ein, ohne zu senden. **Strg + Enter** trägt immer ohne Sendung ein.
- **Laufende Nummer:** Sie steht unter „Gegeben“ und zählt weiter, sobald der Kontakt im Log steht. Sie kommt aus dem Logbuch und stimmt deshalb auch nach einem Neustart.
- **Farben im Empfang:** Neue Rufzeichen sind grün, auf diesem Band schon gearbeitete durchgestrichen, deine Sendungen gelb. Vor einer doppelten Station warnt auch die Karte „Kontakt“, eintragen kannst du sie trotzdem.
- **Texte ändern:** mit „Bearbeiten“. {MYCALL} ist dein Rufzeichen, {CALL} die Gegenstation, {EXCH} der Austausch.
- **Cabrillo-Datei:** Nach dem Contest speichert sie das Programm aus dem Contest-Log, 14 Tage lang. Hochladen machst du selbst beim Veranstalter, dort steht auch die Frist. Sieh die Datei vorher durch, besonders Klasse und Contest-Namen.
- **Üben:** Vor Beginn des Contests und mit simuliertem Gerät sind es Übungskontakte. Sie zählen nicht für den Contest; mit echtem Gerät stehen sie als normale Kontakte im Logbuch.
- Punkte, Multiplikatoren und den QTC-Verkehr beim WAE berechnet oder führt das Programm nicht.

**Tipps:**
- Lautstärke: Am FT-991A regelt AF GAIN nur den Lautsprecher, nicht den USB-Ton. Den USB-Pegel stellen die Menüpunkte für den Datenausgang (DATA OUT LEVEL bzw. USB OUT LEVEL, siehe Reiter Menü-Einstellungen) ein.
- WSPR braucht eine genau gehende PC-Uhr. Ausgewertet wird am Ende jedes 2-Minuten-Zyklus; die Statuszeile nennt die Uhrzeit. Beginnt der Empfang mitten in einem Zyklus, kommt die erste Auswertung erst nach dem nächsten vollen Zyklus.
- Wetterfax des Deutschen Wetterdienstes: in USB 1,9 kHz unter der angegebenen Trägerfrequenz einstellen.

## Logbuch
Der Reiter zeigt alle eingetragenen Funkkontakte, die neuesten oben. Zeiten sind immer UTC.

**Was von selbst eingetragen wird** (nur Kontakte aus dem Reiter Digital):
- **FT8 und FT4:** sobald beide Rapporte ausgetauscht sind und RR73, RRR oder 73 gesendet oder empfangen wurde. Bricht der Kontakt vorher ab, entsteht kein Eintrag. Wiederholte Meldungen zählen nicht doppelt.
- **JS8:** sobald einer von beiden 73 sendet und ihr euch vorher gegenseitig etwas geschickt habt. Rapporte stehen dabei, soweit sie ausgetauscht wurden.
- **CW, RTTY, PSK31, MFSK und Olivia:** sobald du der gewählten Gegenstation 73 sendest. Den Rapport, den du erhalten hast, kennt das Programm dort nicht, bitte im Logbuch ergänzen. Im RTTY-Contest-Modus trägt F3 oder Strg + Enter ein, mit Austausch und Contest.
- Eingetragen werden Rufzeichen, Beginn und Ende, Band, Frequenz, Betriebsart und Rapporte, dazu, soweit bekannt, Locator der Gegenstation, eigener Locator, Gerät und eingestellte Leistung. Bei FT8, FT4 und JS8 ist die Frequenz die Gerätefrequenz plus Sendeton.
- Mit simuliertem Gerät wird nichts eingetragen.

**Von Hand:**
- **„Neuer Eintrag …“** z. B. für SSB oder FM. Uhrzeit, Frequenz und Betriebsart sind vom Gerät vorbelegt.
- **„Bearbeiten …“** oder ein Doppelklick ändert einen Eintrag, **„Löschen“** entfernt die markierten nach einer Rückfrage.
- **Suchen** findet Rufzeichen, Band, Betriebsart, Datum, Name und Kommentar; mehrere Wörter grenzen weiter ein.

**ADIF ausgeben:** ADIF (`.adi`) ist das Austauschformat der Logprogramme.
- **„Neue als ADIF ausgeben …“** schreibt nur Kontakte, die noch in keiner Ausgabe waren oder danach geändert wurden. Ausgegebene tragen in der letzten Spalte ein ✓.
- **„Alle ausgeben …“** schreibt das ganze Logbuch.
- Umlaute werden umgeschrieben (ä wird ae), weil ADIF nur einfache Zeichen erlaubt.
- **QRZ.com:** Das Programm überträgt nichts ins Internet. Auf der Webseite im eigenen Logbuch unter „Import/Export Tools“ die Datei mit „Import from ADI File“ einlesen. Schon vorhandene Kontakte ersetzt QRZ, bestätigte bleiben unverändert.

**ADIF einlesen:** übernimmt Kontakte aus einem anderen Logprogramm, z. B. WSJT-X. Vorhandene (gleiches Rufzeichen, Band und Betriebsart, höchstens zehn Minuten auseinander) werden übersprungen.

**Speicherort:** Das Logbuch liegt als `logbuch.adi` im Ordner `%AppData%\TRX-Manager`. Vor der ersten Änderung eines Tages legt das Programm daneben `logbuch-sicherung.adi` an. Sind zwei Geräte in eigenen Fenstern offen, schreiben beide in dasselbe Logbuch.

## KW-Hörplan
Der Reiter listet Kurzwellensendungen aus dem EiBi-Sendeplan (eibispace.de). Oben wählst du zwischen **„Rundfunk“** (nach Sprache), **„Zahlensender“** und **„Normalfrequenz“**.

**Zahlensender:** Sender, die Zahlenkolonnen verlesen, dazu Kuriositäten wie „The Buzzer“ auf 4625 kHz und „The Pip“.
- Die Liste zeigt die Frequenzen des laufenden Monats, soweit EiBi sie als in den letzten zwei Jahren gehört führt oder kein Datum nennt. Viele dieser Sender wechseln die Frequenz jeden Monat.
- Die meisten Sendungen dauern nur zehn Minuten. Mit Haken bei „auf Sendung“ stehen deshalb oft nur die Dauersender in der Liste; darüber steht, welche Sendung als Nächstes kommt.
- **Klick auf eine Sendung** stellt Frequenz und Betriebsart ein, meist USB.
- Statt Band und Ziel stehen Betriebsart und Sprache in der Liste. Die Filter Sprache, Land und Band entfallen hier.
- Die Angaben sind Beobachtungen von Hörern und ohne Gewähr.

**Normalfrequenz:** Zeitzeichen- und Normalfrequenzsender: RWM (Moskau), WWV und WWVH (USA), BPM (China), HLA (Südkorea), LOL (Argentinien) und MIKES (Finnland). Ihre Träger sind so genau, dass du damit die Frequenz deines Geräts prüfen kannst. Grundlage ist der Jahresbericht 2025 des BIPM. CHU (Kanada) sendet seit dem 22. Juni 2026 nicht mehr und fehlt deshalb. DCF77 fehlt, weil sich auf 77,5 kHz ein Fehler des Geräts kaum bemerkbar macht.
- **Klick auf einen Sender** stellt das Gerät 1 kHz unter den Träger in USB. Der Träger ist dann als Ton mit 1000 Hz zu hören, und die Messung beginnt.
- Nach gut 20 Sekunden erscheint unter der Liste, um wie viel Hertz und ppm (Millionstel) das Gerät danebenliegt und ob zu hoch oder zu tief. Gemittelt wird über höchstens zwei Minuten.
- Bleibt das Signal länger als 20 Sekunden weg, wird der Wert grau und trägt die Uhrzeit der Messung. Verstellst du Frequenz, Betriebsart oder RIT oder wählst einen anderen Toneingang, beginnt die Messung von vorn.
- Gemessen wird der Toneingang, der im Reiter Digital gewählt ist.
- **± dahinter** ist die Unsicherheit. Die Ionosphäre verschiebt die Frequenz auf Kurzwelle um bis zu etwa 1 Hz bei 10 MHz, morgens und abends auch etwas mehr. Genauer geht es so nicht. Der Takt der Tonkarte macht höchstens 0,1 Hz aus.
- **RWM** lässt den Träger nur in den Minuten 0 bis 8 und 30 bis 38 durchgehend stehen. Dazwischen wartet die Messung; die Spalte „messbar“ zeigt, wann es weitergeht.
- Ist das Signal zu schwach oder nicht eindeutig, zeigt das Programm keinen Wert. Gegenprobe: eine zweite Frequenz messen, die ppm müssen ungefähr gleich sein.
- RIT (Clarifier), Auto-Notch und Notch vorher ausschalten. Eingeschaltetes RIT erkennt das Programm, soweit das Gerät es meldet; sonst steht „RIT-Stand unbekannt“ in der Zeile unter dem Wert. Mit Transverter (Anzeige umgerechnet) stimmt die Messung nicht.
- Das Programm verstellt am Gerät nur Frequenz und Betriebsart. Abgleichen musst du selbst am Gerät: FT-991A Menü 039, IC-7300, IC-705 und IC-7110 unter SET > Function > REF Adjust. Beim TS-590S geht es nur an einem Trimmer im Gerät.

Alles Weitere gilt für alle Ansichten, wo nichts anderes steht.

**Liste:**
- Spalten: Sendezeit in UTC und Ortszeit, Frequenz, Band, Sender (mit weiteren Sprachen), Sendetage, Land und Zielgebiet.
- Ein grüner Punkt markiert Sendungen, die gerade laufen.
- Die Sendung, auf der das Gerät gerade steht, ist hervorgehoben.
- **Klick auf eine Sendung** stellt beim Rundfunk die Frequenz in AM am FT-991A ein.

**Filter:**
- **Sprache:** Deutsch, Englisch, Französisch, Spanisch, Italienisch und weitere 16 Sprachen oder „Alle Sprachen“. Vorgewählt ist die Sprache der Oberfläche. Sendungen mit mehreren Sprachen zeigen diese in Klammern hinter dem Sender.
- **Land:** das Land, von dem aus gesendet wird (Standort des Senders – viele Stationen senden auch über Relaissender in anderen Ländern). In Klammern steht, wie viele Sendungen in der gewählten Sprache von dort kommen.
- **Band.**
- **Suchen:** Sendername, Frequenz, Land (ITU-Kürzel wie `AUT`, `CHN`) oder Zielgebiet (z. B. `Eu`).
- **„auf Sendung“:** zeigt nur Sendungen, die gerade laufen. Der Haken ist beim Programmstart gesetzt; ohne Haken erscheint der ganze Plan.

**Angaben zur Sendung:** Unter der Liste stehen für die angeklickte Sendung Sendezeit und Tage, der **Senderstandort** (Ort und Land), die **Sendeleistung** (nur wenn EiBi sie nennt), Sprachen, Zielgebiet und die Gültigkeit. Dieselben Angaben erscheinen als Tooltip, wenn die Maus über einer Zeile steht. Die Spalten „Land“ und „Ziel“ zeigen Klartext statt Kürzel.

**Entfernung und Richtung:** Trägst du rechts unten unter **„Mein Locator“** deinen QTH-Locator ein (4 oder 6 Zeichen, z. B. `JO31` oder `JO31NE`), zeigt die Zeile zusätzlich die Entfernung zum Sender und die Richtung in Grad. Der Locator wird nur auf deinem PC gespeichert.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

**Empfang:** Die Balken schätzen, wie gut die Sendung gerade ankommt (grün = gut, gelb = mäßig, rot = schwach, grau = kaum möglich). Grundlage sind Sonnenfluss und K-Index (NOAA, stündlich), Tageszeit über der Strecke, Entfernung und Frequenz. Ohne eigenen Locator bleibt die Spalte leer.

**WebSDR:** Ein Klick auf „Twente ↗“ in der letzten Spalte öffnet den WebSDR der Universität Twente im Browser, gleich auf der Frequenz der Sendung – praktisch zum Vergleichen mit dem eigenen Empfang.

**Aktuell halten:**
- Ein Sendeplan liegt dem Programm bei.
- Ist der gespeicherte Plan älter als 7 Tage oder aus einer anderen Saison, lädt das Programm beim ersten Öffnen den aktuellen Plan.
- **⟳** (Aktualisieren) oben rechts lädt ihn sofort. Links daneben stehen Quelle und Stand des Plans; ist das Fenster dafür zu schmal, zeigt sie der Hinweis an der Taste.
- Die Sendepläne wechseln Ende März und Ende Oktober (Sommer- und Winterplan).

## Baken

Der Reiter zeigt die 18 Kurzwellenbaken des internationalen Bakenprojekts von NCDXF und IARU. Mit ihnen prüfst du schnell, in welche Richtungen ein Band gerade offen ist.

**So senden die Baken:**
- Frequenzen: 14,100 · 18,110 · 21,150 · 24,930 · 28,200 MHz (CW).
- Jede Bake sendet 10 Sekunden lang: ihr Rufzeichen und einen Strich mit 100 W, danach Striche mit 10 W, 1 W und 0,1 W.
- Danach wechselt sie auf das nächsthöhere Band. Auf ihrer Frequenz beginnt die nächste Bake der Liste.
- Jede Bake ist alle 3 Minuten auf jedem Band zu hören.

**Oben:** Fünf Felder zeigen, welche Bake gerade auf welcher Frequenz sendet. Der grüne Balken zeigt, wie weit die 10 Sekunden schon gelaufen sind. Ein **Klick auf ein Feld** oder auf einen der Bandknöpfe wählt das Band und stellt die Frequenz in CW am FT-991A ein.

**Liste:** Alle 18 Baken mit Land, Standort und Locator. Die letzte Spalte zeigt für das gewählte Band, ob die Bake gerade sendet oder in wie vielen Minuten sie dran ist. Ein Klick auf eine Zeile stellt die Frequenz des gewählten Bands ein.

**Entfernung und Richtung:** Trägst du oben rechts unter **„Mein Locator“** deinen QTH-Locator ein, zeigt die Liste Entfernung und Richtung zu jeder Bake. Es ist derselbe Locator wie im KW-Hörplan.

**Tipp:** Hörst du von einer Bake nur den ersten Strich (100 W), ist das Band in diese Richtung schwach offen. Hörst du auch den 0,1-W-Strich, sind die Bedingungen sehr gut.

**Gehört:** Steht das Gerät auf einer der fünf Bakenfrequenzen und ist der Reiter offen, hört das Programm mit (Ton über USB oder WLAN, wie im Reiter Digital). Die Zeile über der Liste sagt, ob das so ist. Steht das Gerät woanders, nennt sie die Frequenz, und die Schaltfläche daneben stellt das Band in CW ein. Eine Bandtaste ist nur blau, wenn das Gerät wirklich dort steht.

Nach jeder 10-Sekunden-Sendung steht in der Spalte das Ergebnis mit Uhrzeit (UTC): das Rufzeichen in Grün, wenn die Bake erkannt wurde, die laut Sendeplan dran war, dazu vier Kästchen für die Striche 100 W, 10 W, 1 W und 0,1 W. Das klappt auch bei leisen Baken, deren Zeichen sich einzeln nicht mehr lesen lassen. „(teilweise)“ heißt: Nur ein Teil des Rufzeichens war lesbar. „anderes Signal“ heißt: Zu hören war etwas, aber nicht diese Bake.

**Dauerbaken 10 m · 2 m · 70 cm:** Die Knöpfe rechts neben den Bändern zeigen Baken, die ohne Zeitplan auf eigener Frequenz senden: auf 10 m 47 Baken zwischen 28,188 und 28,300 MHz, etwa DL0IGI am Hohenpeißenberg (28 205 kHz, RSGB-Bakenliste, Stand 25.10.2026), auf 2 m und 70 cm Baken aus Süddeutschland und den Nachbarländern (DL8WX-Bakenliste, Stand 08.12.2026). Auf 2 m und 70 cm ist „Empfang“ eine Schätzung für Normalbedingungen nach der Entfernung; Höhe und Gelände sind nicht berücksichtigt. Ein Klick stellt die Frequenz in CW ein.

**CW mitlesen:** Nach dem Klick auf eine Dauerbake liest das Programm ihr CW-Signal mit. Der Text steht rechts neben der Tabelle, in schmalen Fenstern darunter. Darüber stehen Tempo und Tonhöhe des Signals. Erst wenn das vollständige Rufzeichen der Bake im Text steht, wird es grün, mit Anzahl und Uhrzeit. Steht dort nur anderer Text, hörst du vielleicht eine andere Station oder Störungen. „?“ steht für ein unlesbares Zeichen. Viele Baken senden zwischen den Texten einen langen Dauerträger: Dann kommt kein Text, und in der Zeile darüber steht „Dauerträger“. Baken mit reinem FSK werden nicht mitgelesen. Bei „CW (FSK)“ und „PI4 + CW“ kann neben dem Rufzeichen Unsinn im Text stehen. Benutzt wird der Toneingang aus dem Reiter Digital, der dort weiter empfängt. Mitgelesen wird nur, solange der Reiter Baken offen ist und das Gerät auf der Frequenz der Bake steht.

**Sortieren:** Ein Klick auf einen Spaltenkopf sortiert die Liste, ein zweiter Klick dreht die Reihenfolge um; ▲ oder ▼ zeigt die Spalte.

**Empfänger:** ATT, IPO/AMP, DNR und DNR-Stufe stehen in der Empfängerleiste oben im Fenster.

## Satelliten

Der Reiter zeigt, wann in den nächsten 24 Stunden Amateurfunksatelliten über deinen Standort fliegen, und stellt das Gerät auf ihren Empfang ein. Gesendet wird nur, wenn du es vorbereitest und PTT drückst (siehe unten „Senden“). Nötig ist dein Locator (oben im Reiter oder im Zahnrad unter „Eigene Station“).

**Liste:** Jede Zeile ist ein Überflug, in Ortszeit. Je höher der Satellit steigt (Spalte „Höhe“, Balken), desto stärker und länger ist er meist zu hören. „Verlauf“ nennt die Himmelsrichtungen von Aufgang, höchstem Punkt und Untergang. Der laufende Überflug ist grün hinterlegt. Graue Satelliten kann das gewählte Gerät nicht empfangen. Die Spalte „Sendeweg“ zeigt, wo der Satellit dich hört.

**Oben:** „Alle“, „FM“ und „SSB/CW“ wählen die Art des Umsetzers. Ein Klick auf den Stern vor dem Namen setzt einen Satelliten auf die **Merkliste**. „Überflüge ab Höhe“ blendet flache Überflüge aus; unter 10° ist selten etwas zu hören.

**Gehört:** „20 von 21“ heißt: 20 von 21 Meldungen der letzten 24 Stunden sagen, dass der Satellit gehört wurde. Die Meldungen schreiben Funkamateure aus aller Welt auf status.amsat.org. Ein Strich bedeutet: keine Meldung.

**Erdkugel:** Rechts siehst du die Erde mit deinem Standort (orange) in der Mitte. Die dicke Linie ist der Weg des Satelliten, solange du ihn hören kannst, gepunktet der Weg davor und danach. Der Punkt ist der Satellit selbst, der Kreis um ihn das Gebiet, in dem er gerade über dem Horizont steht: Liegt dein Standort darin, ist er hörbar. Der dunkle Teil ist die Nachtseite. Ziehen dreht die Kugel, das Mausrad vergrößert, ein Doppelklick stellt sie zurück. Ist der Satellit noch auf der anderen Seite der Erde, siehst du ihn erst nach dem Drehen.

**Himmel:** Die kleine Karte daneben ist für die Antenne: Norden oben, der äußere Kreis ist der Horizont, die Mitte der Himmel genau über dir. Der Punkt ist der Aufgang, der Pfeil der Untergang. Ein Klick darauf tauscht beide Karten, das Programm merkt sich die Wahl. Während des Überflugs stehen darunter Richtung und Höhe für die Antenne.

**Aussendung:** Hat ein Satellit mehrere Aussendungen (ISS, AO-7), wählst du sie darunter aus. Vorgewählt ist die, die zuletzt am häufigsten gehört wurde.

**Einstellen:** Der Knopf **„Am … einstellen“** oder ein Doppelklick auf die Zeile setzt Empfangsfrequenz und Betriebsart. Danach führt das Programm die Frequenz bis zum Untergang dem Doppler nach, auch wenn du in einen anderen Reiter wechselst, etwa nach Digital für SSTV von der ISS. Du kannst schon vor dem Aufgang einstellen.
- **SSB/CW-Umsetzer** sind 20 bis 100 kHz breit. Die Stelle darin wählst du mit dem Regler, mit dem Mausrad auf der Frequenz im Kopf oder mit dem Abstimmknopf am Gerät. Das Programm merkt das und führt ab da nach.
- **Ende:** Die Nachführung endet mit dem Untergang, mit „Anhalten“, auf einem Speicherkanal und sobald das Gerät mehr als 5 kHz neben dem Umsetzer steht, zum Beispiel nach einem Klick auf eine DX-Meldung. Die Betriebsart darfst du ändern.
- Sendet das Gerät, wartet das Programm mit der Nachführung, bis es wieder empfängt.

**Senden** (IC-7110 und IC-705; bisher nur mit simuliertem Gerät geprüft):
1. Eigenes Rufzeichen eintragen und den Empfang einstellen.
2. **„Senden vorbereiten“** drücken. Das Programm stellt den Sendeweg auf dem anderen VFO ein (Frequenz, Betriebsart, CTCSS) und schaltet **Split** ein. Gesendet wird dabei nicht. Beide Frequenzen folgen dem Doppler, und bei SSB/CW-Umsetzern wandert der Sendeweg mit, wenn du eine andere Stelle wählst.
3. **PTT** drücken, sprechen, wieder drücken. Mit dem Zeiger auf PTT geht auch die Leertaste. Über WLAN nimmt das Programm das Mikrofon am PC, wenn du im Live-Betrieb eines gewählt hast, sonst das Mikrofon am Gerät. Auch die PTT-Taste am Gerät sendet auf dem Sendeweg; sie kann das Programm nicht sperren.
4. **„Senden aus“** schaltet Split aus und stellt den anderen VFO zurück. Das geschieht auch beim Untergang, beim Anhalten, beim Trennen und wenn du eine andere Frequenz wählst.

- PTT im Programm sendet nur, solange der Satellit über dem Horizont steht, die Frequenz im Umsetzer und im Amateurfunkband liegt und das Gerät die richtige Sendefrequenz meldet. Esc oder ein anderer Reiter beendet das Senden.
- Beim Senden ist der Empfänger stumm, du hörst dich also nicht selbst über den Satelliten. Der Doppler wird in den Sendepausen nachgeführt, deshalb kurz sprechen.
- **Abgleich des Sendewegs** (nur SSB/CW-Umsetzer): verschiebt nur die Sendefrequenz, falls dich die Gegenstation zu hoch oder zu tief hört. Das Programm merkt sich den Wert je Satellit.
- **SO-50** muss eingeschaltet werden, wenn er schweigt: „Umsetzer einschalten“ sendet 2 Sekunden mit 74,4 Hz. Danach läuft er 10 Minuten.
- Kleine Leistung genügt, meist reichen wenige Watt. Zu viel Leistung nimmt bei SSB/CW-Umsetzern den anderen die Lautstärke.
- Bei anderen Geräten zeigt das Programm nur die berechnete Sendefrequenz. Einstellen musst du sie selbst.

**Bahndaten** kommen von AMSAT (orbdata.amsat.org). Das Programm lädt sie höchstens zweimal am Tag und nur, wenn der Reiter offen ist; **⟳** holt sie früher, wenn sie älter als zwei Stunden sind. Ohne Internet rechnet es mit dem letzten Stand weiter. Nach zehn Tagen warnt es, weil die Zeiten dann ungenau werden. Übertragen wird dabei nichts über dich, auch nicht dein Locator.

**Frequenzen** stehen fest im Programm (Stand 02.01.2027, nach AMSAT und ARISS). SSTV von der ISS kam zuletzt auf 437,550 MHz, davor auf 145,800 MHz.

## Conteste

Der Reiter zeigt, welche Conteste laufen und welche kommen, und stellt das Gerät auf Band und Betriebsart ein. Er ist ein Kalender: Gesendet, gezählt und protokolliert wird hier nichts; für RTTY-Conteste gibt es dafür im Reiter Digital den Knopf „Contest“. Die grüne Zahl am Reiter sagt, wie viele Conteste gerade laufen.

**Dieses Wochenende:** Jeder Balken ist ein Contest in Ortszeit, die rote Linie ist jetzt. Ab Montag früh steht hier das kommende Wochenende. Besteht ein Contest aus mehreren Abschnitten, hat er mehrere Balken.

**Nächste Wochen:** Alle weiteren Termine der nächsten zwölf Monate, in UTC und Ortszeit. Ein Klick zeigt rechts die Einzelheiten.

**Oben:** „Alle“, „Kurzwelle“, „UKW“, „DARC“ und „Merkliste“ wählen die Art, daneben lassen sich Betriebsart und Band wählen. „Digital“ steht für FT4, FT8 und Hell. Die DARC-Ansicht enthält auch die IARU-Conteste, die der DARC ausschreibt.

**Einzelheiten:** Rechts stehen Beginn, Ende und Restzeit, und unter „Du gibst“ ein Beispiel für den Austausch. Der Locator darin ist deiner aus „Eigene Station“.

**Band einstellen:** Ein Klick auf ein Band stellt Betriebsart und eine Frequenz im üblichen Contestbereich ein. Gibt es CW und SSB, wählst du darüber die Betriebsart. Angeboten werden nur Bänder, die dein Gerät empfängt. Für FT4 und FT8 ist es die übliche Frequenz; zum Mitlesen danach in den Reiter Digital wechseln.

**Merken und erinnern:** Der Stern setzt einen Contest auf die Merkliste. 15 Minuten vor Beginn erscheint ein Hinweis im Protokoll und neben dessen Überschrift, auch wenn ein anderer Reiter offen ist. Das Programm muss dafür laufen.

**Woher die Termine kommen:** Das Programm lädt nichts aus dem Internet. Es rechnet die Termine nach der Regel jeder Ausschreibung, zum Beispiel „zweites volles Wochenende im August“. Den Stand der Liste zeigt die Zeile oben rechts. Ein Veranstalter kann einen Termin verlegen, und die Liste ist nicht vollständig. **Maßgebend ist immer die Ausschreibung**, der Knopf „Ausschreibung öffnen“ führt dorthin. Der FT4 Field Day steht nur für 2027 darin, weil der Veranstalter keine Regel nennt.

## Speicherkanäle
Der Reiter zeigt alle 117 Speicherkanäle des FT-991A in einer Tabelle.

**Bearbeiten**, direkt in der Tabelle:
- Frequenz (z. B. `145,500`), Mode, Name (höchstens 12 Zeichen), Relais-Ablage, Ton-Modus, Clarifier.
- In einen leeren Kanal genügt eine Frequenz; Mode und Ablage werden sinnvoll vorbelegt.
- **Rechtsklick:** Kanäle kopieren, in markierte Kanäle einfügen, leeren oder auf den Ausgangszustand zurücksetzen.

**Farben:** **Gelb** = geändert, **Rot** = ungültig (der Tooltip nennt den Grund).

**Filter:** „Suchen“, „Nur belegte“, „Nur geänderte“.

**Kanalliste als CSV** exportiert die Kanäle zum Ansehen in Excel.

**Andere Geräte (Icom, Kenwood):** Der Reiter zeigt die belegten Kanäle nur an. Bearbeiten lassen sie sich hier nicht.

### Kanäle vom IC-705 auf den IC-7110 übertragen
Die beiden Geräte müssen nicht gleichzeitig verbunden sein.

1. **Am IC-705** im Reiter Speicherkanäle auf **„Auf den IC-7110 übertragen …“** klicken. Das Programm liest die Kanäle (das dauert einige Minuten), sichert sie und wechselt auf Wunsch zum IC-7110.
2. **Am IC-7110** öffnet sich der Assistent, sonst über **„Von anderem Gerät übernehmen …“**. Wähle die Sicherung und danach die Kanäle.
3. **Ziel und Vorschau:** Das Programm liest zuerst den IC-7110. Die Kanäle behalten Gruppe und Nummer oder kommen der Reihe nach ab einem Platz deiner Wahl.
   - **Grün** passt, **Gelb** wird angepasst oder der Platz ist belegt, **Rot** geht nicht und bleibt weg. Der Hinweis nennt den Grund.
   - Bei belegten Plätzen wählst du je Kanal: nächster freier Platz, überschreiben oder überspringen. Die Knöpfe über der Tabelle gelten für alle.
4. **„Übertragen“** schreibt nach einer Rückfrage. Vorher wird der Stand des IC-7110 gesichert, danach jeder Kanal zurückgelesen und verglichen.
5. **„Zurücknehmen …“** gibt überschriebenen Kanälen ihren alten Inhalt zurück. Kanäle auf vorher leeren Plätzen bleiben stehen, außer du hakst sie zum Löschen an, einzeln oder mit „Alle neuen löschen“. Das geht, solange das Fenster offen ist.

Gut zu wissen:
- Der IC-7110 fasst 500 Kanäle, verteilt auf 100 Gruppen.
- Die Anrufkanäle des IC-705 (144 C1/C2, 430 C1/C2) stehen am Ende der Liste und sind nicht vorausgewählt. Hakst du sie an, kommen sie auf normale freie Plätze. Die Anrufkanäle des IC-7110 bleiben immer unverändert.
- Sicherungen des IC-705 aus älteren Versionen enthalten noch keine Anrufkanäle. Lies das Gerät dafür neu ein.
- Namen der Speichergruppen werden nicht übertragen.

## Menü-Einstellungen
Der Reiter zeigt alle 153 Menüpunkte des FT-991A.

- Spalten: Nummer, Bezeichnung, kurze **Beschreibung**, Wert, **Bedeutung** (Klartext, z. B. `3 → ELEKEY-B`), **Werkseinstellung** und der ursprüngliche Wert.
- Ein Klick auf eine Zeile zeigt unter der Tabelle die ganze Beschreibung und die möglichen Werte.
- Werte stehen im CAT-Format (Befehl `EX` im CAT-Handbuch). Die Länge des Werts muss gleich bleiben.
- Gelb = geändert, Rot = ungültig, wie bei den Speicherkanälen.

**Gruppen:** Die Tabs über der Tabelle teilen die Menüpunkte auf, beim FT-991A nach Betriebsart (SSB, CW, DATA …), bei den anderen Geräten nach Themen (Ton & Filter, Senden, PC & Anschlüsse …). „Alle“ zeigt die ganze Liste.
- Die Zahl im Tab sagt, wie viele Zeilen zu Suche und Filter passen.
- Die Suche geht über alle Gruppen: Beim Tippen springt die Anzeige auf „Alle“, ein Klick auf einen Tab engt die Treffer ein. Ist das Suchfeld wieder leer, kommt der vorige Tab zurück.
- Die Aufteilung ist eine eigene Ordnung des Programms. Die Nummern sind die des Geräts.

**Eigene Bezeichnungen:** Weichen einzelne Bezeichnungen von deinem Gerät ab (Firmware), kannst du sie mit einer Datei `menu_names.txt` neben der Programmdatei korrigieren, eine Zeile je Punkt: `154=PRT/WIRES FREQ`.

**IC-7110, IC-705, IC-7300, TS-590S:** Nach „Aus Gerät lesen“ (Menüs) zeigt der Reiter alle Menüpunkte, die das Gerät meldet.
- Spalten: Nummer, Bezeichnung wie im Handbuch (englisch) mit dem Menüpfad darunter, kurze Beschreibung, Wert im Klartext und Werkseinstellung. IC-7300 und TS-590S haben keinen Menüpfad, weil ihre Befehlstabelle keinen nennt.
- Ein Klick auf eine Zeile zeigt unter der Tabelle die ganze Beschreibung, die möglichen Werte und den Rohwert.
- Werte, die von der Werkseinstellung abweichen, sind farbig. **„Nur vom Werk abweichende“** blendet alle anderen aus.
- Die Werkseinstellungen stammen aus den Handbüchern und können je nach Länderausführung abweichen (beim IC-7110 und IC-705 zum Beispiel Einheiten und Datumsformat). „nicht belegt“ heißt, dass das Handbuch keinen eindeutigen Wert nennt.
- Das Suchfeld findet auch mehrere Wörter, z. B. `mod usb`.
- Graue Zeilen sind Menüpunkte aus dem Handbuch ohne Wert vom Gerät. „im Gerät nicht vorhanden“ heißt, dass das Gerät die Abfrage ablehnt; bei „keine Antwort vom Gerät“ hilft erneutes Lesen. Der Zähler im Reiter zählt nur Punkte mit Wert.
- Nur Anzeige: Geändert wird am Gerät. „Rohwert …“ statt eines Klartexts heißt, dass das Handbuch den Wert nicht eindeutig erklärt.
- Die Liste des TS-590S gilt nicht für den TS-590SG, der andere Nummern hat.

**Geänderte Geräteeinstellungen zurücksetzen (Icom):** Einige Knöpfe ändern eine Menüeinstellung am Gerät, zurzeit „AVG“ im Band-Scope und „DATA MOD auf …“ in der Sendezeile. Das Programm merkt sich dabei den Wert vor der ersten Änderung, auch über einen Neustart hinweg.
- Öffnen mit **„Änderungen zurücksetzen …“** in diesem Reiter, mit **„↺“** im Band-Scope oder mit einem Klick auf „DATA MOD …“ in der Sendezeile.
- Je Einstellung stehen dort der jetzige Wert und die Knöpfe **„Zurück auf vorher“** und **„Werkseinstellung“**. Sind mehrere geändert, gibt es beides auch für alle zusammen.
- Zurückgestellt werden nur diese Punkte. Ein Werksreset des Geräts ist das nicht.
- „Werkseinstellung nicht bekannt“ heißt, dass die vorliegenden Handbücher den Wert nicht nennen. „Zurück auf vorher“ geht trotzdem.

**IC-R8500:** Das Gerät gibt seine Menü-Einstellungen nicht heraus. Lesen lassen sich nur die Speicherkanäle.

**IC-910H:** Das Gerät gibt seine Menü-Einstellungen nicht heraus, sie lassen sich nur am Gerät ändern.

## Sichern und zurückschreiben
Der Ablauf für Speicherkanäle und Menü-Einstellungen:

1. **Aus Gerät lesen** (⬇). Holt Menüs und/oder Kanäle (FT-991A: etwa 1–2 Minuten; IC-7110 und IC-705 mit Kanälen: mehrere Minuten).
   - Jede gelesene Zeile erscheint sofort in der Tabelle. Neben dem Suchfeld steht der Fortschritt, z. B. „2400 von 10004 Plätzen abgefragt, 37 belegt“.
   - **Abbrechen** behält das bis dahin Gelesene zur Ansicht. Es ist als unvollständig gekennzeichnet und lässt sich weder speichern noch zurückschreiben.
   - IC-7110 und IC-705 verteilen 500 Kanäle frei auf 100 Gruppen mit je 100 Nummern und melden nicht, welche belegt sind. Das Programm muss deshalb alle Nummern abfragen; erst wenn 500 gefunden sind, hört es früher auf.
2. **Ansehen und bearbeiten** in den Tabellen.
3. **Speichern** (💾, Strg+S) als `.json`-Datei. **Öffnen** mit Strg+O oder die Datei einfach auf das Fenster ziehen.
4. **Ins Gerät schreiben** (⬆):
   - Vorher sichert das Programm automatisch den aktuellen Gerätezustand nach `Dokumente\TRX-Manager\Automatisch`.
   - Geschrieben werden nur Werte, die im Gerät anders sind.
   - Jeder Wert wird zur Kontrolle zurückgelesen; das Protokoll zeigt „alt → neu ✓“.
   - Die Menüs **031–033** (CAT RATE, CAT TOT, CAT RTS) werden nie geschrieben, damit die Verbindung nicht abreißt.

Bei Icom- und Kenwood-Geräten zeigen die Tabellen die gelesenen Daten nur an. **Speichern** legt sie als Sicherung ab, **Öffnen** zeigt eine Sicherung des gewählten Geräts wieder an.

Der Öffnen-Dialog listet nur Sicherungen des gewählten Geräts, erkannt am Dateinamen (z. B. `IC-7110_…`). Umbenannte Dateien erscheinen mit der Auswahl **Alle Sicherungen** unten rechts im Dialog. Das Programm prüft danach den Inhalt: Eine Sicherung eines anderen Geräts wird mit einem Hinweis abgelehnt.

Tipp: Vor größeren Änderungen am Gerät zusätzlich die SD-Karten-Sicherung des FT-991A nutzen (MENU → SD CARD). Sie ist ein vollständiges 1:1-Abbild.

## Sprache und Darstellung
- **Sprache:** Knopf 🌐 oben rechts – Deutsch, English, Français, Español, Italiano. Wirksam nach einem Neustart. Ohne eigene Wahl gilt die Sprache des Setups bzw. von Windows.
- **Design:** Das Programm verwendet die Farben des FT-991A; der Akzent folgt der Display-Farbe aus Menü 006.

## Sicherheit
Das Programm ist so gebaut, dass es am Gerät nichts Unerwartetes auslöst:
- **Senden nur auf Anforderung:** Ohne gültiges Rufzeichen kommt kein Sendebefehl zum Gerät. Mit Rufzeichen sendet das Programm nur nach einem Klick auf „TX“ neben der Frequenz oder im Reiter Digital auf „Senden“ oder „Pegelton“. In FT8/FT4 folgen nach „Senden“ die weiteren Meldungen desselben Kontakts von selbst, je Meldung höchstens dreimal (beim Anrufen einer DXpedition mit Fox/Hound viermal), dann fragt das Programm nach. Gesendet wird immer mit Zeitbegrenzung und Kontrolle, ob das Gerät wieder auf Empfang ist. Mit eingeschalteter VOX sendet das Gerät dagegen von selbst, sobald es Ton hört. Der Tuner wird nur ein- und ausgeschaltet, nicht abgestimmt (das würde senden).
- **Beim Abstimmen** (DX-Cluster, KW-Hörplan, Satelliten, Digital) werden nur Frequenz und Betriebsart gesetzt. Von selbst verstellt das Programm die Frequenz nur im Reiter Satelliten, nachdem du dort „Einstellen“ gedrückt hast. Aus dem Speicherbetrieb wechselt es vorher in den VFO, damit kein Speicherkanal überschrieben wird.
- **Ins Gerät geschrieben** wird nur über „Ins Gerät schreiben“ und beim Übertragen von Speicherkanälen (IC-7110), mit automatischer Sicherung vorher und Kontrolllesen danach.
- **Updates** werden vor dem Start per SHA-256 geprüft.

## Grenzen der CAT-Schnittstelle
Manches lässt sich über CAT nicht übertragen:
- **CTCSS-Tonfrequenz und DCS-Code je Kanal** – nur der Ton-Modus wird übertragen.
- **Kanäle löschen** – ein geleerter Kanal wird beim Schreiben gemeldet und muss am Gerät gelöscht werden.
- QMB, Sprachspeicher und CW-Speichertexte.

Für ein vollständiges Abbild gibt es die SD-Karten-Sicherung am Gerät.

## Fehlerbehebung
**Keine Verbindung (Punkt bleibt grau oder rot):**
- USB-Kabel und Gerät eingeschaltet?
- Läuft ein anderes CAT-Programm (WSJT-X, Logbuch, ADMS)? Schließen oder dort den Port freigeben.
- Im Geräte-Manager prüfen, ob der Yaesu-Treiber zwei COM-Ports anlegt; im Dialog „Verbindung“ den „Enhanced COM Port“ wählen.
- Baudrate muss zu Menü 031 passen. Stoppbits 2 ausprobieren.

**WSJT-X oder fldigi findet den COM-Port nicht:** Im Live-Betrieb „Live pausieren“ drücken.

**Digital bleibt stumm:** Audioeingang „USB Audio CODEC“ gewählt? Was steht in der Statuszeile unter den Knöpfen? USB-Pegel am Gerät (DATA OUT LEVEL bzw. USB OUT LEVEL) zu niedrig?

**Klick auf DX-Meldung oder Sendung tut nichts:** Der Live-Betrieb muss laufen.

**KW-Hörplan lädt nicht:** Ohne Internet bleibt der beiliegende oder zuletzt geladene Plan aktiv. Später oben rechts ⟳ (Aktualisieren) drücken.

**Für Rückfragen:** Das Protokoll unten enthält alle Meldungen; bei Problemen hilft ein Auszug davon.

## Tastenkürzel und Maus
- **F1** – diese Hilfe, passend zum gerade offenen Reiter (im RTTY-Contest-Modus sendet F1 stattdessen CQ).
- **F1 bis F8, Strg + Enter** – nur im RTTY-Contest-Modus: Texte sofort senden, Kontakt ohne Sendung eintragen.
- **Strg+1** bis **Strg+9** und **Strg+0** für den zehnten – Reiter wechseln, in der Reihenfolge der Leiste.
- **Strg+F** – ins Suchfeld des Reiters springen, falls er eines hat.
- **Strg+L** oder **Klick auf die Frequenz** (Kopfanzeige) – Frequenz eingeben, **Enter** stellt ein.
- **Mausrad über einer Ziffer** (Kopfanzeige) – abstimmen.
- **Pfeiltasten ↑ ↓** im Frequenzfeld des Live-Reiters – um die Schrittweite abstimmen.
- **Strg+S** – Sicherung speichern.
- **Strg+O** – Sicherung öffnen.
- **Datei auf das Fenster ziehen** – Sicherung öffnen.
- **Doppelklick aufs S-Meter** – Ansicht wechseln.
- **Klick aufs NF-Spektrum** – ein/aus.
- **Mausrad auf einem Regler** – Wert ändern.
