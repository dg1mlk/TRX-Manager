#!/usr/bin/env python3
"""Erzeugt src/Data/laender.txt und src/Data/zeitzonen.txt (nur für Entwickler, von Hand aufrufen).

  pip install babel geonamescache tzdata
  python3 build/laender-daten.py <cty.dat>

Quellen: cty.dat (Jim Reisert AD1C, country-files.com, MIT), Ländernamen aus Unicode CLDR (babel),
Städte mit Zeitzone von GeoNames (CC BY 4.0, über geonamescache), zone.tab der IANA-Zeitzonendatenbank (gemeinfrei).
"""
import datetime, importlib.resources, math, pathlib, re, sys
import geonamescache
from babel import Locale
from babel.core import get_global
from zoneinfo import ZoneInfo

OUT = pathlib.Path(__file__).resolve().parent.parent / 'src' / 'Data'
LANGS = ['de', 'en', 'fr', 'es', 'it']
NAMES = [Locale(l).territories for l in LANGS]

# Hauptpräfix in cty.dat → ISO-Code, wo der englische Name nicht von selbst passt. '-' = Zeitzone unbekannt.
ISO = {'1A': 'IT', '1S': '-', '3B6': 'MU', '3B9': 'MU', '3C0': 'GQ', '3D2': 'FJ', '3D2/c': 'FJ', '3D2/r': 'FJ', '3DA': 'SZ', '3Y/b': '-', '3Y/p': '-', '4U1I': 'CH', '4U1U': 'US',
 '4U1V': 'AT', '4W': 'TL', '9M2': 'MY', '9M6': 'MY', '9Q': 'CD', '9Y': 'TT', 'BS7': '-', 'BV9P': 'TW', 'C5': 'GM', 'CE0X': 'CL', 'CE0Y': 'CL', 'CE0Z': 'CL', 'CE9': '-', 'CT3': 'PT',
 'CU': 'PT', 'CY0': 'CA', 'CY9': 'CA', 'D4': 'CV', 'DL': 'DE', 'E4': 'PS', 'E5/n': 'CK', 'E5/s': 'CK', 'E7': 'BA', 'EA6': 'ES', 'EA8': 'ES', 'EA9': 'ES', 'FJ': 'BL', 'FK/c': 'NC', 'FO/a': 'PF', 'FO/c': '-',
 'FO/m': 'PF', 'FP': 'PM', 'FR': 'RE', 'FS': 'MF', 'FT/g': '-', 'FT/j': '-', 'FT/t': '-', 'FT/w': '-', 'FT/x': 'TF', 'FT/z': '-', 'FW': 'WF', 'G': 'GB', 'GI': 'GB', 'GM': 'GB', 'GM/s': 'GB', 'GW': 'GB',
 'H40': 'SB', 'HC8': 'EC', 'HK0/a': 'CO', 'HK0/m': 'CO', 'HL': 'KR', 'IG9': 'IT', 'IS': 'IT', 'IT9': 'IT', 'J6': 'LC', 'J8': 'VC', 'JD/m': 'JP', 'JD/o': 'JP', 'JW': 'SJ', 'JW/b': 'SJ', 'JX': 'SJ', 'KG4': '-',
 'KH0': 'MP', 'KH1': '-', 'KH3': '-', 'KH4': 'UM', 'KH5': '-', 'KH6': 'US', 'KH7K': '-', 'KH8/s': 'AS', 'KH9': 'UM', 'KL': 'US', 'KP1': '-', 'KP2': 'VI', 'KP5': 'PR', 'OH0': 'AX', 'OJ0': 'FI', 'OK': 'CZ', 'OM': 'SK',
 'P5': 'KP', 'PJ2': 'CW', 'PJ4': 'BQ', 'PJ5': 'BQ', 'PY0F': 'BR', 'PY0S': '-', 'PY0T': '-', 'R1FJ': '-', 'S9': 'ST', 'SV/a': 'GR', 'SV5': 'GR', 'SV9': 'GR', 'T30': 'KI', 'T31': 'KI', 'T32': 'KI', 'T33': 'KI',
 'TA': 'TR', 'TA1': 'TR', 'TI9': 'CR', 'TK': 'FR', 'TN': 'CG', 'TU': 'CI', 'UA': 'RU', 'UA2': 'RU', 'UA9': 'RU', 'V2': 'AG', 'V4': 'KN', 'V8': 'BN', 'VK0H': '-', 'VK0M': 'AU', 'VK9C': 'CC', 'VK9L': 'AU', 'VK9M': '-',
 'VK9N': 'NF', 'VK9W': '-', 'VK9X': 'CX', 'VP2V': 'VG', 'VP5': 'TC', 'VP6': 'PN', 'VP6/d': '-', 'VP8/g': 'GS', 'VP8/h': '-', 'VP8/o': '-', 'VP8/s': 'GS', 'VQ9': 'IO', 'VR': 'HK', 'VU4': 'IN', 'VU7': 'IN', 'XF4': 'MX',
 'XX9': 'MO', 'XZ': 'MM', 'YV0': 'VE', 'Z6': 'XK', 'Z8': 'SS', 'ZC4': 'CY', 'ZD7': 'SH', 'ZD8': 'SH', 'ZD9': 'SH', 'ZK3': 'TK', 'ZL7': 'NZ', 'ZL8': '-', 'ZL9': '-', 'ZS8': '-', 'HV': 'VA', 'J5': 'GW'}
