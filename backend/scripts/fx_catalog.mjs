// Dump the pixelfx catalog as JSON for the workbench's effect library (handbook §481).
//   node fx_catalog.mjs <pixelfx checkout> [custom]
// Without the second argument: the stock effects only (the `custom` folder is left out). With `custom`: only that folder, the project's own
// effects, and a failing one is reported in `broken` instead of being left out silently.
// Prints { categories: [{id, name, blurb}], palettes: {name: [hex...]}, effects: [{id, category, name, desc, tags, size, origin, duration, loop, fps, actor, palette}] }.
import { pathToFileURL } from "node:url";
import { join } from "node:path";

const root = process.argv[2], only = process.argv[3];
if (!root) { console.error("usage: node fx_catalog.mjs <pixelfx checkout>"); process.exit(2); }
const load = (p) => import(pathToFileURL(join(root, p)).href);
const { allIds, loadEffect } = await load("tools/lib/fxlib.mjs");
const { categories } = await load("src/fx/categories.js");
const { PAL } = await load("src/core/color.js");

const effects = [], broken = [];
for (const id of allIds().filter((i) => (only ? i.startsWith(only + "/") : !i.startsWith("custom/")))) {
  try {
    const m = (await loadEffect(id)).meta;
    effects.push({
      id, category: id.split("/")[0], name: m.name, desc: m.desc, tags: m.tags ?? [], size: m.size, origin: m.origin,
      duration: m.duration, loop: !!m.loop, fps: m.fps ?? 30, actor: !!m.actor, palette: m.options?.palette ?? null,
    });
  } catch (e) { broken.push({ id, error: String(e.message ?? e).split(String.fromCharCode(10))[0] }); }
}
const order = new Map(categories.map((c, i) => [c.id, i]));
effects.sort((a, b) => (order.get(a.category) ?? 99) - (order.get(b.category) ?? 99) || a.id.localeCompare(b.id));
process.stdout.write(JSON.stringify({ categories, palettes: PAL, effects, broken }));
