# 3D 资产提示词 第三批：通用高频件 24 件（一次性生成）

目的：前两批是「地标」，小镇里真正出现次数最多的是围栏、树、石头、木箱这类小件。这一批只做通用件：不带地区特征，色板中性偏暖，任何地区都能摆；每件同时是后续「换色 / 换材质」的基础款。
第一批已有：木桶、木箱、栅栏、长椅、手推车、水槽、石拱门、柴堆棚。这一批不重复，补树木植被、地面、容器杂物、家具、围合构件。
用法：整段原样发给 3D 生成模型，风格块与技术块沿用第二批。

```
TASK
In ONE run, generate 24 separate game-ready 3D props for a cozy fantasy town, numbered 01-24. Deliver 24 individual GLB models plus one contact sheet (6 columns x 4 rows) with the same mid-grey backdrop, three-quarter top-down camera (about 35 degrees elevation, 45 degrees yaw) and soft light as the earlier batches, with the label "NN_中文名" under each tile. Match the look of the earlier village and Echo batches exactly.

These are GENERIC, HIGH-FREQUENCY props: they will be scattered hundreds of times across every region, so they must be neutral (no region-specific decoration), simple, readable from above, and cheap. Where an asset says "x3 variants", deliver 3 slightly different models in one tile (different shape and proportion, same material set) and name them NNa, NNb, NNc.

STYLE (every asset)
Stylized low-poly, warm and cozy fantasy, HD-2D look. Chunky readable shapes, bevelled edges, slightly exaggerated proportions, clean silhouette from above. Hand-painted flat colours with a few soft brush-stroke textures; visible plank lines on wood, simple block lines on stone. Warm and lived-in, never grim. Neutral palette: weathered oak brown, warm grey stone, straw yellow, leaf green, off-white cloth, a little rust iron. No strong region colours, no glow, no runes. Stone is warm weathered grey with a brown tint, never white or near-white, with darker rain-stained patches, chipped edges and a little moss.

SCALE AND TECHNICAL (every asset)
1 unit = 1 metre; a person is 1.8 m tall. Origin at bottom centre, front facing +Z. Each model stands on a separate thin square slab named "Plinth" (0.15 m thick, light grey stone) that can be deleted. Triangles 300-1200 per prop. One 512x512 hand-painted albedo texture per model (props of the same material family may share one atlas), no baked shadows, no transparency (leaves are solid chunky shapes), closed solid meshes, no people, no animals, no text.

THE 24 ASSETS

Plants
01_阔叶树 Broadleaf tree x3 variants, 5 to 7 m tall: thick short trunk, one big rounded cloud-like crown made of 4-6 chunky blobs, two greens.
02_针叶树 Conifer x3 variants, 5 to 8 m tall: three to four stacked chunky cone tiers, dark-green, short trunk, one variant slightly bent.
03_枯树 Dead tree, 4 m tall: bare twisted trunk with 4 thick branches, grey-brown, not spooky.
04_灌木丛 Bush x3 variants, 1 to 1.4 m: rounded leafy clump; one with small pale berries, one with small flowers, one plain.
05_花丛 Flower patch x3 variants, 1.2 m wide: low leaf base with chunky blossoms in white-yellow, soft pink, soft blue.
06_草丛 Grass tuft x3 variants, 0.6 m: five to seven thick blades, two greens.
07_树桩与原木 Stump and log set, 1.5 m: one cut stump with visible rings and one fallen log with a short broken branch.

Rocks and ground
08_岩石 Boulder x3 variants, 1 to 2.5 m: chunky faceted grey rocks, a little moss on top of one.
09_碎石堆 Small rock pile, 1.2 m: five stacked fist-to-head-sized stones.
10_泥土路块 Dirt path tile, 4x4 m, 0.1 m thick: packed brown earth with a few pebbles and two cart-track grooves; edges straight so tiles chain.
11_石板路块 Cobblestone path tile, 4x4 m, 0.1 m thick: irregular warm-grey stones with thin dark joins; edges straight so tiles chain.
12_石阶 Stone steps, 2 m wide, rising 1.2 m over 4 steps: chunky blocks, one worn corner.

Containers and goods
13_麻袋堆 Sack pile, 1.2 m: four straw-coloured sacks tied at the top, stacked as a small pyramid.
14_陶罐 Clay pot set x3 variants, 0.5 to 1 m: round-bellied pots in terracotta, one with a lid, one with two handles.
15_干草垛 Hay bale x2 variants: one round bale 1.4 m, one square bale 1 m, straw yellow with rope bands.
16_木桶堆 Barrel stack, 1.6 m: three barrels on their sides on the bottom, two upright on top, iron hoops.
17_木板条箱叠 Crate stack, 1.5 m: three open-topped wooden crates, one holding a few round vegetables (solid shapes).

Furniture and street items
18_圆木桌椅 Table and two stools, 1.6 m wide: round plank table, two chunky log stools.
19_告示牌 Signpost x3 variants, 2 m: wooden post with one, two or three blank arrow boards.
20_路灯 Street lamp, 3 m: wooden post, small iron arm, lantern box with warm yellow flat glass.
21_晾衣架 Drying rack, 2.5 m wide: two posts with a crossbar and three off-white cloth pieces hanging.
22_木篱笆段 Fence segment set, 3 m each: straight section, corner, and gate section; same plank style so they chain.
23_石矮墙段 Low stone wall set, 3 m each: straight section, corner, and end cap, warm grey blocks with a flat top.
24_木桥 Plank footbridge, 4 m long, 1.6 m wide: plank deck, two simple railings, two short stone footings; both ends flat so it can be rotated and stretched.

NEGATIVE (all assets)
photorealistic, realistic PBR scan, high-poly, noisy tiny details, text or letters, logos, people, animals, background scene, ground terrain beyond the plinth, baked shadows, glossy metal, neon colours, sci-fi, modern materials, skulls, spikes, horror styling, transparent textures, region-specific ornaments, glowing parts

AFTER GENERATING
Return a table: number, name, variant count, bounding size in metres, triangle count. Flag any asset whose size differs from the sizes above by more than 20%.
```

## 取舍说明

- 高频件的判断标准：一个小镇里会出现几十到几百次的东西（树、石、路、围合构件、杂物），所以多数给 2–3 个变体，避免整片重复。
- 第 10、11、22、23、24 是「可拼接」件，边缘要求直、两端一致，方便在 Unity 里铺路、围墙。
- 第一批已有的栅栏、木桶、木箱在这里又做了成套版本（22、16、17），因为第一批只有单件，没有转角和叠放。
- 色板刻意中性，后续要做地区版本时，只换纹理（沙都换砂岩色、赤角山换铁灰和赤陶色），不换模型。
