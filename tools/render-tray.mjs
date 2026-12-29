// Renders the menu bar icon of every app (macOS): branding/<id>/logo-tray.svg -> src/<App>/Assets/tray-macos.png, 44 x 44 px
// (22 pt at 2x) with the glyph at 82 % like in the other Thix and Mat apps. It writes nothing else: render-icons.js draws the
// icons in colour.
//
//   node tools/render-tray.mjs [folder of Matthix.Apps]      default: the sibling repository ../Matthix.Apps
//
// resvg comes from Matthix.Apps (tools/icon-system, "npm install" there): no browser.
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const catalog = path.resolve(process.argv[2] ?? path.join(root, '..', 'Matthix.Apps'));
const { Resvg } = createRequire(path.join(catalog, 'tools', 'icon-system', 'render.mjs'))('@resvg/resvg-js');

const size = 44;
const side = 256 / 0.82;
const margin = (side - 256) / 2;

for (const app of ['ThixWrite', 'ThixCalc', 'ThixShow', 'ThixContacts', 'ThixMail', 'ThixData']) {
  const source = fs.readFileSync(path.join(root, 'branding', app.toLowerCase(), 'logo-tray.svg'), 'utf8')
    .replace('viewBox="0 0 256 256"', `viewBox="${-margin} ${-margin} ${side} ${side}"`);
  const target = path.join(root, 'src', app, 'Assets', 'tray-macos.png');
  fs.writeFileSync(target, new Resvg(source, { fitTo: { mode: 'width', value: size } }).render().asPng());
  console.log(path.relative(root, target));
}