# Landesteile, die Funkamateure einzeln zählen. Alles andere mit gemeinsamem ISO-Code: „Land (englischer Name aus cty.dat)“.
OWN = {
 'G': ('England', 'England', 'Angleterre', 'Inglaterra', 'Inghilterra'), 'GM': ('Schottland', 'Scotland', 'Écosse', 'Escocia', 'Scozia'), 'GM/s': ('Shetlandinseln', 'Shetland Islands', 'Îles Shetland', 'Islas Shetland', 'Isole Shetland'),
 'GW': ('Wales', 'Wales', 'Pays de Galles', 'Gales', 'Galles'), 'GI': ('Nordirland', 'Northern Ireland', 'Irlande du Nord', 'Irlanda del Norte', 'Irlanda del Nord'),
 'EA6': ('Balearen', 'Balearic Islands', 'Baléares', 'Islas Baleares', 'Baleari'), 'EA8': ('Kanarische Inseln', 'Canary Islands', 'Îles Canaries', 'Islas Canarias', 'Isole Canarie'), 'EA9': ('Ceuta und Melilla', 'Ceuta & Melilla', 'Ceuta et Melilla', 'Ceuta y Melilla', 'Ceuta e Melilla'),
 'CT3': ('Madeira', 'Madeira', 'Madère', 'Madeira', 'Madera'), 'CU': ('Azoren', 'Azores', 'Açores', 'Azores', 'Azzorre'), 'IS': ('Sardinien', 'Sardinia', 'Sardaigne', 'Cerdeña', 'Sardegna'), 'IT9': ('Sizilien', 'Sicily', 'Sicile', 'Sicilia', 'Sicilia'),
 'TK': ('Korsika', 'Corsica', 'Corse', 'Córcega', 'Corsica'), 'SV9': ('Kreta', 'Crete', 'Crète', 'Creta', 'Creta'), 'SV5': ('Dodekanes', 'Dodecanese', 'Dodécanèse', 'Dodecaneso', 'Dodecaneso'),
 'KH6': ('Hawaii', 'Hawaii', 'Hawaï', 'Hawái', 'Hawaii'), 'KL': ('Alaska', 'Alaska', 'Alaska', 'Alaska', 'Alaska'), 'CE9': ('Antarktis', 'Antarctica', 'Antarctique', 'Antártida', 'Antartide'),
 'JW': ('Spitzbergen', 'Svalbard', 'Svalbard', 'Svalbard', 'Svalbard'), 'JX': ('Jan Mayen',) * 5, 'CE0Y': ('Osterinsel', 'Easter Island', 'Île de Pâques', 'Isla de Pascua', 'Isola di Pasqua'),
 'HC8': ('Galápagosinseln', 'Galapagos Islands', 'Îles Galápagos', 'Islas Galápagos', 'Isole Galápagos'), 'UA2': ('Russland (Kaliningrad)', 'Russia (Kaliningrad)', 'Russie (Kaliningrad)', 'Rusia (Kaliningrado)', 'Russia (Kaliningrad)'),
 'VK9L': ('Lord-Howe-Insel', 'Lord Howe Island', 'Île Lord Howe', 'Isla Lord Howe', 'Isola Lord Howe'), 'ZL7': ('Chathaminseln', 'Chatham Islands', 'Îles Chatham', 'Islas Chatham', 'Isole Chatham'),
 'ZD8': ('Ascension', 'Ascension', "Île de l'Ascension", 'Ascensión', 'Ascensione'), 'ZD9': ('Tristan da Cunha',) * 5, 'ZD7': ('St. Helena', 'St. Helena', 'Sainte-Hélène', 'Santa Elena', "Sant'Elena"),
 '4U1U': ('Vereinte Nationen (New York)', 'United Nations (New York)', 'Nations unies (New York)', 'Naciones Unidas (Nueva York)', 'Nazioni Unite (New York)'), '4U1I': ('ITU (Genf)', 'ITU (Geneva)', 'UIT (Genève)', 'UIT (Ginebra)', 'UIT (Ginevra)'),
 'VR': ('Hongkong', 'Hong Kong', 'Hong Kong', 'Hong Kong', 'Hong Kong'), 'XX9': ('Macau', 'Macao', 'Macao', 'Macao', 'Macao'), 'E4': ('Palästina', 'Palestine', 'Palestine', 'Palestina', 'Palestina'),
 'VQ9': ('Chagosinseln', 'Chagos Islands', 'Îles Chagos', 'Islas Chagos', 'Isole Chagos'), 'PJ4': ('Bonaire',) * 5, 'PJ5': ('Saba und St. Eustatius', 'Saba & St. Eustatius', 'Saba et Saint-Eustache', 'Saba y San Eustaquio', 'Saba e Sint Eustatius'),
 'VP8/g': ('Südgeorgien', 'South Georgia', 'Géorgie du Sud', 'Georgia del Sur', 'Georgia del Sud'), 'VP8/s': ('Südliche Sandwichinseln', 'South Sandwich Islands', 'Îles Sandwich du Sud', 'Islas Sandwich del Sur', 'Isole Sandwich Australi'),
 'KH4': ('Midwayinseln', 'Midway Island', 'Îles Midway', 'Islas Midway', 'Isole Midway'), 'KH9': ('Wake',) * 5, 'JW/b': ('Bäreninsel', 'Bear Island', "Île aux Ours", 'Isla del Oso', 'Isola degli Orsi'), 'OJ0': ('Market Reef',) * 5,
 'K': ('USA', 'USA', 'États-Unis', 'EE. UU.', 'Stati Uniti'), 'A6': ('Ver. Arab. Emirate', 'United Arab Emirates', 'Émirats arabes unis', 'Emiratos Árabes Unidos', 'Emirati Arabi Uniti'),
 '1A': ('Malteserorden', 'Order of Malta', 'Ordre de Malte', 'Orden de Malta', 'Ordine di Malta')}
