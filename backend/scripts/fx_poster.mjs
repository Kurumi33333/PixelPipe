// Render one representative stock frame without materializing an animation sheet.
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const [root, id] = process.argv.slice(2);
const load = (path) => import(pathToFileURL(join(root, path)).href);
const [{ loadEffect }, { createFrame, createFx, composite }, { encodePNG }] = await Promise.all([
  load("tools/lib/fxlib.mjs"),
  load("src/core/index.js"),
  load("tools/lib/png.mjs"),
]);
const { mod, meta } = await loadEffect(id);
const [width, height] = meta.size;
const [x, y] = meta.origin;
const frame = createFrame(width, height);
const effect = createFx(mod, { x, y });
effect.update(meta.duration * 0.3);
effect.draw(frame);
const pixels = composite(frame, new Uint8ClampedArray(width * height * 4));
process.stdout.write(encodePNG(width, height, pixels));
