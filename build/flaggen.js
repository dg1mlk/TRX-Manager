// Erzeugt src/Data/flaggen.png aus flag-icons (MIT, siehe THIRD-PARTY-NOTICES.txt). Braucht Node und Playwright mit Chromium.
//   npm pack flag-icons && tar xzf flag-icons-*.tgz
//   node build/flaggen.js package/flags/4x3
// Raster 26 × 26 Felder zu 22 × 16 Bildpunkten: Zeile = erster, Spalte = zweiter Buchstabe des ISO-Codes. Leeres Feld = keine Flagge.
const fs = require('fs'), path = require('path');
const { chromium } = require('playwright');
const root = path.join(__dirname, '..'), source = process.argv[2];
const codes = new Set(['UN']);
for (const line of fs.readFileSync(path.join(root, 'src/Data/laender.txt'), 'utf8').split(/\r?\n/))
    if (line && line[0] !== '#' && /^[A-Z]{2}$/.test(line.split('¦')[5])) codes.add(line.split('¦')[5]);
(async () => {
    const browser = await chromium.launch();
    const page = await browser.newPage({ viewport: { width: 572, height: 416 } });
    const cells = [...codes].sort().map(code => {
        const file = path.join(source, code.toLowerCase() + '.svg');
        if (!fs.existsSync(file)) { console.log('Keine Flagge: ' + code); return ''; }
        const image = 'data:image/svg+xml;base64,' + fs.readFileSync(file).toString('base64');
        return `<div style="position:absolute;left:${(code.charCodeAt(1) - 65) * 22}px;top:${(code.charCodeAt(0) - 65) * 16}px;width:22px;height:16px;border-radius:2px;overflow:hidden">` +
            `<img src="${image}" style="display:block;width:22px;height:16px"><div style="position:absolute;inset:0;border:1px solid rgba(128,128,128,.55);border-radius:2px"></div></div>`;
    });
    await page.setContent('<body style="margin:0">' + cells.join(''));
    await page.waitForFunction(() => [...document.images].every(i => i.complete));
    await page.screenshot({ path: path.join(root, 'src/Data/flaggen.png'), omitBackground: true });
    await browser.close();
    console.log(codes.size + ' Länder');
})();
