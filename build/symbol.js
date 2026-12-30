// Erzeugt assets/app.ico und assets/app.png aus assets/symbol/*.svg. Braucht Node und Playwright mit Chromium.
//   node build/symbol.js
// 16, 20, 24 und 32 Bildpunkte haben eigene, vereinfachte Zeichnungen, alles Größere kommt aus symbol-256.svg.
const fs = require('fs'), path = require('path');
const { chromium } = require('playwright');
const assets = path.join(__dirname, '..', 'assets');
const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
(async () => {
    const browser = await chromium.launch();
    const page = await browser.newPage({ viewport: { width: 256, height: 256 } });
    const images = [];
    for (const size of sizes) {
        const svg = fs.readFileSync(path.join(assets, 'symbol', `symbol-${size <= 32 ? size : 256}.svg`), 'utf8');
        await page.setContent(`<style>body{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${svg}`);
        const png = await page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
        if (size === 256) fs.writeFileSync(path.join(assets, 'app.png'), png);
        if (size >= 128) { images.push(png); continue; }
        // Kleine Größen als 32-Bit-BMP: das lesen alle Windows-Funktionen
        const rgba = await page.evaluate(async source => {
            const image = new Image(); image.src = source; await image.decode();
            const canvas = document.createElement('canvas'); canvas.width = image.width; canvas.height = image.height;
            const context = canvas.getContext('2d'); context.drawImage(image, 0, 0);
            return [...context.getImageData(0, 0, image.width, image.height).data];
        }, 'data:image/png;base64,' + png.toString('base64'));
        const maskRow = Math.ceil(size / 32) * 4, bmp = Buffer.alloc(40 + size * size * 4 + maskRow * size);
        bmp.writeUInt32LE(40, 0); bmp.writeInt32LE(size, 4); bmp.writeInt32LE(size * 2, 8); bmp.writeUInt16LE(1, 12); bmp.writeUInt16LE(32, 14);
        bmp.writeUInt32LE(size * size * 4 + maskRow * size, 20);
        for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
            const from = (y * size + x) * 4, row = size - 1 - y, to = 40 + (row * size + x) * 4;
            bmp[to] = rgba[from + 2]; bmp[to + 1] = rgba[from + 1]; bmp[to + 2] = rgba[from]; bmp[to + 3] = rgba[from + 3];
            if (rgba[from + 3] === 0) bmp[40 + size * size * 4 + row * maskRow + (x >> 3)] |= 128 >> (x & 7);
        }
        images.push(bmp);
    }
    await browser.close();
    const head = Buffer.alloc(6 + 16 * sizes.length);
    head.writeUInt16LE(1, 2); head.writeUInt16LE(sizes.length, 4);
    let offset = head.length;
    sizes.forEach((size, i) => {
        const at = 6 + 16 * i;
        head[at] = head[at + 1] = size & 255;
        head.writeUInt16LE(1, at + 4); head.writeUInt16LE(32, at + 6);
        head.writeUInt32LE(images[i].length, at + 8); head.writeUInt32LE(offset, at + 12);
        offset += images[i].length;
    });
    fs.writeFileSync(path.join(assets, 'app.ico'), Buffer.concat([head, ...images]));
})();
