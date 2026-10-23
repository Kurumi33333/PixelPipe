"""Create the first environment props (trees, houses) as env_prop characters and draw them with Codex.

    cd backend && .venv/Scripts/python ../projects/echo/scripts_env_props.py [draws_per_prop=2]

Runs the global generation queue in this process and waits until every draw is converted.
"""
import sys
import time

sys.path.insert(0, "backend")
from pixelpipe.workbench import get_workbench, queue_size  # noqa: E402

PROPS = [
    dict(id="env_oak", name="橡树", idea="a broad leafy oak tree",
         description="a broad round-crowned deciduous oak tree with a thick brown trunk and visible roots; the crown is built from clumped leaf masses in 3 greens (yellow-green highlights, mid green, dark teal-green shadow); a few lighter leaf clusters on the sunlit upper left",
         key_features=["round clumpy crown", "thick brown trunk"], forbidden=["fruit", "birds", "grass patch", "ground shadow"]),
    dict(id="env_pine", name="云杉", idea="a tall teal spruce tree",
         description="a tall conical evergreen spruce with layered drooping boughs in blue-green and dark teal, a short dark brown trunk visible at the base; lighter blue-green tips on the sunlit side",
         key_features=["layered conical boughs", "blue-green colour"], forbidden=["snow", "birds", "grass patch", "ground shadow"]),
    dict(id="env_cottage", name="村舍", idea="a small village cottage",
         description="a small cosy village cottage with a steep orange-red clay-tile gable roof, a stone chimney, cream plaster walls with dark brown half-timber beams, a wooden arched door, two small shuttered windows, a little flower box; slightly worn, fairytale fantasy RPG style",
         key_features=["orange tile roof", "half-timbered cream walls", "wooden door"], forbidden=["people", "smoke", "garden fence", "ground shadow"]),
    dict(id="env_tavern", name="酒馆", idea="a two-storey village tavern",
         description="a two-storey fantasy village tavern with a dark red-brown tiled roof, a stone ground floor and a half-timbered upper floor with warm lit windows, a wooden hanging sign on an iron bracket, a wide wooden door with a small awning, a stone chimney; fairytale fantasy RPG style",
         key_features=["hanging sign", "two storeys", "warm windows"], forbidden=["people", "smoke", "barrels outside", "ground shadow"]),
]

