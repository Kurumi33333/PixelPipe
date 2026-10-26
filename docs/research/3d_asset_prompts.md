# 3D 资产提示词（文生 3D 试验用）

用法：每条提示词 = 「通用风格块」+「该资产描述」+「通用负向」。英文效果通常更稳。先试 1–2 个（村舍、观测塔），看形体、面数、贴图是否可用，再批量。
工具无关（Meshy / Tripo / Hunyuan3D / Rodin 等都可），有「风格 / 面数 / PBR」选项时按下面的「工具设置」选。

## 通用风格块（每条都带）

```
Game-ready stylized low-poly 3D model for a warm, cozy fantasy village game (HD-2D style, viewed from a three-quarter top-down camera).
Clear, readable, sturdy geometric forms; chunky simple shapes with slightly exaggerated proportions; clean silhouette.
Hand-painted flat colours with only a few soft brush-stroke textures, simple light/shadow, no photorealism.
Warm, plain, lived-in palette (plaster, timber, thatch or slate, weathered stone), a faint hint of mystery only on ancient things.
Single object, centered, standing on its own base plane, front facing +Z, no ground, no scenery, no characters, no text, no logos.
Clean topology, around 1500-4000 triangles, one 512x512 texture, no transparency, no interior.
```

## 通用负向

```
photorealistic, realistic PBR scan, high-poly, noisy details, tiny ornaments, text, signs with letters, characters, people, animals, background, ground plane, cast shadows baked into the texture, glossy metal, neon colours, sci-fi, modern materials
```

## 工具设置建议

- 风格：Stylized / Low-poly / Hand-painted（不要 Realistic）。
- 面数：低到中（建筑 2k–4k 三角面）；输出 GLB / FBX；贴图 512–1024。
- 比例：出来后统一缩放，1 个单位 = 1 米，人高 1.8；一层楼约为人高的 1.7 倍。
- 导入 Unity 后用游戏里的像素材质 / 着色器重新贴图也可以，这里只要形体。

## 资产描述（接在通用风格块后面）

### 设定集里已有的建筑 / 地标

**1. 村舍 (env_cottage)**
```
A small village cottage: one storey plus a small attic, rough plaster walls with exposed timber beams, a steep thatched roof with a short brick chimney, a wooden front door with a little step, two small shuttered windows, a tiny flower box under one window.
```

**2. 学院 (env_academy)**
```
A grand academy building: a wide two-storey stone and plaster hall with a central bell tower, a pointed slate roof, arched windows in two rows, a broad stone staircase leading to a double wooden door, small side wings, a quiet scholarly feeling.
```

**3. 古代观测塔**
```
An ancient observatory tower built by an old vanished people: a tall round stone tower in four stacked tiers, each tier slightly narrower, weathered grey-green stone, a flat open top platform with a ring of carved stone pillars, narrow slit windows, one faint carved rune band around the middle, partly worn and mossy at the base, quietly mysterious.
```

**4. 回响祭坛 (env_echo_altar)**
```
An echo altar: a low round stone dais with three shallow steps, a waist-high stone pedestal in the centre carved with a ring of simple runes, four short standing stones around it leaning slightly, weathered and mossy, a faint sense of something ancient and unexplained.
```

**5. 古代星象仪**
```
An ancient orrery (star-chart instrument): a stone base with a thick central axis holding three nested bronze-coloured rings tilted at different angles, a small carved sphere in the middle, worn green patina, simple chunky shapes, no gears, no text.
```

### 已有套件拼出的地标（想替换成 AI 模型时试）

**6. 风车**
```
A stone-based plaster windmill: a round stone base, a tapering whitewashed tower, a conical wooden cap, four large wooden sail frames with cloth panels on a hub (sails as separate readable shapes), a small door and two small windows.
```

**7. 瞭望塔**
```
A four-storey stone lookout tower: square plan, slightly tapering walls, a timber balcony ring near the top, a slate-coloured pyramid roof, narrow windows, a wooden ladder-like staircase visible at one side.
```

**8. 遗迹拱门 / 残塔**
```
A ruined ancient stone archway: two thick pillars with a half-broken pointed arch, one side collapsed into a small pile of bricks at the foot, weathered stone, a little moss, simple chunky blocks.
```
```
A ruined two-storey stone tower: the top storey only half remains (the left half), open roof, loose bricks at the foot, weathered stone, narrow window slits.
```

**9. 城堡构件（分开出，便于拼装）**
```
A castle wall segment: a straight stone curtain wall with a crenellated top and a wooden walkway behind, 4 units long, plain stone blocks.
```
```
A round castle tower: a cylindrical 10-sided stone tower with arrow slits, crenellations and a slate-coloured conical roof, sturdy and simple.
```

### 地形小件（缺口，手册里写明还没有）

**10. 石阶**
```
A short straight stone staircase of five wide steps with low side walls, weathered grey stone, no railings.
```

**11. 岩石 / 崖面**
```
A chunky low-poly rock outcrop cluster: three large angular boulders of grey stone with flat tops, moss on the top faces, no ground.
```

## 试完之后看什么

1. 轮廓是否清楚、比例是否合理（门高约人高的 1.35 倍）。
2. 面数和贴图是否可进 Unity（导入后不破面、不透明）。
3. 贴图是否带烘焙阴影或高光（有就不能用，游戏里有真阴影）。
4. 四个方向看是否一致（尤其背面）。