PLAIN = {'9M2', '9M6', 'TA', 'TA1', 'UA', 'UA9', '4U1V', 'IG9', '3D2', 'E5/s'}  # nur der Ländername

def entities(path):
    text = open(path, encoding='latin-1').read()
    for block in text.split(';'):
        lines = block.strip()
        if not lines: continue
        head = [f.strip() for f in lines.split(':')[:8]]
        aliases = [re.sub(r'[(\[<{~].*', '', a.strip()) for a in lines.split(':', 8)[8].split(',')]
        yield head[0], head[7].lstrip('*'), [a for a in aliases if a and not a.startswith('=')], [a[1:] for a in aliases if a.startswith('=') and not a.startswith('=VER')]

def iso_of(name, prefix):
    if prefix in ISO: return ISO[prefix]
    plain = lambda s: re.sub(r'[^a-z]', '', s.lower().replace('&', 'and').replace('st.', 'saint').replace('islands', '').replace('island', '').replace('the ', ''))
    hits = [c for c, n in NAMES[1].items() if len(c) == 2 and c.isalpha() and plain(n) == plain(name)]
    if len(hits) != 1: raise SystemExit(f'ISO-Code fehlt: {prefix} {name} {hits}')
    return hits[0]

def countries(path):
    rows, prefixes, exact = {}, {}, {}
    for name, main, pre, calls in entities(path):
        iso = iso_of(name, main)
        if main in OWN: names = OWN[main]
        elif iso == '-': names = (name,) * 5
        elif main in ISO and main not in PLAIN and sum(1 for v in ISO.values() if v == iso) > 0 and main in SHARED: names = tuple(f'{n[iso]} ({name})' for n in NAMES)
        else: names = tuple(n[iso] for n in NAMES)
        rows.setdefault((names, iso), None)
        for p in pre: prefixes[p] = (names, iso)
        for c in calls: exact[c] = (names, iso)
    def by_prefix(call):
        call = max(call.split('/'), key=len)  # Zusätze wie /P oder /LH ändern das Land nicht
        return next((prefixes[call[:n]] for n in range(len(call), 0, -1) if call[:n] in prefixes), None)
    exact = {c: k for c, k in exact.items() if by_prefix(c) != k}
    # Längere Präfixe, die nichts ändern (in cty.dat nur wegen der CQ-Zonen), weglassen
    for p in sorted(prefixes, key=len, reverse=True):
        shorter = next((prefixes[p[:n]] for n in range(len(p) - 1, 0, -1) if p[:n] in prefixes), None)
        if shorter == prefixes[p]: del prefixes[p]
    out = ['# Rufzeichen → Land: de¦en¦fr¦es¦it¦ISO¦Präfixe¦einzelne Rufzeichen. Erzeugt mit build/laender-daten.py, nicht von Hand ändern.',
           '# Zuordnung aus cty.dat, Copyright 1994- Jim Reisert AD1C, country-files.com (MIT). Stand der Datei: ' + re.search(r'=VER(\d{8})', open(path, encoding='latin-1').read()).group(1)]
    for key in rows:
        out.append('¦'.join([*key[0], key[1], ' '.join(sorted(p for p in prefixes if prefixes[p] == key)), ' '.join(sorted(c for c in exact if exact[c] == key))]))
    return out, {k[1] for k in rows}