# batch 2 -> Unity prop names (see UNITY_NAME)
PROPS2 = [
    dict(id="env_house_large", name="大屋", idea="a large village house",
         description="a large two-storey village house with a steep orange-brown clay-tile gable roof with a dormer window, cream plaster walls with dark brown half-timber beams, a wooden front door with a small porch roof, shuttered windows, a stone chimney; fairytale fantasy RPG style",
         key_features=["tile roof with dormer", "half-timbered walls"], forbidden=["people", "smoke", "ground shadow"]),
    dict(id="env_farmhouse", name="农舍", idea="a farmhouse",
         description="a wide low farmhouse with a mossy thatched-and-tile roof in warm brown, whitewashed walls with a wooden lean-to shed on one side, a wooden door, small windows with flower boxes; rustic fantasy RPG style",
         key_features=["wide low roof", "wooden lean-to"], forbidden=["people", "animals", "ground shadow"]),
    dict(id="env_fountain", name="喷泉", idea="a stone plaza fountain",
         description="a round grey-white stone plaza fountain: a wide low octagonal basin with clear blue water inside, a central tiered pillar with a carved top spouting a little water, four small stone posts around the rim; weathered stone in 3 grey tones with a hint of moss",
         key_features=["octagonal basin with blue water", "tiered central pillar"], forbidden=["people", "coins", "ground shadow"]),
    dict(id="env_well", name="水井", idea="a village well",
         description="a small stone village well with a round grey stone base, two wooden posts holding a small pitched wooden roof with brown shingles, a rope and bucket; fantasy RPG style",
         key_features=["stone ring", "wooden roof on posts"], forbidden=["people", "ground shadow"]),
    dict(id="env_windmill", name="风车", idea="a windmill",
         description="a wooden-and-stone windmill: a round cream plaster tower on a stone base with a conical brown shingle roof, four large cream cloth sails on a wooden cross frame, a small wooden door and window; fantasy RPG style",
         key_features=["four sails", "conical roof"], forbidden=["people", "ground shadow"]),
    dict(id="env_watchtower", name="瞭望塔", idea="a stone watchtower",
         description="a square grey stone watchtower with a wooden lookout platform on top covered by a pointed dark blue slate roof, arrow-slit windows, a wooden door at the base, a small banner; fantasy RPG style",
         key_features=["stone body", "blue pointed roof"], forbidden=["people", "ground shadow"]),
    dict(id="env_academy", name="学院", idea="a grand academy building",
         description="a wide grand academy building with cream-white stone walls, a central arched entrance with columns, a blue slate roof with several small turrets and dormers, tall arched windows, a small blue banner on each side; elegant fantasy RPG style",
         key_features=["blue slate roofs", "central arched entrance", "turrets"], forbidden=["people", "ground shadow"]),
    dict(id="env_castle_gate", name="城门", idea="a castle gatehouse",
         description="a castle gatehouse in cream-grey stone: a wide arched gate with a dark wooden portcullis door, two round flanking towers with conical blue slate roofs, a crenellated wall section between them, a blue banner above the arch; fantasy RPG style",
         key_features=["arched gate", "two round towers with blue cones"], forbidden=["people", "ground shadow"]),
    dict(id="env_statue", name="石像", idea="a stone statue on a plinth",
         description="a grey-white stone statue of a robed knight holding a sword point-down, standing on a square stone plinth, weathered with a little moss; fantasy RPG style",
         key_features=["robed knight", "square plinth"], forbidden=["people", "ground shadow"]),
    dict(id="env_crates", name="木箱桶", idea="a stack of crates and barrels",
         description="a tidy row of wooden crates, two barrels with iron hoops and two grain sacks, warm brown wood; fantasy RPG style",
         key_features=["crates", "barrels", "sacks"], forbidden=["people", "ground shadow"]),
    dict(id="env_cart", name="木推车", idea="a wooden cart",
         description="a rustic two-wheeled wooden hand cart with a plank bed, spoked wheels and two long handles, a few sacks of grain in it; fantasy RPG style",
         key_features=["spoked wheels", "plank bed"], forbidden=["people", "animals", "ground shadow"]),
    dict(id="env_haystack", name="干草堆", idea="a haystack",
         description="a rounded golden haystack with straw texture strands and a darker base band, with a wooden pitchfork stuck in the side; fantasy RPG style",
         key_features=["golden straw", "pitchfork"], forbidden=["people", "animals", "ground shadow"]),
    dict(id="env_lamp", name="路灯", idea="a street lamp post",
         description="a tall black wrought-iron street lamp post with a glass lantern on top glowing warm yellow-white, a decorative scrolled bracket, a stone base; fantasy RPG style",
         key_features=["glowing lantern", "iron post"], forbidden=["people", "ground shadow"]),
]

