// Builds the app icon from the SVG sources in assets/icon:
//   src/PcCleaner.App/app.ico  (16-256 px; 16/20/24 from the simplified small SVG)
//   ui/public/logo.svg         (the main SVG, for the UI)
// Run with `npm --prefix ui run icon`. Intermediate PNGs go to ui/.icon-tmp/ (git-ignored) for inspection.
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { Resvg } from '@resvg/resvg-js';
import pngToIco from 'png-to-ico';

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '../..');
const mainSvg = resolve(root, 'assets/icon/pc-cleaner.svg');
const smallSvg = resolve(root, 'assets/icon/pc-cleaner-small.svg');
const tmpDir = resolve(root, 'ui/.icon-tmp');

const SMALL_SIZES = [16, 20, 24];
const MAIN_SIZES = [32, 40, 48, 64, 128, 256];

function render(svgPath, size) {
  const resvg = new Resvg(readFileSync(svgPath, 'utf8'), { fitTo: { mode: 'width', value: size } });
  const png = resvg.render().asPng();
  writeFileSync(resolve(tmpDir, `icon-${size}.png`), png);
  return png;
}

mkdirSync(tmpDir, { recursive: true });
const pngs = [
  ...SMALL_SIZES.map((size) => render(smallSvg, size)),
  ...MAIN_SIZES.map((size) => render(mainSvg, size)),
];

writeFileSync(resolve(root, 'src/PcCleaner.App/app.ico'), await pngToIco(pngs));
copyFileSync(mainSvg, resolve(root, 'ui/public/logo.svg'));
console.log(`app.ico: ${pngs.length} images (${[...SMALL_SIZES, ...MAIN_SIZES].join(', ')} px); logo.svg copied.`);