# Hauptpräfixe, deren Name den Landesteil nennen muss
SHARED = {'3B6', '3B9', '3C0', '3D2/c', '3D2/r', 'BV9P', 'CE0X', 'CE0Z', 'CY0', 'CY9', 'E5/n', 'FK/c', 'FO/a', 'FO/m', 'H40', 'HK0/a', 'HK0/m', 'JD/m', 'JD/o', 'JW/b', 'KH4', 'KH9', 'KH8/s', 'KP5', 'OJ0', 'PJ4', 'PJ5',
          'PY0F', 'SV/a', 'T30', 'T31', 'T32', 'T33', 'TI9', 'VK0M', 'VP8/s', 'VU4', 'VU7', 'XF4', 'YV0', 'ZC4'}

def km(a, b):
    p1, p2, d = math.radians(a[0]), math.radians(b[0]), math.radians(b[1] - a[1])
    h = math.sin((p2 - p1) / 2) ** 2 + math.cos(p1) * math.cos(p2) * math.sin(d / 2) ** 2
    return 12742 * math.asin(math.sqrt(h))

def zones(wanted):
    times = [datetime.datetime(2026, 1, 1, tzinfo=datetime.timezone.utc) + datetime.timedelta(hours=h) for h in range(0, 8766 * 3, 6)]
    rules = {}
    def rule(z):
        if z not in rules: rules[z] = tuple(t.astimezone(ZoneInfo(z)).utcoffset() for t in times)
        return rules[z]
    points = {}
    for line in importlib.resources.files('tzdata').joinpath('zoneinfo/zone.tab').read_text().splitlines():
        if line.startswith('#'): continue
        iso, pos, zone = line.split('\t')[:3]
        m = re.fullmatch(r'([+-])(\d\d)(\d\d)(\d\d)?([+-])(\d{3})(\d\d)(\d\d)?', pos)
        deg = lambda s, d, mi, se: (1 if s == '+' else -1) * (int(d) + int(mi) / 60 + int(se or 0) / 3600)
        points.setdefault(iso, []).append((deg(*m.groups()[:4]), deg(*m.groups()[4:]), zone))
    points['XK'] = [(42.67, 21.17, 'Europe/Belgrade')]
    points['CN'] = [(31.2, 121.5, 'Asia/Shanghai')]  # amtliche Zeit im ganzen Land
    points['PS'] = [(31.5, 35.1, 'Asia/Hebron')]  # Gaza weicht nur an einzelnen Umstellungstagen ab
    # GeoNames nennt an Grenzen vereinzelt die Zone des Nachbarlands: nur Zonen, die zone.tab dem Land zuordnet
    own = {iso: {rule(z) for _, _, z in p} for iso, p in points.items()}
    for c in geonamescache.GeonamesCache(min_city_population=5000).get_cities().values():
        if c['countrycode'] in points and c['countrycode'] not in ('CN', 'PS') and c['timezone'] and rule(c['timezone']) in own[c['countrycode']]: points[c['countrycode']].append((c['latitude'], c['longitude'], c['timezone']))
    # Windows-Name mit denselben Regeln, für Windows ohne ICU
    windows = {}
    for name, zone in get_global('windows_zone_mapping').items(): windows.setdefault(rule(zone), name)
    named = {zone: name for name, zone in get_global('windows_zone_mapping').items()}
    both = lambda z: z + '¦' + named.get(z, windows.get(rule(z), ''))
    out = ['# Zeitzonen je Land (ISO¦Zone¦Windows-Name¦Orte als Breite,Länge); ohne Orte gilt die Zone im ganzen Land. Erzeugt mit build/laender-daten.py, nicht von Hand ändern.',
           '# Orte: GeoNames (geonames.org), CC BY 4.0, ausgedünnt; Zonen: IANA-Zeitzonendatenbank (gemeinfrei).']
    for iso in sorted(wanted - {'-'}):
        if iso not in points: raise SystemExit('Zeitzone fehlt: ' + iso)
        first = {}
        full = [(la, lo, first.setdefault(rule(z), z)) for la, lo, z in points[iso]]
        if len(first) == 1: out.append(f'{iso}¦{both(full[0][2])}'); continue
        # Ein Ort je 0,25°-Feld und Zone; im Inneren einer Zone genügt ein grobes Raster
        fine = {}
        for p in full: fine.setdefault((round(p[0] * 4), round(p[1] * 4), p[2]), p)
        fine = list(fine.values())
        keep, coarse = [], set()
        for p in fine:
            border = min((km(p, q) for q in fine if q[2] != p[2]), default=9e9)
            cell = (round(p[0] / 1.5), round(p[1] / 1.5), p[2])
            if border < 120 or cell not in coarse: keep.append(p); coarse.add(cell)
        nearest = lambda pts, a: min(pts, key=lambda q: km(a, q))[2]
        sample = full[::max(1, len(full) // 400)]
        wrong = sum(nearest(keep, p) != p[2] for p in sample)
        print(iso, len(first), 'Zonen', len(full), '→', len(keep), 'Orte, falsch', wrong, 'von', len(sample))
        for z in first.values(): out.append(f'{iso}¦{both(z)}¦' + ' '.join(f'{p[0]:.2f},{p[1]:.2f}' for p in keep if p[2] == z))
    return out

rows, isos = countries(sys.argv[1])
(OUT / 'laender.txt').write_text('\n'.join(rows) + '\n', encoding='utf-8', newline='\n')
(OUT / 'zeitzonen.txt').write_text('\n'.join(zones(isos)) + '\n', encoding='utf-8', newline='\n')