ECHO = "the echo anomaly glow uses violet to magenta-purple with cyan-blue light"
PROPS3 = [
    dict(id="env_castle_tower", name="城塔", idea="a round castle tower",
         description="a tall round castle tower in cream-grey stone with a crenellated top under a tall conical blue slate roof with a small flag, narrow arched windows, a short stone wall stub on each side; fantasy RPG style; a TALL object that fills about 90% of the image height",
         key_features=["round stone tower", "blue conical roof"], forbidden=["people", "ground shadow"]),
    dict(id="env_banner", name="旗帜", idea="a banner on a pole",
         description="a tall dark iron banner pole with a hanging royal-blue cloth banner with a small gold cross emblem and a gold fringe at the bottom, a finial on top, a small stone base",
         key_features=["blue banner with gold cross", "iron pole"], forbidden=["people", "ground shadow"]),
    dict(id="env_fence", name="木栅栏", idea="a short wooden fence",
         description="a short section of rustic wooden village fence: three posts and two horizontal rails in warm brown wood",
         key_features=["three posts", "two rails"], forbidden=["people", "plants", "ground shadow"]),
    dict(id="env_bush", name="灌木", idea="a round leafy bush",
         description="a round leafy green bush with clumped leaf masses in three greens and a few tiny white flowers",
         key_features=["round clumpy bush"], forbidden=["people", "animals", "ground shadow"]),
    dict(id="env_ruin_gate", name="遗迹拱门", idea="an ancient ruined stone archway",
         description="a crumbling ancient grey stone archway with carved runes, broken top stones, moss and hanging vines, a faint " + ECHO,
         key_features=["broken arch", "moss and vines"], forbidden=["people", "ground shadow"]),
    dict(id="env_ruin_corridor", name="遗迹回廊", idea="a ruined colonnade",
         description="a ruined ancient colonnade: three weathered grey stone columns of different heights carrying a broken lintel, moss on top, rubble at the base",
         key_features=["three broken columns", "broken lintel"], forbidden=["people", "ground shadow"]),
    dict(id="env_ruined_tower", name="残塔", idea="a ruined stone tower",
         description="a ruined round stone tower with a broken jagged top, empty window holes, ivy climbing up, a pile of fallen stones at its foot; a TALL object that fills about 85% of the image height",
         key_features=["broken top", "ivy"], forbidden=["people", "ground shadow"]),
    dict(id="env_echo_altar", name="回响祭坛", idea="an echo altar",
         description="an ancient stepped stone altar with a floating glowing crystal shard above it, carved rune lines glowing faintly; " + ECHO,
         key_features=["floating crystal", "glowing runes"], forbidden=["people", "ground shadow"]),
    dict(id="env_pillars", name="断柱", idea="broken pillars",
         description="two broken ancient grey stone pillars of different heights, weathered and mossy, with a fallen capital on the ground between them",
         key_features=["two broken pillars"], forbidden=["people", "ground shadow"]),
    dict(id="env_crystal", name="回响水晶", idea="a glowing crystal cluster",
         description="a cluster of tall glowing crystal shards growing from a small rock; " + ECHO,
         key_features=["crystal shards"], forbidden=["people", "ground shadow"]),
    dict(id="env_brazier", name="火盆", idea="a stone brazier",
         description="a stone pedestal brazier with a bowl holding a violet magic flame; " + ECHO,
         key_features=["stone pedestal", "violet flame"], forbidden=["people", "ground shadow"]),
    dict(id="env_moss_block", name="苔石", idea="a mossy stone block",
         description="a large square ancient carved stone block, cracked, half covered in thick green moss with a small fern",
         key_features=["carved block", "thick moss"], forbidden=["people", "ground shadow"]),
    dict(id="env_stairs", name="石阶", idea="ruined stone steps",
         description="a short flight of four ruined grey stone steps seen from the front at an angle, cracked, with moss in the joints",
         key_features=["four steps"], forbidden=["people", "ground shadow"]),
]

# large trees: env_prop_large asks for ~3px blocks, so the tree has about twice the native pixels of a 6px-block draw
PROPS4 = [
    dict(PROPS[0], id="env_oak_l", template="env_prop_large"),
    dict(PROPS[1], id="env_pine_l", template="env_prop_large"),
]

# wall decals for the 3D houses: flat front elevations (env_decal class), placed flush on the walls at 1:1 density
PROPS5 = [
    dict(id="decal_sign_inn", name="酒馆招牌", idea="a tavern signboard", template="env_decal",
         description="a small rectangular wooden signboard with a dark frame and a painted golden beer mug, hung from two short chains under an iron bracket",
         key_features=["painted mug", "wooden board"], forbidden=["text", "letters", "people", "wall"]),
    dict(id="decal_flowerbox", name="花箱", idea="a window flower box", template="env_decal",
         description="a long narrow wooden window flower box overflowing with small red, pink and yellow flowers and green leaves trailing over the front edge",
         key_features=["wooden box", "colourful flowers"], forbidden=["window", "wall", "people"]),
    dict(id="decal_ivy", name="藤蔓", idea="a patch of climbing ivy", template="env_decal",
         description="an irregular patch of climbing ivy: dense green leaves at the top thinning out into a few hanging tendrils at the bottom, organic ragged outline",
         key_features=["ivy leaves", "hanging tendrils"], forbidden=["wall", "flowers", "people"]),
    dict(id="decal_wall_lantern", name="壁灯", idea="an iron wall lantern", template="env_decal",
         description="a black wrought-iron wall lantern on a curled bracket, with a warm glowing yellow glass box",
         key_features=["glowing glass", "iron bracket"], forbidden=["wall", "people"]),
    dict(id="decal_banner_wall", name="墙旗", idea="a hanging wall banner", template="env_decal",
         description="a long royal-blue cloth banner hanging from a short gold rod, with a gold cross emblem and a pointed bottom edge with a gold fringe",
         key_features=["blue cloth", "gold cross"], forbidden=["pole", "wall", "people"]),
    dict(id="decal_crates", name="木箱堆", idea="stacked crates against a wall", template="env_decal",
         description="two stacked wooden crates and a barrel standing side by side, seen straight from the front",
         key_features=["crates", "barrel"], forbidden=["wall", "people"]),
]

