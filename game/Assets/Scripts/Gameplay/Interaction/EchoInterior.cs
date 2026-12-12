using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Cutaway interiors (docs/PLAN_INTERIOR_AND_MAP.md). Walking into a building's door fades out, moves the player to
    /// a small stage far from the valley (x >= 2000) and frames the room: back wall, left wall, right wall and a floor slab, no
    /// front wall, like a 3D section drawing. Each storey is its own room on the stage; the stair is a trigger that cuts to
    /// the next storey. The exit is the gap in the front edge. Rooms are built at runtime from EchoInteriorKit modules on a 2 m
    /// grid (storey height 3.0 m), so nothing is added to the scene file; doors are found by building name.</summary>
    public class EchoInterior : MonoBehaviour
    {
        // ---- sizes (plan section 1.3)
        const float Cell = 2f, WallH = 2.8f, Storey = 3.0f, WallT = 0.24f;
        const float StageX = 2000f, StageStep = 160f, FloorStep = 60f;

        class Spec
        {
            public string id, label, objName; public int w, d, floors; public bool stone; public int doorCell;
        }
        // w x d in cells (2 m). Door cell counts from the left (west) edge.
        static readonly Spec[] Specs =
        {
            new Spec { id = "home",     label = "自家",     objName = "House_Home",       w = 6, d = 5, floors = 2, doorCell = 2 },
            new Spec { id = "bakery",   label = "面包房",   objName = "05_乡村面包房",    w = 5, d = 4, floors = 1, doorCell = 2 },
            new Spec { id = "inn",      label = "旅舍",     objName = "03_旅舍",          w = 7, d = 5, floors = 2, doorCell = 3 },
            new Spec { id = "smith",    label = "铁匠铺",   objName = "02_石砌灰泥小屋",  w = 5, d = 4, floors = 1, stone = true, doorCell = 2 },
            new Spec { id = "apothecary", label = "药剂师小屋", objName = "06_药剂师小屋", w = 4, d = 4, floors = 1, doorCell = 1 },
            new Spec { id = "chapel",   label = "礼拜堂",   objName = "07_石砌礼拜堂",    w = 5, d = 6, floors = 1, stone = true, doorCell = 2 },
            new Spec { id = "guild",    label = "冒险者公会", objName = "07_冒险者公会",  w = 6, d = 5, floors = 2, doorCell = 2 },
            new Spec { id = "house2",   label = "民居",     objName = "04_双层木梁民居",  w = 5, d = 4, floors = 2, doorCell = 1 },
            new Spec { id = "cottage",  label = "小屋",     objName = "01_木梁茅草小屋",  w = 4, d = 4, floors = 1, doorCell = 1 },
            new Spec { id = "farm",     label = "农庄",     objName = "03_宽敞农庄",      w = 6, d = 4, floors = 1, doorCell = 2 },
        };

        class Door { public Spec spec; public Transform building; public Vector3 point, fwd; public int index; public Room room; }
        class Room { public Spec spec; public Transform root; public Transform[] floor; public Vector3[] origin; public int idx; }

        public static EchoInterior I { get; private set; }
        /// <summary>True while the player is inside a cutaway room (others can pause outdoor-only behaviour).</summary>
        public static bool Inside => I && I.inside;

        readonly List<Door> doors = new(); readonly HashSet<int> seen = new();
        Door cur; int floorNow; bool inside, busy; float fade, rescan, cooldown;
        EchoPlayer player; Vector3 lastPos; Vector2 savedBounds; Camera cam; bool fogWas; CameraClearFlags clearWas; Color bgWas;
        Transform stageRoot; static Texture2D black;

        public static void Boot()
        {
            if (I) return;
            var g = new GameObject("EchoInterior"); g.AddComponent<EchoInterior>();
        }
        void Awake() { I = this; }

        // ------------------------------------------------------------------ doors
        void Scan()
        {
            var all = FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var t in all)
            {
                if (!t) continue;
                foreach (var s in Specs)
                {
                    if (t.name != s.objName && !t.name.StartsWith(s.objName + " (")) continue;
                    if (!seen.Add(t.GetInstanceID())) break;
                    var d = MakeDoor(s, t); if (d != null) doors.Add(d);
                    break;
                }
            }
            // a prefab root and its same-named child both match: keep the outer one
            doors.RemoveAll(a => a.building && doors.Exists(b => b != a && b.building && a.building != b.building && a.building.IsChildOf(b.building)));
            for (int i = 0; i < doors.Count; i++) doors[i].index = i;
        }

        Door MakeDoor(Spec s, Transform t)
        {
            var house = t.GetComponent<EchoHouse>();
            Vector3 fwd = t.forward; fwd.y = 0; fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.back;
            var rs = t.GetComponentsInChildren<Renderer>(false);
            if (rs.Length == 0 && !house) return null;
            Bounds b = default; bool first = true;
            foreach (var r in rs) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            Vector3 p;
            if (house)
            {   // the old in-place swap is replaced by this system: keep the exterior, drop the swap
                house.enabled = false;
                if (house.exterior) house.exterior.gameObject.SetActive(true);
                if (house.interior) house.interior.gameObject.SetActive(false);
                p = house.transform.TransformPoint(house.doorCenter);
            }
            else
            {
                float half = Mathf.Abs(fwd.x) * b.extents.x + Mathf.Abs(fwd.z) * b.extents.z;
                p = new Vector3(b.center.x, 0, b.center.z) + fwd * (half * 0.88f + 0.9f);
            }
            p.y = EchoTerrain.Height(p.x, p.z);
            var dr = new Door { spec = s, building = t, point = p, fwd = fwd };
            var pg = new GameObject("DoorPrompt_" + s.id); pg.transform.SetParent(t, true); pg.transform.position = p;
            Prompt(pg, "door:enter", "进入" + s.label, "进入", 2.2f, 1.9f);
            return dr;
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (busy) return;
            if (!player) { player = FindFirstObjectByType<EchoPlayer>(); if (!player) return; lastPos = player.transform.position; }
            if (!inside)
            {
                rescan -= Time.unscaledDeltaTime;
                if (rescan <= 0f) { Scan(); rescan = doors.Count == 0 ? 2f : 6f; }
            }
            cooldown -= Time.unscaledDeltaTime;
            Vector3 pos = player.transform.position; Vector3 vel = pos - lastPos; lastPos = pos;
            if (cooldown > 0f) return;

            if (!inside)
            {
                if (Input.GetKeyDown(KeyCode.F8)) { Door n = Nearest(pos); if (n != null) StartCoroutine(Enter(n)); return; }
                if (Input.GetKeyDown(KeyCode.E))
                {   // E at a door (the HUD shows the prompt over the nearest EchoInteractable)
                    var it = EchoInteractable.Nearest(pos);
                    if (it && it.id == "door:enter")
                    {
                        Door best = null; float bd = float.MaxValue;
                        foreach (var d in doors) { if (!d.building) continue; float m = (d.point - it.transform.position).sqrMagnitude; if (m < bd) { bd = m; best = d; } }
                        if (best != null && bd < 4f) StartCoroutine(Enter(best));
                    }
                }
                return;
            }

            var room = cur.room; var spec = room.spec;
            Vector3 l = pos - room.origin[floorNow];
            float W = spec.w * Cell, D = spec.d * Cell;
            if (Input.GetKeyDown(KeyCode.E))
            {
                var it = EchoInteractable.Nearest(pos);
                if (it && it.id == "door:exit") StartCoroutine(Exit());
                else if (it && it.id == "door:up") StartCoroutine(Floor(+1));
                else if (it && it.id == "door:down") StartCoroutine(Floor(-1));
            }
        }

        Door Nearest(Vector3 p)
        {
            Door best = null; float bd = float.MaxValue;
            foreach (var d in doors) { if (!d.building) continue; float m = (d.point - p).sqrMagnitude; if (m < bd) { bd = m; best = d; } }
            return best;
        }

        // ------------------------------------------------------------------ transitions
        IEnumerator Fade(float to, float seconds)
        {
            float from = fade;
            for (float t = 0; t < seconds; t += Time.unscaledDeltaTime) { fade = Mathf.Lerp(from, to, t / seconds); yield return null; }
            fade = to;
        }

        IEnumerator Enter(Door d)
        {
            busy = true; EchoPlayer.Locked = true;
            yield return Fade(1f, 0.3f);
            var room = d.room ?? (d.room = Build(d));
            if (room == null) { busy = false; EchoPlayer.Locked = false; yield return Fade(0f, 0.2f); yield break; }
            cur = d; inside = true; floorNow = 0;
            cam = Camera.main;
            fogWas = RenderSettings.fog; RenderSettings.fog = false;
            if (cam) { clearWas = cam.clearFlags; bgWas = cam.backgroundColor; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.07f, 0.06f, 0.055f); }
            if (EchoOcclusion.Instance) { EchoOcclusion.Instance.Ignore.Clear(); EchoOcclusion.Instance.enabled = false; }
            savedBounds = player.bounds; player.bounds = new Vector2(1e6f, 1e6f);
            EchoTerrain.StageOn = true; EchoTerrain.StageY = 0f; EchoTerrain.StageMinX = StageX - 100f;
            Show(room, 0);
            float gx = (d.spec.doorCell + 0.5f) * Cell;
            Place(room.origin[0] + new Vector3(gx, 0, 1.6f), "n");
            Frame(room, 0);
            yield return null;
            yield return Fade(0f, 0.3f);
            EchoPlayer.Locked = false; busy = false; cooldown = 0.4f;
        }

        IEnumerator Exit()
        {
            busy = true; EchoPlayer.Locked = true;
            yield return Fade(1f, 0.3f);
            var room = cur.room;
            if (room.root) room.root.gameObject.SetActive(false);
            EchoTerrain.StageOn = false;
            player.bounds = savedBounds;
            RenderSettings.fog = fogWas;
            if (cam) { cam.clearFlags = clearWas; cam.backgroundColor = bgWas; }
            if (EchoOcclusion.Instance) EchoOcclusion.Instance.enabled = true;
            var outp = cur.point + cur.fwd * 1.4f; outp.y = EchoTerrain.Height(outp.x, outp.z);
            inside = false;
            Place(outp, "s", cur.fwd);
            EchoCamera.Release();
            yield return null;
            lastPos = player.transform.position;
            yield return Fade(0f, 0.3f);
            EchoPlayer.Locked = false; busy = false; cooldown = 1.0f; cur = null;
        }

        IEnumerator Floor(int dir)
        {
            busy = true; EchoPlayer.Locked = true;
            yield return Fade(1f, 0.25f);
            var room = cur.room; var spec = room.spec;
            float W = spec.w * Cell, D = spec.d * Cell, foot = D - 2 * Cell;
            Vector3 l = player.transform.position - room.origin[floorNow];
            floorNow += dir;
            Show(room, floorNow);
            Place(room.origin[floorNow] + new Vector3(Mathf.Clamp(l.x, W - Cell + 0.7f, W - 0.7f), 0, foot - 2.0f), "s");
            Frame(room, floorNow);
            yield return null;
            lastPos = player.transform.position;
            yield return Fade(0f, 0.25f);
            EchoPlayer.Locked = false; busy = false; cooldown = 0.5f;
        }

        void Place(Vector3 p, string face, Vector3? away = null)
        {
            var c = player.GetComponent<CharacterController>(); if (c) c.enabled = false;
            player.transform.position = p;
            if (c) c.enabled = true;
            Physics.SyncTransforms();
            player.Face(away.HasValue ? p + away.Value * 5f : p + (face == "n" ? Vector3.forward : Vector3.back) * 5f);
            lastPos = p;
        }

        void Show(Room r, int f)
        {
            r.root.gameObject.SetActive(true);
            for (int i = 0; i < r.floor.Length; i++) r.floor[i].gameObject.SetActive(i == f);
        }

        void Frame(Room r, int f)
        {
            float W = r.spec.w * Cell, D = r.spec.d * Cell;
            EchoCamera.Room(r.origin[f] + new Vector3(W * 0.5f, 1.3f, D * 0.5f), W + 1.2f, D + 1.2f, WallH + 0.4f);
        }

        void OnGUI()
        {
            if (fade <= 0.002f) return;
            if (!black) { black = new Texture2D(1, 1); black.SetPixel(0, 0, Color.black); black.Apply(); }
            GUI.depth = -1000; GUI.color = new Color(0, 0, 0, fade);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), black);
        }

        // ------------------------------------------------------------------ building a room from the kit
        Room Build(Door d)
        {
            var kit = EchoInteriorKit.Load();
            if (!kit) { Debug.LogWarning("[Interior] no kit (Resources/EchoInterior/Kit)"); return null; }
            if (!stageRoot) { stageRoot = new GameObject("Interiors").transform; }
            var s = d.spec;
            var room = new Room { spec = s, idx = d.index, floor = new Transform[s.floors], origin = new Vector3[s.floors] };
            room.root = new GameObject("Interior_" + s.id + "_" + d.index).transform; room.root.SetParent(stageRoot);
            float W = s.w * Cell, D = s.d * Cell;
            for (int f = 0; f < s.floors; f++)
            {
                room.origin[f] = new Vector3(StageX + d.index * StageStep + f * FloorStep, 0, 0);
                var fr = new GameObject("Floor_" + (f + 1)).transform; fr.SetParent(room.root); fr.position = room.origin[f];
                room.floor[f] = fr;
                BuildFloor(kit, s, fr, f);
            }
            room.root.gameObject.SetActive(false);
            return room;
        }

        void BuildFloor(EchoInteriorKit kit, Spec s, Transform fr, int f)
        {
            float W = s.w * Cell, D = s.d * Cell; Vector3 o = fr.position;
            var floorPf = kit.Get(s.stone ? "02_" : (f % 2 == 0 ? "01a_" : "01b_"));
            var wall = kit.Get("03_"); var win = kit.Get("05_"); var beam = kit.Get("09_"); var stair = kit.Get("08_");
            Material slabMat = null;
            for (int cz = 0; cz < s.d; cz++) for (int cx = 0; cx < s.w; cx++)
            {
                var t = Fit(floorPf, fr, o + new Vector3((cx + 0.5f) * Cell, 0, (cz + 0.5f) * Cell), 0, new Vector3(Cell, 0, Cell), true, true, "Tile");
                if (t && !slabMat) { var r = t.GetComponentInChildren<Renderer>(); if (r) slabMat = r.sharedMaterial; }
            }
            // plinth: the slab the room stands on (diorama look)
            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cube); plinth.name = "Plinth"; Destroy(plinth.GetComponent<Collider>());
            plinth.transform.SetParent(fr); plinth.transform.position = o + new Vector3(W * 0.5f, -0.3f, D * 0.5f); plinth.transform.localScale = new Vector3(W + 2 * WallT, 0.6f, D + WallT * 2);
            Tint(plinth, slabMat, new Color(0.22f, 0.15f, 0.1f));
            // walls: back (z = D), left (x = 0), right (x = W); the front is open
            for (int i = 0; i < s.w; i++)
                Fit((i % 3 == 1 && s.w >= 4 ? win : wall) ?? wall, fr, o + new Vector3((i + 0.5f) * Cell, 0, D + WallT * 0.5f), 0, new Vector3(Cell, WallH, WallT), false, false, "WallBack");
            for (int i = 0; i < s.d; i++)
            {
                var pf = (i % 3 == 1 && s.d >= 4 ? win : wall) ?? wall;
                Fit(pf, fr, o + new Vector3(-WallT * 0.5f, 0, (i + 0.5f) * Cell), 90, new Vector3(Cell, WallH, WallT), false, false, "WallLeft");
                Fit(pf, fr, o + new Vector3(W + WallT * 0.5f, 0, (i + 0.5f) * Cell), 90, new Vector3(Cell, WallH, WallT), false, false, "WallRight");
            }
            // corner posts, and a door frame in the front edge of the ground floor
            Vector3 post = new Vector3(0.34f, WallH, 0.34f);
            foreach (var (px, pz) in new[] { (-WallT * 0.5f, D + WallT * 0.5f), (W + WallT * 0.5f, D + WallT * 0.5f), (-WallT * 0.5f, -WallT * 0.5f), (W + WallT * 0.5f, -WallT * 0.5f) })
                Fit(beam, fr, o + new Vector3(px, 0, pz), 0, post, false, false, "Post");
            // colliders (default layer; EchoTerrain.CanStep treats them as walls)
            Box(fr, o + new Vector3(W * 0.5f, WallH * 0.5f, D + WallT * 0.5f), new Vector3(W + 0.6f, WallH, WallT));
            Box(fr, o + new Vector3(-WallT * 0.5f, WallH * 0.5f, D * 0.5f), new Vector3(WallT, WallH, D));
            Box(fr, o + new Vector3(W + WallT * 0.5f, WallH * 0.5f, D * 0.5f), new Vector3(WallT, WallH, D));
            float gx0 = s.doorCell * Cell, gx1 = gx0 + Cell;
            if (f == 0)
            {
                if (gx0 > 0.01f) Box(fr, o + new Vector3(gx0 * 0.5f, WallH * 0.5f, -WallT * 0.5f), new Vector3(gx0, WallH, WallT));
                if (W - gx1 > 0.01f) Box(fr, o + new Vector3((gx1 + W) * 0.5f, WallH * 0.5f, -WallT * 0.5f), new Vector3(W - gx1, WallH, WallT));
                Fit(beam, fr, o + new Vector3(gx0, 0, -WallT * 0.5f), 0, post, false, false, "DoorPostL");
                Fit(beam, fr, o + new Vector3(gx1, 0, -WallT * 0.5f), 0, post, false, false, "DoorPostR");
                var mat = GameObject.CreatePrimitive(PrimitiveType.Cube); mat.name = "Doormat"; Destroy(mat.GetComponent<Collider>());
                mat.transform.SetParent(fr); mat.transform.position = o + new Vector3((gx0 + gx1) * 0.5f, 0.015f, 0.45f); mat.transform.localScale = new Vector3(Cell * 0.8f, 0.03f, 0.8f);
                Tint(mat, slabMat, new Color(0.55f, 0.2f, 0.16f));
                var ex = new GameObject("ExitPrompt"); ex.transform.SetParent(fr); ex.transform.position = o + new Vector3((gx0 + gx1) * 0.5f, 0f, 0.9f);
                Prompt(ex, "door:exit", "离开" + s.label, "离开", 1.8f, 1.9f);
            }
            else
            {   // upper floors: the front edge is a low rail so nobody walks off the slab
                Box(fr, o + new Vector3(W * 0.5f, WallH * 0.5f, -WallT * 0.5f), new Vector3(W, WallH, WallT));
            }
            // stairs on the right, running along the side wall: foot at z = D - 2 cells, top at the back wall
            float foot = D - 2 * Cell, sxc = W - Cell * 0.5f;
            if (f < s.floors - 1)
            {
                BuildStair(stair, fr, o, sxc, foot);
                var up = new GameObject("StairUp"); up.transform.SetParent(fr); up.transform.position = o + new Vector3(sxc, 0f, foot - 0.9f);
                Prompt(up, "door:up", "上楼", "上楼", 1.8f, 1.9f);
                Box(fr, o + new Vector3(sxc, 1.5f, foot + Cell), new Vector3(Cell, 3f, 2 * Cell));
            }
            else if (f > 0)
            {   // the stairwell on the upper floor: a dark opening, fenced
                var hole = GameObject.CreatePrimitive(PrimitiveType.Cube); hole.name = "Stairwell"; Destroy(hole.GetComponent<Collider>());
                hole.transform.SetParent(fr); hole.transform.position = o + new Vector3(sxc, 0.02f, foot + Cell); hole.transform.localScale = new Vector3(Cell * 0.94f, 0.04f, 2 * Cell * 0.96f);
                Tint(hole, slabMat, new Color(0.03f, 0.025f, 0.02f));
                var dn = new GameObject("StairDown"); dn.transform.SetParent(fr); dn.transform.position = o + new Vector3(sxc, 0f, foot - 0.9f);
                Prompt(dn, "door:down", "下楼", "下楼", 1.8f, 1.9f);
                Box(fr, o + new Vector3(sxc, 1.5f, foot + Cell), new Vector3(Cell, 3f, 2 * Cell));
            }
            // light: a fill from the front (so the walls read at any hour) and a warm lamp per ~16 m2
            var fill = new GameObject("Fill").AddComponent<Light>(); fill.transform.SetParent(fr);
            fill.type = LightType.Directional; fill.transform.rotation = Quaternion.Euler(52, 18, 0); fill.intensity = 0.9f; fill.color = new Color(1f, 0.93f, 0.82f); fill.shadows = LightShadows.None;
            for (int lx = 0; lx < Mathf.Max(1, s.w / 3); lx++) for (int lz = 0; lz < Mathf.Max(1, s.d / 3); lz++)
            {
                var l = new GameObject("Lamp").AddComponent<Light>(); l.transform.SetParent(fr);
                l.transform.position = o + new Vector3(W * (lx + 0.5f) / Mathf.Max(1, s.w / 3), 2.3f, D * (lz + 0.5f) / Mathf.Max(1, s.d / 3));
                l.type = LightType.Point; l.range = 9f; l.intensity = 3.5f; l.color = new Color(1f, 0.82f, 0.58f); l.shadows = LightShadows.None;
            }
        }

        void BuildStair(GameObject pf, Transform fr, Vector3 o, float sxc, float foot)
        {
            if (!pf) return;
            var g = Instantiate(pf); g.name = "Stair";
            // normalise: the run along +Z, the high end at +Z
            Bounds b = BoundsOf(g);
            if (b.size.x > b.size.z * 1.05f) { g.transform.rotation = Quaternion.Euler(0, 90, 0); b = BoundsOf(g); }
            if (HighEndZ(g, b) < b.center.z) { g.transform.rotation = Quaternion.Euler(0, g.transform.eulerAngles.y + 180f, 0); b = BoundsOf(g); }
            var fix = new GameObject("StairFit").transform;   // unparented at the world origin while measuring, so offsets are exact
            g.transform.SetParent(fix, true);
            g.transform.position -= new Vector3(b.center.x, b.min.y, b.min.z);   // foot centre at the origin
            fix.localScale = new Vector3(1.8f / Mathf.Max(0.01f, b.size.x), Storey / Mathf.Max(0.01f, b.size.y), 2 * Cell / Mathf.Max(0.01f, b.size.z));
            fix.SetParent(fr, true); fix.position = o + new Vector3(sxc, 0, foot);
        }

        static float HighEndZ(GameObject g, Bounds b)
        {
            float sum = 0; int n = 0; float yCut = b.min.y + b.size.y * 0.8f;
            try
            {
                foreach (var mf in g.GetComponentsInChildren<MeshFilter>())
                {
                    var m = mf.sharedMesh; if (!m) continue;
                    var v = m.vertices; var tr = mf.transform.localToWorldMatrix;
                    for (int i = 0; i < v.Length; i++) { var w = tr.MultiplyPoint3x4(v[i]); if (w.y > yCut) { sum += w.z; n++; } }
                }
            }
            catch { }
            return n > 0 ? sum / n : b.center.z + 1f;
        }

        // ------------------------------------------------------------------ helpers
        static Bounds BoundsOf(GameObject g)
        {
            Bounds b = default; bool first = true;
            foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            return b;
        }

        /// <summary>Place a module so its footprint centre sits at `at`, yawed, scaled non-uniformly to `size` (a zero axis keeps
        /// the module's own size on that axis). `top`: the module's top face (rather than its bottom) goes at y = at.y.
        /// `anyAxis`: the long axis may be Z or X; floors and walls are normalised so the long side runs along local X.</summary>
        static Transform Fit(GameObject pf, Transform parent, Vector3 at, float yaw, Vector3 size, bool top, bool floorLike, string name)
        {
            if (!pf) return null;
            var g = Instantiate(pf); g.name = name;
            g.transform.position = Vector3.zero; g.transform.rotation = Quaternion.identity;
            Bounds b = BoundsOf(g);
            if (!floorLike && b.size.z > b.size.x * 1.2f && size.x > size.z) { g.transform.rotation = Quaternion.Euler(0, 90, 0); b = BoundsOf(g); }
            var fix = new GameObject(name + "Fit").transform;   // unparented at the world origin while measuring
            g.transform.SetParent(fix, true);
            g.transform.position -= new Vector3(b.center.x, top ? b.max.y : b.min.y, b.center.z);
            fix.localScale = new Vector3(size.x > 0 ? size.x / Mathf.Max(0.01f, b.size.x) : 1, size.y > 0 ? size.y / Mathf.Max(0.01f, b.size.y) : 1, size.z > 0 ? size.z / Mathf.Max(0.01f, b.size.z) : 1);
            // yaw outside the scale: wrap in a holder so the scale never shears
            var holder = new GameObject(name + "At").transform; holder.SetParent(parent, false);
            holder.position = at; holder.rotation = Quaternion.Euler(0, yaw, 0);
            fix.SetParent(holder, false); fix.localPosition = Vector3.zero; fix.localRotation = Quaternion.identity;
            return holder;
        }

        /// <summary>An interaction point: the HUD shows its "E" prompt; EchoInterior handles the key (the story system finds no
        /// dialogue for these ids and ignores them).</summary>
        static void Prompt(GameObject g, string id, string title, string verb, float radius, float height)
        {
            var i = g.AddComponent<EchoInteractable>(); i.id = id; i.title = title; i.verb = verb; i.radius = radius; i.promptHeight = height;
        }

        static void Box(Transform parent, Vector3 center, Vector3 size)
        {
            var g = new GameObject("Wall"); g.transform.SetParent(parent); g.transform.position = center;
            g.AddComponent<BoxCollider>().size = size;
        }

        static void Tint(GameObject g, Material like, Color c)
        {
            var r = g.GetComponent<Renderer>(); if (!r) return;
            Material m = like ? new Material(like) : new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", null);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            r.sharedMaterial = m;
        }
    }
}
