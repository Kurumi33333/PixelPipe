# 3D 资产提示词 第二批：异界回响特色 24 件（一次性生成）

目的：第一批（24 件欧式乡村）风格合格但题材偏泛（见 HANDBOOK §60）。这一批按世界观设定集 v0.7 的六个地区 + 回响现象，补有辨识度的建筑和地标。
用法：下面整段原样发给 3D 生成模型，一次出 24 个。通用风格沿用 `3d_asset_prompts.md` 的风格块。

```
TASK
In ONE run, generate a batch of 24 separate game-ready 3D assets (buildings and props) for the fantasy world "Echo" (异界回响), numbered 01-24. Do not stop early and do not merge them into a scene: deliver 24 individual models (GLB) plus one contact sheet (6 columns x 4 rows). On the contact sheet use the same mid-grey backdrop, the same three-quarter top-down camera (about 35 degrees elevation, 45 degrees yaw) and the same soft light for every tile, with the label "NN_中文名" under each tile, exactly like the previous batch of village assets. If the previous batch is available, match its look.

STYLE (every asset)
Game-ready stylized low-poly, warm and cozy fantasy, HD-2D look, viewed from a three-quarter top-down camera. Chunky readable shapes, bevelled edges, slightly exaggerated proportions, clean silhouette from above. Hand-painted flat colours with only a few soft brush-stroke textures; visible plank lines on wood, simple block lines on stone, three grooves on roofs. Same level of detail across the whole batch. Warm, lived-in, never grim: no skulls, no spikes, no sci-fi, no photorealism. Anything "echo"-related (rings, crystals, lamps) glows only softly, in flat pale aqua, as a small part of the model.

SCALE AND TECHNICAL (every asset)
1 unit = 1 metre; a person is 1.8 m tall, a door is about 2.2 m high. Sizes are given per asset. Origin at the bottom centre, front facing +Z. Each model stands on its own thin separate slab named "Plinth" (square, 0.15 m thick, light grey stone, same style for all), so the plinth can be deleted without touching the model; the model itself must not need it. Triangles: props 800-2000, buildings 2000-5000. One 512x512 hand-painted albedo texture per model, no baked shadows or lighting, no transparency (glass and glow are flat opaque colours), no interior, closed solid meshes, no people, no animals, no text or letters anywhere (signs and banners stay blank, runes are simple geometric lines).

MATERIAL PALETTES BY REGION
- Misty Lamp Valley 雾灯谷: cream plaster, dark oak timber, straw-gold thatch or slate-blue roofs, brass and pale warm-yellow lamp glass.
- Stone Capital 石城王都: pale limestone, slate-blue roofs, brick-red trim, deep sea-blue cloth.
- Desert Merchant City 异域沙都: ochre sandstone, warm clay domes, sun-faded cream cloth with terracotta and teal stripes, dark wood, turquoise water.
- Mossbell Forest 鸣苔森林: amber bark, moss green, mossy grey stone, woven reed thatch, teal accents, bronze with green patina.
- Red Horn Mountains 赤角山国: terracotta roof tiles, iron-grey stone and dark iron, crimson cloth, deep indigo trim.
- Pale Moon Domain 幽月魔域: night-blue slate, purple-black stone, silver-gold trim, dark red accents, soft violet lantern glow (elegant, not evil).
- Echo phenomena 回响: weathered grey-green stone, a little brass, small areas of soft pale-aqua glow.

THE 24 ASSETS

Misty Lamp Valley
01_雾灯柱 Fog-lamp post, 3.2 m tall: dark oak post on a round stone collar, a curved iron bracket holding a chunky lantern box with pale warm-yellow glass (the only glowing part), small slate cap on the lantern.
02_雾灯谷风车 Windmill, 9 m tall, sails span 8 m: round stone base 3.5 m diameter, tapering whitewashed plaster tower, straw-gold conical wooden cap, four chunky timber sail frames with cream cloth panels, small arched door, two small windows, a sack-hoist beam under the cap.
03_旅舍 Wayfarer's inn, 8x6 m, two storeys: cream plaster with dark timber frame, slate-blue roof with two chimneys, big arched door with a hanging lantern, a blank wooden sign on an iron bracket, a small open stable lean-to on one side with a hay bale.
04_古道入口标石 Old-road gate stones, 2.4 m tall: two standing stones leaning slightly inward with a flat lintel stone across the top forming a 1.6 m wide open doorway; one ring-shaped groove on the lintel; moss on top, darker rain-stained patches.

Stone Capital
05_学院星象圆顶楼 Academy star-dome hall, 9 m wide, 11 m tall: pale limestone round drum with two rows of arched windows, a slate-blue hemispherical dome with one vertical open slit and a brass rim ring, a small portico with four columns and five steps.
06_公共魔法水泉 Public arcane fountain, 3 m diameter, 3 m tall: round limestone basin with flat light-blue water, a central pillar, three small pale-aqua discs hovering one above another over the pillar, a simple carved band around the basin.
07_冒险者公会 Adventurers' guild hall, 10x7 m, two storeys: stone ground floor, timber upper floor, deep sea-blue roof with brick-red trim, wide front porch, a large blank sea-blue banner hanging from the gable, a blank notice board in front with a few paper rectangles.
08_石城城门楼 Gatehouse, 8 m wide, 7 m tall: two squat round towers with slate-blue cone roofs joined by an arched passage 3 m wide, crenellated top, a raised wooden portcullis grille, two plain blue banners.

Desert Merchant City
09_圆顶民居 Dome house, 6x6 m, 4.5 m tall: ochre sandstone cube, warm clay dome, flat terrace with a low parapet, arched teal door, one small round window, short timber beam ends sticking out of the wall.
10_商队凉棚 Caravan pavilion, 7x5 m, 3.5 m tall: four timber posts, a sagging cream canopy with terracotta and teal stripes, a few stacked cargo sacks and one large water jar underneath, a low wooden hitching rail along one side.
11_绿洲井台 Oasis well, 5 m tall: round sandstone well curb 2.4 m diameter with a wooden pulley frame, rope and bucket, a small turquoise pool edge, one date palm beside it with seven chunky drooping fronds.

Mossbell Forest
12_树桩屋 Stump house, 4 m tall, 3 m diameter: a giant hollowed tree stump with amber bark, an arched door and two round windows, a woven reed roof cap, a spiral wooden stair with rope railing around the outside, moss patches, a teal curtain in the door.
13_鸣苔钟架 Mossbell frame, 4 m tall: a free-standing timber beam on two mossy stone pillars, a big bronze bell with green patina hanging from it, a pull rope, moss growing over the timber.
14_失落石门 Lost stone gate, 4 m tall, 3.5 m wide: a free-standing round moon-gate ring made of fitted stone blocks on two short stone feet, overgrown with vines and moss, a few concentric lines carved on one face, the opening completely empty.

Red Horn Mountains
15_鬼人锻坊 Oni forge workshop, 8x6 m, on a stepped stone terrace: iron-grey stone walls, terracotta-red tiled roof with upswept eave ends, a big iron-grey chimney, an open front with a stone anvil block and a bellows, crimson cloth hanging under the eaves, a small stack of iron ingots, indigo trim.
16_崖道栈桥段 Cliff-path walkway segment, 4x1.8 m, modular: dark timber planks on iron-grey stone brackets, a rope-and-post railing on one side with crimson cloth strips, both ends flat and identical so segments can be chained.
17_山国祭所门 Shrine gate, 4.5 m tall, 5 m wide: two crimson pillars on stone footings, a double crossbeam whose ends curve upward like horns (not a copy of a Japanese torii), a small clay-tile roof on the top beam, an indigo rope with blank paper strips, a small stone lantern on each side.

Pale Moon Domain
18_魔族尖塔 Spire tower, 12 m tall: slender tapering octagonal tower of purple-black stone with silver-gold bands, night-blue slate pointed roof with a crescent-moon finial, tall narrow arched windows in soft violet glow, a small balcony with a silver rail at two thirds height.
19_夜市摊 Night market stall, 3x2.5 m, 3 m tall: dark violet wooden counter, a night-blue canopy with a scalloped crescent-shaped edge, three round hanging lanterns in soft violet-pink glow, shelves with small jars and bread loaves, one stool.
20_古术藏书圆塔 Archive tower, 6 m diameter, 8 m tall: a squat round tower of thick dark stone, one silver-gold band of simple geometric runes, a heavy arched door with a crescent knocker, a spiral of narrow slit windows, a large upright open silver ring standing on the flat roof.

Echo phenomena
21_悬浮碎岩 Floating rock cluster, 3 m tall: three flat-topped grey-green stone slabs (1.2 to 2.5 m wide) hovering one above another with 0.3 to 0.6 m gaps and no support, grass on the top slab, small roots hanging under it, faint pale-aqua edges.
22_错时石钟柱 Misaligned clock pillar, 3.5 m tall: a stone pillar with two clock faces at different heights on opposite sides showing different times, tick marks only (no numerals), the upper half rotated about 15 degrees against the lower half, the break joined by a brass band.
23_回响环门 Echo ring gate, 4 m tall: a thick standing stone ring on two flat stone feet with concentric lines and twelve notches, a thin pale-aqua glowing ring floating inside it (a ring, not a filled disc), two low steps in front.
24_共鸣晶簇 Resonance crystal outcrop, 2.5 m tall: a mossy grey stone mound with seven chunky faceted crystals 0.8 to 2 m tall, coloured from pale aqua to lavender, flat soft glow.

NEGATIVE (all assets)
photorealistic, realistic PBR scan, high-poly, noisy tiny details, text or letters, logos, people, animals, background scene, ground terrain, baked shadows, glossy metal, neon colours, sci-fi, modern materials, skulls, spikes, evil or horror styling, interiors, transparent textures

AFTER GENERATING
Return a table with, for each of the 24: number, name, bounding size in metres, triangle count. Flag any asset whose size differs from the sizes above by more than 20%.
```

## 取舍说明

- 六个地区各 3–4 件，加 4 件回响现象，共 24 件；没有重复第一批已有的房屋、木桶、围栏等通用件。
- 设定集里的地区和支系大多标注「扩展提案」，不是正史；这批只取其画面意象（风车、鸣苔钟声、古锻炉、倒影与悬浮地貌、星象），不涉及正史设定。
- 「回响」的发光色统一用淡青色，是本批的选择，设定集没有规定回响的颜色；画风文本里也没有固定色板（§58）。