# sky: pixel clouds for the 3D backdrop (flat front view, scaled with distance so their pixels match the characters on screen)
PROPS6 = [
    dict(id="sky_cloud_a", name="积云A", idea="a big cumulus cloud", template="env_decal",
         description="a big fluffy white cumulus cloud with a flat pale blue-grey underside, soft rounded puffs on top lit warm white from the upper left, 3 to 4 tones only",
         key_features=["rounded puffs", "flat underside"], forbidden=["sun", "birds", "rain", "sky background"]),
    dict(id="sky_cloud_b", name="积云B", idea="a long flat cloud", template="env_decal",
         description="a long wide flat stratocumulus cloud bank, white puffs along the top edge and a straight pale blue-grey bottom, 3 to 4 tones only",
         key_features=["long and flat"], forbidden=["sun", "birds", "rain", "sky background"]),
    dict(id="sky_cloud_c", name="小云", idea="a small puffy cloud", template="env_decal",
         description="a small puffy white cloud made of three round puffs, pale blue-grey shading at the bottom, 3 tones only",
         key_features=["three puffs"], forbidden=["sun", "birds", "rain", "sky background"]),
]

UNITY_NAME = {"env_oak": "tree_a", "env_pine": "tree_b", "env_cottage": "house_small", "env_tavern": "tavern",
              "env_house_large": "house_large", "env_farmhouse": "farmhouse", "env_fountain": "fountain", "env_well": "well",
              "env_windmill": "windmill", "env_watchtower": "watchtower", "env_academy": "academy", "env_castle_gate": "castle_gate",
              "env_statue": "statue", "env_crates": "crates", "env_cart": "cart", "env_haystack": "haystack", "env_lamp": "lamp",
              "env_castle_tower": "castle_tower", "env_banner": "banner", "env_fence": "fence", "env_bush": "scatter_1",
              "env_ruin_gate": "ruin_gate", "env_ruin_corridor": "ruin_corridor", "env_ruined_tower": "ruined_tower",
              "env_echo_altar": "echo_altar", "env_pillars": "pillars", "env_crystal": "crystal", "env_brazier": "brazier",
              "env_moss_block": "moss_block", "env_stairs": "stairs", "env_oak_l": "tree_a", "env_pine_l": "tree_b"}

if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 2
    if len(sys.argv) > 2:
        PROPS = {"2": PROPS2, "3": PROPS3, "4": PROPS4, "5": PROPS5, "6": PROPS6}[sys.argv[2]]
    wb = get_workbench("echo")
    for p in PROPS:
        if not wb.db.one("SELECT id FROM characters WHERE id = ?", p["id"]):
            wb.create_characters([{"template": "env_prop", **p}], confirm=True)
        spec = wb.db.one("SELECT id FROM specs WHERE character_id = ?", p["id"])
        if not wb.list_candidates(spec["id"]):
            wb.draw(spec["id"], n)
    while True:
        time.sleep(15)
        busy = wb.db.one("SELECT COUNT(*) n FROM generations WHERE status IN ('queued','running')")["n"]
        print("busy", busy, "queue", queue_size(), flush=True)
        if not busy:
            break
    for p in PROPS:
        spec = wb.db.one("SELECT id FROM specs WHERE character_id = ?", p["id"])
        for c in wb.list_candidates(spec["id"]):
            rep = c["report"] or {}
            print(p["id"], c["id"], c["status"], rep.get("overall"), rep.get("conversion", {}).get("native_sizes"), c["conv_dir"], flush=True)
