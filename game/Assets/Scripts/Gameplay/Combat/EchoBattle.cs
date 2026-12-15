using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Octopath-style turn-based battle (handbook §572, §573). Walking into a hostile creature (or hitting it with the old real-time
    /// magic) starts a battle on a stage picked next to the hero: the party stands on the LEFT of the screen, the foes on the RIGHT, the
    /// camera drops to a low side-on pose (EchoCamera.Battle), depth of field follows whoever acts and bystanders are hidden.
    /// Turns run party member by member (hero, then the allies), then each foe. Each foe has a shield count and hidden weaknesses
    /// (physical / water / fire / wind); hitting a weakness reveals it and chips one shield, at zero the foe is BROKEN: it loses its
    /// next turn and takes 1.5x. Boost points (shared, Q / Tab) make an attack hit twice. Keyboard drives everything; the mouse is an
    /// optional extra (hover a creature to select it, click to confirm, right click to go back).
    /// Real-time contact damage is gone (EchoVitals.TakeHit only works through Strike); EchoTarget.Hit on a hostile only works through Allow.</summary>
    public sealed partial class EchoBattle : MonoBehaviour
    {
        public static bool Active { get; private set; }
        public static bool Allow;                       // set while the battle itself deals damage to a target
        public static int Mp = 30, MpMax = 30, Bp;
        static EchoBattle I;

        const int Phys = 0, Water = 1, Fire = 2, Wind = 3;
        static readonly string[] ElemName = { "物", "水", "火", "风" };
        static readonly Color[] ElemCol = { new Color(.85f, .85f, .85f), new Color(.45f, .75f, 1f), new Color(1f, .55f, .3f), new Color(.6f, 1f, .65f) };
        static readonly string[] ElemFx = { "blunt-hit", "splash", "fire-impact", "wind-impact" };
        static readonly string[] CastFx = { null, "cast-burst-water", "cast-burst-fire", "cast-burst-wind" };

        // ------------------------------------------------------------------ the cast
        sealed class Skill
        {
            public string name, itemId; public int elem, cost, power; public bool heal, isItem;
            public Skill(string n, int e, int c, int p, bool h = false, bool item = false, string iid = null)
            { name = n; elem = e; cost = c; power = p; heal = h; isItem = item; itemId = iid; }
        }
        abstract class Ent
        {
            public SpriteRenderer spr; public Transform tr; public string name; public int speed = 10;
            public Vector3 anc; public bool ancSet; public Gauge gHp = new Gauge(), gMp = new Gauge();
            public abstract bool Alive { get; } public abstract int HpNow { get; } public abstract int HpMax { get; }
        }
        sealed class Foe : Ent
        {
            public EchoMob mob; public EchoTarget tg; public int lv = 1, weak, known, shield, shieldMax; public bool broken, recover; public Vector3 origin;
            public override bool Alive => tg && tg.Hp > 0; public override int HpNow => tg ? tg.Hp : 0; public override int HpMax => tg ? tg.maxHp : 1;
        }
        sealed class Member : Ent
        {
            public bool hero, down, defend, defendNextFirst; public int lv = 1, hp, max, mp, mpMax, atk; public Skill[] skills; public SpriteRenderer sr; public GameObject go; public Vector3 slot;
            public override bool Alive => hero ? (I && I.vit && I.vit.Hp > 0) : !down;
            public override int HpNow => hero ? (I && I.vit ? I.vit.Hp : 0) : hp; public override int HpMax => hero ? (I && I.vit ? I.vit.Max : 1) : max;
            public int Mana { get => hero ? EchoBattle.Mp : mp; set { if (hero) EchoBattle.Mp = value; else mp = value; } }
            public int ManaMax => hero ? EchoBattle.MpMax : mpMax;
        }

        sealed class AllyDef { public string id, sheet; public float px, size; public int hp, mp, atk, speed; public Skill[] skills; }
        static readonly AllyDef[] Allies =
        {
            new AllyDef { id = "光灵", sheet = "critter-wisp", px = 0.025f, size = 1.45f, hp = 60, mp = 24, atk = 8, speed = 13, skills = new[] { new Skill("火球", Fire, 6, 20), new Skill("风刃", Wind, 6, 20) } },
            new AllyDef { id = "青蛙", sheet = "critter-frog", px = 0.018f, size = 1.75f, hp = 72, mp = 20, atk = 10, speed = 8, skills = new[] { new Skill("水弹", Water, 6, 18), new Skill("治疗", -1, 8, 30, true) } },
        };
        static readonly Skill[] HeroSkills = BuildHeroSkills();
        static Skill[] ItemSkills() => new[]
        {
            new Skill("治疗药水", -1, Items.Count("potion"), 50, true, true, "potion"),
            new Skill("共鸣捕捉符", -1, Items.Count("trap"), 0, false, true, "trap"),
        };
        int pendingAutoDeployIndex = -1;
        Skill[] ActiveSubSkills() => subIsItem ? ItemSkills() : (cur != null && cur.skills != null ? cur.skills : System.Array.Empty<Skill>());

        EchoPlayer pl; EchoVitals vit; float cooldown; int round;
        readonly List<Foe> foes = new(); readonly List<Member> party = new(); Member cur;
        readonly List<Ent> roundQueue = new(); int queueCursor;
        Vector3 stage; Vector3 R = Vector3.right, F = Vector3.forward; bool stageSet;
        enum Phase { None, Menu, Magic, Target, Busy }
        Phase phase; int menu, magicSel, targetSel; bool subIsItem; Skill pendingSkill; readonly List<Ent> cands = new();
        int choice = -1, choiceTarget; Skill choiceSkill; int boostLvl; int hits = 1;
        bool boost => boostLvl > 0;
        Ent acting; float actZoom; string banner; float bannerAt;
        Vector3 lastMouse; readonly List<Rect> uiRects = new();
        // cinematics: introK is 1 on the opening close-up and unwinds to 0; shutter is the diamond iris transition (0 open .. 1 closed); flash / bars are screen overlays
        float introK, introPush, flash, bars, shutter, turnYaw, yawCur, yawVel; bool needCut;
        float fxRollTarget, fxRollCur, fxRollVel, fxZoomTarget, fxZoomCur, fxZoomVel;
        Coroutine stageDimRoutine;

        void SetStageDim(float target, float seconds = 0.18f)
        {
            target = Mathf.Clamp01(target);
            if (stageDimRoutine != null) StopCoroutine(stageDimRoutine);
            stageDimRoutine = StartCoroutine(StageDimRoutine(target, Mathf.Max(0.02f, seconds)));
        }

        IEnumerator StageDimRoutine(float target, float seconds)
        {
            float start = EchoWorldState.BattleStageDim;
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                EchoWorldState.BattleStageDim = Mathf.Lerp(start, target, OutCubic(t / seconds));
                yield return null;
            }
            EchoWorldState.BattleStageDim = target;
            stageDimRoutine = null;
        }

        void ResetCinematicVfx()
        {
            EchoBattleVfx.ClearStandingBoostAura();
            if (stageDimRoutine != null) { StopCoroutine(stageDimRoutine); stageDimRoutine = null; }
            EchoWorldState.BattleStageDim = 0f;
            fxRollTarget = fxRollCur = fxRollVel = 0f;
            fxZoomTarget = fxZoomCur = fxZoomVel = 0f;
        }
        static float OutCubic(float k) { k = Mathf.Clamp01(k); return 1f - Mathf.Pow(1f - k, 3f); }
        static float OutQuart(float k) { k = Mathf.Clamp01(k); return 1f - Mathf.Pow(1f - k, 4f); }
        static float InOutCubic(float k) { k = Mathf.Clamp01(k); return k < .5f ? 4f * k * k * k : 1f - Mathf.Pow(-2f * k + 2f, 3f) / 2f; }
        static float InOutSine(float k) => -(Mathf.Cos(Mathf.PI * Mathf.Clamp01(k)) - 1f) / 2f;
        static float OutBack(float k) { k = Mathf.Clamp01(k); const float c1 = 1.70158f, c3 = c1 + 1f; return 1f + c3 * Mathf.Pow(k - 1f, 3f) + c1 * Mathf.Pow(k - 1f, 2f); }

        IEnumerator Slide(Transform t, Vector3 to, float dur, float hop, System.Func<float, float> ease)
        {
            var from = t.position;
            for (float x = 0; x < dur; x += Time.deltaTime)
            {
                if (!t) yield break;
                float k = x / dur, e = ease(k); var p = Vector3.Lerp(from, to, e); p.y = EchoTerrain.Height(p.x, p.z) + Mathf.Sin(k * Mathf.PI) * hop; t.position = p; yield return null;
            }
            if (t) Step(t, to);
        }
        /// <summary>Baton pass in: the camera swings over to the member (small orbit + push-in) while it steps out of the line with a hop.</summary>
        IEnumerator TurnIn(Member m)
        {
            Cam(m, 0.06f); EchoSfx.Play("chip", 0.35f, 1.25f);
            // front row = whoever's turn it is: the acting member takes the front slot, the ones ahead of it drop back a place, all glide at once
            line.Remove(m); line.Insert(0, m);
            int k = 0;
            foreach (var x in line)
            {
                if (!x.Alive || !x.tr) continue;
                var p = PartySlot(stage, k); p.y = EchoTerrain.Height(p.x, p.z); x.slot = p;
                if (x != m) StartCoroutine(Slide(x.tr, p, 0.38f, 0.14f, InOutCubic));
                k++;
            }
            var to = m.slot + R * 0.6f; to.y = EchoTerrain.Height(to.x, to.z);
            yield return Slide(m.tr, to, 0.38f, 0.5f, OutBack);
        }
        readonly List<Member> line = new();   // standing order, front first

        public static void Boot()
        {
            if (I) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nobattle") >= 0) return;
            var g = new GameObject("EchoBattle"); DontDestroyOnLoad(g); I = g.AddComponent<EchoBattle>(); g.AddComponent<HudDriver>();
        }
        void Awake() { if (!I) I = this; }
        void OnEnable() { if (!I) I = this; }
        void OnDestroy() { if (I == this) { ResetCinematicVfx(); CleanupHudResources(); I = null; } }

        // ------------------------------------------------------------------ triggers
        static float Reach(EchoMob.Kind k) => k == EchoMob.Kind.Mushroom ? 5f : k == EchoMob.Kind.Ghost ? 3.5f : k == EchoMob.Kind.Bat ? 3f : k == EchoMob.Kind.Beetle ? 2.8f : 2.5f;

        void Update()
        {
            if (Active) return;
            if (!pl) { pl = FindFirstObjectByType<EchoPlayer>(); if (!pl) return; vit = pl.GetComponent<EchoVitals>(); }
            if (Time.time < cooldown || EchoPlayer.Locked || EchoHud.MenuOpen || EchoHud.InDialogue || EchoCamera.RoomActive || pl.Dashing || (vit && vit.Hp <= 0)) return;
            foreach (var m in EchoMob.All)
            {
                if (!m || m.kind == EchoMob.Kind.Critter || !m.Alive || !m.Engaged || Mathf.Abs(m.transform.position.y - pl.transform.position.y) >= 0.95f) continue;
                var to = m.transform.position - pl.transform.position; to.y = 0;
                if (to.magnitude < Reach(m.kind)) { Begin(m, false); return; }
            }
        }

        /// <summary>A real-time blow (old magic, thrown things) landed on a hostile creature: the battle starts and the hero moves first.</summary>
        public static void Ambush(EchoMob m) { if (I && !Active && m && Time.time >= I.cooldown) I.Begin(m, true); }

        void Begin(EchoMob lead, bool ambush)
        {
            if (!pl) pl = FindFirstObjectByType<EchoPlayer>(); if (!pl) return;
            Active = true; EchoHud.Visible = false; EchoPlayer.Locked = true; pl.Busy = false; pl.SlowMove = false; vit = pl.GetComponent<EchoVitals>() ?? pl.gameObject.AddComponent<EchoVitals>();
            foes.Clear(); party.Clear(); roundQueue.Clear(); queueCursor = 0; round = 0; Bp = 1; boostLvl = 0; stageSet = false; cur = null; acting = null; yawCur = yawVel = turnYaw = 0f; introK = introPush = flash = bars = shutter = 0f; menuAnchorSet = false; menuAnchorFrame = -1; ResetBattleBuffs();
            ResetCinematicVfx();
            var all = new List<EchoMob> { lead };
            foreach (var m in EchoMob.All) if (m && m != lead && m.kind != EchoMob.Kind.Critter && m.Alive && Vector3.Distance(m.transform.position, lead.transform.position) < 9f && all.Count < 3) all.Add(m);
            foreach (var m in all) foes.Add(MakeFoe(m));
            StartCoroutine(Run(ambush));
        }

        static void Stats(EchoMob.Kind k, out int weak, out int shield) => StatsOverride(k, out weak, out shield);

        static int FoeSpeed(EchoMob.Kind k) => k == EchoMob.Kind.Bat || k == EchoMob.Kind.Ghost ? 14 : k == EchoMob.Kind.Snake ? 11 : k == EchoMob.Kind.Slime ? 9 : k == EchoMob.Kind.Mushroom ? 7 : 6;
        Foe MakeFoe(EchoMob m)
        {
            Stats(m.kind, out int w, out int s);
            return new Foe { mob = m, tr = m.transform, tg = m.GetComponent<EchoTarget>(), weak = w, shield = s, shieldMax = s, origin = m.transform.position, name = Label(m.kind), speed = FoeSpeed(m.kind) };
        }
        static string Label(EchoMob.Kind k) => k == EchoMob.Kind.Snake ? "星痕狐" : k == EchoMob.Kind.Bat ? "晶鸣鸟" : k == EchoMob.Kind.Slime ? "苔绒团" : k == EchoMob.Kind.Beetle ? "岩壳龟" : k == EchoMob.Kind.Ghost ? "浅层雾影" : k == EchoMob.Kind.Mushroom ? "孢子花兽" : "铃尾兔";

        // ------------------------------------------------------------------ the stage
        /// <summary>Slot positions for a stage centred on c: wide triangle formation with zero silhouette overlap.</summary>
        Vector3 PartySlot(Vector3 c, int i) { float[] x = { -3.25f, -4.45f, -5.25f }, z = { -0.15f, 0.62f, -0.95f }; int k = Mathf.Min(i, 2); return c + R * x[k] + F * z[k]; }
        Vector3 FoeSlot(Vector3 c, int i, int n)
        {
            if (n == 1) return c + R * 2.55f;
            if (n == 2) return c + R * (2.20f + i * 1.40f) + F * (i == 0 ? -0.55f : 0.65f);
            float[] fx = { 2.15f, 3.25f, 4.35f };
            float[] fz = { -0.82f, 0.78f, -0.12f };
            int k = Mathf.Min(i, 2);
            return c + R * fx[k] + F * fz[k];
        }

        bool StageOk(Vector3 c, int n)
        {
            for (int i = 0; i < 3; i++) if (!Walkable(c, PartySlot(c, i))) return false;
            for (int i = 0; i < n; i++) if (!Walkable(c, FoeSlot(c, i, n))) return false;
            var cp = CamPos(c); var cc = c + Vector3.up * 1f;
            if (Blocked(cp, cc)) return false;
            for (int i = 0; i < 3; i++) if (Blocked(cp, PartySlot(c, i) + Vector3.up * 1f)) return false;
            for (int i = 0; i < n; i++) if (Blocked(cp, FoeSlot(c, i, n) + Vector3.up * 1f)) return false;
            return true;
        }
        const float StageWidth = 11.4f, StagePitch = 8.8f;
        /// <summary>Where the battle camera will sit for a stage centred on c (matching EchoCamera's low 3/4 horizon-revealing diorama rig).</summary>
        Vector3 CamPos(Vector3 c)
        {
            var cam = Camera.main; float fov = cam ? cam.fieldOfView : 15f, asp = cam ? cam.aspect : 1.78f, yaw = cam ? cam.transform.eulerAngles.y : 0f;
            float th = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * asp, dist = StageWidth * 0.5f * 1.1f / th;
            return (c + R * 0.15f + Vector3.up * 0.72f) - Quaternion.Euler(StagePitch, yaw - 11f, 0f) * Vector3.forward * dist;
        }
        /// <summary>True when a solid prop sits between the camera and the point (a stall, a wall) so the fight would be hidden.</summary>
        static bool Blocked(Vector3 from, Vector3 to)
        {
            var d = to - from; float len = d.magnitude; if (len < 0.1f) return false;
            foreach (var h in Physics.RaycastAll(from, d / len, len - 0.6f, ~0, QueryTriggerInteraction.Ignore))
            {
                var c = h.collider; if (!c || c.isTrigger) continue;
                if (c.GetComponentInParent<EchoMob>() || c.GetComponentInParent<EchoPlayer>() || c.GetComponentInParent<EchoNpc>() || c.GetComponentInParent<EchoPet>()) continue;
                if (h.point.y < Mathf.Min(from.y, to.y) - 0.1f && h.point.y < 0.6f) continue;   // low ground clutter doesn't hide anything
                return true;
            }
            return false;
        }
        static bool Walkable(Vector3 a, Vector3 b) { b.y = EchoTerrain.Height(b.x, b.z); a.y = EchoTerrain.Height(a.x, a.z); return Mathf.Abs(b.y - a.y) < 0.7f && EchoTerrain.CanStep(a, b); }

        Vector3 PickStage(Vector3 heroPos)
        {
            var cam = Camera.main;
            if (cam) { R = cam.transform.right; R.y = 0; R = R.sqrMagnitude < 0.01f ? Vector3.right : R.normalized; F = cam.transform.forward; F.y = 0; F = F.sqrMagnitude < 0.01f ? Vector3.forward : F.normalized; }
            var basePt = heroPos - PartySlot(Vector3.zero, 0);   // the hero's own slot lands on where it stands
            if (StageOk(basePt, foes.Count)) return basePt;
            foreach (float r in new[] { 2.5f, 5f, 8f, 11f })
                for (int a = 0; a < 12; a++)
                {
                    float ang = a * Mathf.PI / 6f; var c = basePt + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * r; c.y = EchoTerrain.Height(c.x, c.z);
                    if (StageOk(c, foes.Count) && Walkable(heroPos, PartySlot(c, 0))) return c;
                }
            Debug.Log("[Battle] no clear stage found, using the hero's spot"); return basePt;
        }

        readonly List<GameObject> hiddenGo = new();
        void HideBystanders(Vector3 c)
        {
            hiddenGo.Clear();
            void Hide(Component k) { if (!k || !k.gameObject.activeSelf) return; k.gameObject.SetActive(false); hiddenGo.Add(k.gameObject); }
            foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None)) if (Vector3.Distance(n.transform.position, c) < 14f) Hide(n);
            foreach (var n in FindObjectsByType<EchoQuestGiver>(FindObjectsSortMode.None)) if (Vector3.Distance(n.transform.position, c) < 14f) Hide(n);
            foreach (var n in FindObjectsByType<EchoShopkeeper>(FindObjectsSortMode.None)) if (Vector3.Distance(n.transform.position, c) < 14f) Hide(n);
            foreach (var p in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) if (Vector3.Distance(p.transform.position, c) < 14f) Hide(p);
            foreach (var m in new List<EchoMob>(EchoMob.All)) if (m && !foes.Exists(f => f.mob == m) && Vector3.Distance(m.transform.position, c) < 14f) Hide(m);
        }
        readonly List<KeyValuePair<Renderer, UnityEngine.Rendering.ShadowCastingMode>> faded = new();
        /// <summary>Bushes, lamp posts, stall roofs between the battle camera and any stage slot stop drawing (they keep casting shadows) so nobody is hidden behind scenery.</summary>
        void HideOccluders(Vector3 c)
        {
            faded.Clear(); var cp = CamPos(c); var stageAim = c + Vector3.up * 0.85f;
            Vector3 camDir = (stageAim - cp).normalized; float stageDist = Vector3.Distance(cp, stageAim);
            var pts = new List<Vector3>();
            for (int i = 0; i < 3; i++) pts.Add(PartySlot(c, i)); for (int i = 0; i < foes.Count; i++) pts.Add(FoeSlot(c, i, foes.Count));
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) continue;
                var b = r.bounds; var sz = b.size;
                if (sz.y > 7f || sz.x > 7f || sz.z > 7f || (sz.y < 0.35f && sz.x > 1.5f)) continue;   // buildings and the ground stay
                float distToCam = Vector3.Distance(b.center, cp);
                float along = Vector3.Dot(b.center - cp, camDir);
                bool inStageZone = Vector3.Distance(b.center, c) <= 18f;
                // Hide any foreground bush/shrub anywhere along the telephoto cone between camera and stage!
                Vector3 radial = (b.center - cp) - camDir * along;
                bool inForegroundCone = along > 1.5f && along < stageDist - 1.2f && radial.magnitude < along * 0.28f + Mathf.Max(b.extents.x, b.extents.z);
                if (!inStageZone && !inForegroundCone) continue;
                bool hit = inForegroundCone; b.Expand(0.4f);
                foreach (var q in pts)
                {
                    foreach (float hy in new[] { 0.3f, 0.9f, 1.6f })
                    {
                        var a = q + Vector3.up * hy; var d = a - cp; float len = d.magnitude;
                        if (b.Contains(a) || (b.IntersectRay(new Ray(cp, d / len), out float t) && t < len - 0.3f)) { hit = true; break; }
                    }
                    if (hit) break;
                }
                if (!hit) continue;
                faded.Add(new KeyValuePair<Renderer, UnityEngine.Rendering.ShadowCastingMode>(r, r.shadowCastingMode)); r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            }
        }
        void ShowOccluders() { foreach (var kv in faded) if (kv.Key) kv.Key.shadowCastingMode = kv.Value; faded.Clear(); }
        void ShowBystanders() { foreach (var g in hiddenGo) if (g) g.SetActive(true); hiddenGo.Clear(); }

        Member MakeAlly(AllyDef d, Vector3 pos, int lv = 1)
        {
            var root = new GameObject("ally-" + d.id); root.transform.position = pos;
            var a = new GameObject("art"); a.transform.SetParent(root.transform, false); var sr = a.AddComponent<SpriteRenderer>();
            if (d.sheet.StartsWith("critter-"))
            {
                var pf = EchoPixelFx.Attach(a, d.sheet, 1f, true, false, 0f, false, 21); if (!pf) { Destroy(root); return null; }
                pf.SetHeight(pf.FrameHeightPx * d.px * d.size); pf.Occlude(0.1f);
            }
            else
            {
                var t = Resources.Load<Texture2D>("Mobs/" + d.sheet); if (!t) { Destroy(root); return null; }
                t.filterMode = FilterMode.Point;
                sr.sprite = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.06f), t.height);
                var sh = Shader.Find("Echo/SpriteLit");
                sr.sharedMaterial = sh ? new Material(sh) { mainTexture = t } : new Material(Shader.Find("Sprites/Default")) { mainTexture = t };
                sr.sortingOrder = 21; sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                a.transform.localScale = Vector3.one * d.size; a.AddComponent<EchoBillboard>();
            }
            var sd = new GameObject("shadow"); sd.transform.SetParent(root.transform, false); sd.transform.localPosition = Vector3.up * 0.03f; sd.transform.rotation = Quaternion.Euler(90, 0, 0);
            sd.transform.localScale = new Vector3(0.9f, 0.55f, 1); var ss = sd.AddComponent<SpriteRenderer>(); ss.sprite = EchoFx.Disc; ss.sharedMaterial = EchoFx.Glow; ss.color = new Color(0, 0, 0, 0.38f); ss.sortingOrder = 19;
            float sc = 1f + (lv - 1) * 0.14f;
            int maxHp = Mathf.RoundToInt(d.hp * sc), maxMp = Mathf.RoundToInt(d.mp * (1f + (lv - 1) * 0.08f));
            return new Member { tr = root.transform, go = root, name = d.id, lv = lv, hp = maxHp, max = maxHp, mp = maxMp, mpMax = maxMp, atk = Mathf.RoundToInt(d.atk * sc), speed = d.speed, skills = d.skills, sr = sr };
        }

        static AllyDef AllyForRecord(PetRecord rec)
        {
            string sp = rec.species ?? "铃尾兔";
            if (sp.Contains("游魂") || sp.Contains("雾影"))
                return new AllyDef { id = sp, sheet = "critter-ghost", px = 0.025f, size = 1.6f, hp = 58, mp = 28, atk = 11, speed = 14, skills = new[] { new Skill("风刃", Wind, 6, 22), new Skill("火球", Fire, 6, 22) } };
            if (sp.Contains("史莱姆") || sp.Contains("苔绒团"))
                return new AllyDef { id = sp, sheet = "critter-slime", px = 0.026f, size = 1.3f, hp = 78, mp = 24, atk = 9, speed = 9, skills = new[] { new Skill("水弹", Water, 6, 20), new Skill("治愈", -1, 8, 30, true) } };
            if (sp.Contains("蝙蝠") || sp.Contains("晶鸣鸟"))
                return new AllyDef { id = sp, sheet = "critter-bat", px = 0.025f, size = 1.25f, hp = 56, mp = 24, atk = 12, speed = 15, skills = new[] { new Skill("雷鸣风刃", Wind, 6, 24), new Skill("水弹", Water, 6, 19) } };
            if (sp.Contains("蛇") || sp.Contains("星痕狐"))
                return new AllyDef { id = sp, sheet = "critter-snake", px = 0.022f, size = 1.4f, hp = 64, mp = 24, atk = 13, speed = 12, skills = new[] { new Skill("火球", Fire, 6, 23), new Skill("风刃", Wind, 6, 20) } };
            if (sp.Contains("孢子") || sp.Contains("菇") || sp.Contains("花兽"))
                return new AllyDef { id = sp, sheet = "mushroom_a", px = 0.02f, size = 1.0f, hp = 82, mp = 24, atk = 10, speed = 7, skills = new[] { new Skill("火球", Fire, 6, 21), new Skill("治愈", -1, 8, 34, true) } };
            if (sp.Contains("甲壳") || sp.Contains("苔兽") || sp.Contains("岩壳"))
                return new AllyDef { id = sp, sheet = "beetle_a", px = 0.02f, size = 1.05f, hp = 94, mp = 18, atk = 13, speed = 7, skills = new[] { new Skill("岩水弹", Water, 6, 22), new Skill("治愈", -1, 8, 28, true) } };
            if (sp.Contains("铃尾兔"))
                return new AllyDef { id = sp, sheet = "critter-wisp", px = 0.025f, size = 1.4f, hp = 62, mp = 26, atk = 10, speed = 14, skills = new[] { new Skill("电光风刃", Wind, 6, 22), new Skill("治愈", -1, 8, 28, true) } };
            if (sp.Contains("青蛙")) return Allies[1];
            return Allies[0];
        }

        void BuildRoundQueue(bool ambushFirst)
        {
            roundQueue.Clear();
            var tmp = new List<(Ent e, int score)>();
            for (int i = 0; i < party.Count; i++)
            {
                var m = party[i]; if (!m.Alive) continue;
                int prio = (m.defendNextFirst ? 1000 : 0) + (ambushFirst ? 40 : 0);
                m.defendNextFirst = false;
                tmp.Add((m, prio + m.speed * 4 + (party.Count - i)));
            }
            for (int i = 0; i < foes.Count; i++)
            {
                var f = foes[i]; if (!f.Alive) continue;
                int prio = ambushFirst ? -40 : 0;
                tmp.Add((f, prio + f.speed * 4 + (foes.Count - i)));
            }
            tmp.Sort((a, b) => b.score.CompareTo(a.score));
            foreach (var it in tmp) roundQueue.Add(it.e);
            queueCursor = 0;
        }

        // ------------------------------------------------------------------ the battle
        IEnumerator Run(bool ambush)
        {
            var hero = pl.transform; var heroStart = hero.position;
            Vector3 worldAwayDir = foes.Count > 0 && foes[0].tr ? (heroStart - foes[0].tr.position) : Vector3.back;
            worldAwayDir.y = 0f; worldAwayDir = worldAwayDir.sqrMagnitude > 0.01f ? worldAwayDir.normalized : Vector3.back;

            // ---- 1. Encounter pre-cut transition: crisp alert glint + gold-rimmed diamond iris shutter closes (0.26 s)
            EchoSfx.Play("alert", 0.7f); Say(ambush ? "先手！" : "遭遇！");
            phase = Phase.None;
            for (float t = 0f; t < 0.26f; t += Time.unscaledDeltaTime)
            {
                float u = Mathf.Clamp01(t / 0.26f);
                shutter = InOutCubic(u);
                flash = Mathf.Max(0f, 0.32f * (1f - t / 0.11f));
                yield return null;
            }
            shutter = 1f; flash = 0f;

            // ---- 2. Behind full shutter: mount clean biome-matched EchoBattleStage (-750, 0, 0), hide world follower pets & stage all fighters
            hiddenGo.Clear();
            foreach (var p in FindObjectsByType<EchoPet>(FindObjectsSortMode.None))
                if (p && p.gameObject.activeSelf) { p.gameObject.SetActive(false); hiddenGo.Add(p.gameObject); }
            R = Vector3.right; F = Vector3.forward;
            EchoBattleVfx.PrewarmAll();
            stage = EchoBattleStage.Enter(heroStart);
            stageSet = true;

            // the party: protagonist (custom PlayerName) + actually captured EchoTeam companions (test flag -battleallies falls back to Allies)
            pendingAutoDeployIndex = -1;
            var hm = new Member { hero = true, tr = hero, sr = hero.GetComponentInChildren<SpriteRenderer>(), name = EchoStory.PlayerName, atk = EchoStory.Has("talk_father") ? 18 : 12, speed = 11, skills = HeroSkills }; party.Add(hm);
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noallies") < 0)
            {
                var recs = EchoTeam.Records;
                if (recs != null && recs.Count > 0)
                {
                    var picked = new List<PetRecord>();
                    int actIdx = EchoTeam.ActiveIndex >= 0 ? Mathf.Clamp(EchoTeam.ActiveIndex, 0, recs.Count - 1) : 0;
                    if (recs[actIdx] != null) picked.Add(recs[actIdx]);
                    for (int i = 0; i < recs.Count && picked.Count < 2; i++) if (i != actIdx && recs[i] != null) picked.Add(recs[i]);
                    for (int i = 0; i < picked.Count; i++)
                    {
                        var a = MakeAlly(AllyForRecord(picked[i]), PartySlot(stage, i + 1), Mathf.Max(1, picked[i].level));
                        if (a != null) { party.Add(a); a.go.SetActive(false); }
                    }
                }
                else if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-battleallies") >= 0)
                {
                    for (int i = 0; i < Allies.Length; i++) { var a = MakeAlly(Allies[i], PartySlot(stage, i + 1)); if (a != null) { party.Add(a); a.go.SetActive(false); } }
                }
            }
            line.Clear(); line.AddRange(party);
            for (int i = 0; i < party.Count; i++) { var p = PartySlot(stage, i); p.y = EchoTerrain.Height(p.x, p.z); party[i].slot = p; if (!party[i].hero) Step(party[i].tr, p); }

            // Stage-local entry positions so fighters leap in cleanly on the BattleStage (foes[i].origin keeps the Valley return position!)
            var fs = new Vector3[foes.Count]; var foeEntry = new Vector3[foes.Count]; var landed = new bool[foes.Count];
            for (int i = 0; i < foes.Count; i++)
            {
                fs[i] = FoeSlot(stage, i, foes.Count); fs[i].y = EchoTerrain.Height(fs[i].x, fs[i].z);
                foeEntry[i] = fs[i] + R * 4.4f; foeEntry[i].y = EchoTerrain.Height(foeEntry[i].x, foeEntry[i].z);
                foes[i].tr.position = foeEntry[i];
                foes[i].mob.BattleFace(party[0].slot);
            }
            var hs = party[0].slot - R * 1.4f; hs.y = EchoTerrain.Height(hs.x, hs.z);
            Step(hero, hs);
            pl.Aim(fs[0], "battle_idle_", -1f);

            bool[] shown = new bool[party.Count];
            introK = 1f; introPush = 0.8f; bars = 1f; needCut = true; Cam(party[0], 0f);
            yield return null; // 1 frame behind closed shutter so EchoCamera cuts cleanly onto the stage

            // ---- 3. Iris shutter opens (0.32s) as camera unwinds from hero close-up into 14.5° 3/4 wide stage framing
            const float Rel = 1.25f;
            for (float t = 0; t < Rel + 0.12f; t += Time.deltaTime)
            {
                shutter = 1f - OutCubic(Mathf.Clamp01(t / 0.32f));
                float k = Mathf.Clamp01(t / Rel);
                introK = 1f - OutQuart(k); introPush = 1f;
                bars = t < 0.6f ? 1f : 1f - InOutCubic(Mathf.Clamp01((t - 0.6f) / 0.45f));
                Step(hero, Vector3.Lerp(hs, party[0].slot, OutBack(Mathf.Clamp01((t - 0.05f) / 0.55f))));
                for (int i = 0; i < foes.Count; i++)
                {
                    float kk = Mathf.Clamp01((t - (0.04f + 0.14f * i)) / 0.65f); var p = Vector3.Lerp(foeEntry[i], fs[i], InOutSine(kk));
                    p.y = Mathf.Lerp(foeEntry[i].y, fs[i].y, kk) + Mathf.Sin(kk * Mathf.PI) * 1.45f; foes[i].tr.position = p;
                    if (kk >= 1f && !landed[i]) { landed[i] = true; EchoPixelFx.Play("poof", fs[i], 1.4f); EchoSfx.Play("hit", 0.35f, 0.7f + 0.15f * i); EchoCamera.Punch(0.02f, 0.18f); }
                }
                for (int i = 1; i < party.Count; i++) if (!shown[i] && t >= 0.38f + 0.14f * i) { shown[i] = true; if (party[i].go) party[i].go.SetActive(true); EchoPixelFx.Play("poof", party[i].tr.position, 2.2f); }
                pl.Aim(foes[0].tr.position, "battle_idle_", -1f); yield return null;
            }
            for (int i = 0; i < foes.Count; i++) foes[i].tr.position = fs[i];
            for (int i = 1; i < party.Count; i++) if (!shown[i] && party[i].go) { party[i].go.SetActive(true); }
            Step(hero, party[0].slot); introK = 0f; introPush = 0f; bars = 0f; flash = 0f; shutter = 0f; acting = null;
            pl.Aim(foes[0].tr.position, "battle_idle_", 0f);
            yield return new WaitForSeconds(0.2f);

            bool fled = false; bool firstRoundAmbush = ambush;
            while (true)
            {
                round++;
                if (round > 1) Bp = Mathf.Min(3, Bp + 1);
                BuildRoundQueue(firstRoundAmbush);
                firstRoundAmbush = false;
                for (queueCursor = 0; queueCursor < roundQueue.Count; queueCursor++)
                {
                    var actor = roundQueue[queueCursor];
                    if (actor == null || !actor.Alive || HeroDown() || AllDown()) continue;
                    if (actor is Member m)
                    {
                        cur = m; m.defend = false; boostLvl = 0; choice = -1; phase = Phase.Busy; TickMemberTurnStart(m);
                        yield return TurnIn(m);
                        phase = Phase.Menu; menu = 0; magicSel = 0; subIsItem = false;
                        while (choice < 0) yield return null;
                        phase = Phase.Busy;
                        if (choice == 4)
                        {
                            EchoBattleVfx.ClearStandingBoostAura();
                            SetStageDim(0f, 0.22f);
                            if (Random.value < 0.7f) { fled = true; break; }
                            Say("没跑掉！"); EchoSfx.Play("chip", 0.6f); yield return new WaitForSeconds(0.5f);
                        }
                        else if (choice == 3)
                        {
                            EchoBattleVfx.ClearStandingBoostAura();
                            SetStageDim(0f, 0.22f);
                            m.defend = true; m.defendNextFirst = true;
                            m.Mana = Mathf.Min(m.ManaMax, m.Mana + 4); Bp = Mathf.Min(3, Bp + 1);
                            EchoDamageNumber.Show(m.tr.position + Vector3.up * 2.3f, "防御 BP+1 MP+4", EchoDamageNumber.Style.Info, new Color(.8f, .92f, 1f));
                            EchoSfx.Play("chip", 0.6f, 0.85f); yield return new WaitForSeconds(0.5f);
                        }
                        else
                        {
                            yield return MemberAct(m, (choice == 1 || choice == 2) ? choiceSkill : null, cands.Count > choiceTarget ? cands[choiceTarget] : null);
                            EchoBattleVfx.ClearStandingBoostAura();
                            SetStageDim(0f, 0.24f);
                        }
                        cur = null; acting = null;
                        if (fled || AllDown() || HeroDown()) break;
                        yield return new WaitForSeconds(0.1f);
                    }
                    else if (actor is Foe u)
                    {
                        cur = null;
                        Cam(u, 0.1f);
                        if (u.broken)
                        {
                            if (!u.recover) { u.recover = true; EchoDamageNumber.Show(u.tr.position + Vector3.up * 1.6f, "击破中…", EchoDamageNumber.Style.Info, new Color(.8f, .85f, 1f)); yield return new WaitForSeconds(0.6f); continue; }
                            u.broken = false; u.recover = false; u.shield = u.shieldMax; u.mob.Tint(Color.white);
                            EchoDamageNumber.Show(u.tr.position + Vector3.up * 1.6f, "恢复", EchoDamageNumber.Style.Info); yield return new WaitForSeconds(0.35f);
                        }
                        yield return FoeAct(u); TickFoeTurnEnd(u);
                        Cam(null, 0f);
                        if (HeroDown()) break;
                    }
                }
                cur = null; acting = null;
                if (fled || AllDown() || HeroDown()) break;
            }

            // ---- end: celebrate / flee / defeat on stage, then crisp shutter transition back to exact Valley spot
            phase = Phase.Busy; acting = null; cur = null; actZoom = 0f;
            bool heroWasDown = HeroDown();
            if (heroWasDown)
            {
                Say("败北…");
                while (vit && vit.Hp <= 0) yield return null;
                yield return new WaitForSeconds(0.8f);
                cooldown = Time.time + 8f;
            }
            else if (fled)
            {
                Say("逃走了！"); cooldown = Time.time + 6f;
                yield return new WaitForSeconds(0.55f);
            }
            else
            {
                Mp = Mathf.Min(MpMax, Mp + 10); Say("战斗胜利！"); EchoSfx.Play("revive", 0.6f, 1.3f); cooldown = Time.time + 2f;
                pl.PlayClip("interact_" + pl.Facing); yield return new WaitForSeconds(1.1f);
            }

            // Close diamond iris shutter (0.22 s)
            phase = Phase.None;
            ResetCinematicVfx();
            if (Time.timeScale < .5f) Time.timeScale = 1f; hitFlash = 0f; curOn = false;
            for (float t = 0f; t < 0.22f; t += Time.unscaledDeltaTime) { shutter = InOutCubic(Mathf.Clamp01(t / 0.22f)); yield return null; }
            shutter = 1f;

            // Behind shutter: tear down stage, restore hero & foes cleanly to Valley, instant cut follow camera
            foreach (var m in party) if (!m.hero && m.go) Destroy(m.go);
            party.Clear();
            stageSet = false;
            EchoBattleStage.Exit();
            ShowBystanders(); ShowOccluders();

            foreach (var u in foes)
                if (u.tr) u.tr.position = heroWasDown && u.mob ? u.mob.Home : u.origin;

            if (!heroWasDown && hero)
            {
                Vector3 ret = heroStart;
                ret.y = EchoTerrain.Height(ret.x, ret.z);
                if (fled)
                {
                    Vector3 back = ret + worldAwayDir * 2.6f; back.y = EchoTerrain.Height(back.x, back.z);
                    if (Walkable(ret, back)) ret = back;
                }
                hero.position = ret;
                Physics.SyncTransforms();
            }

            EchoCamera.BattleExitCut(); EchoDof.Focus = null;
            yield return null; // 1 frame behind closed shutter for Main Camera to settle on Valley

            // Open diamond iris shutter onto the Valley (0.24 s)
            for (float t = 0f; t < 0.24f; t += Time.unscaledDeltaTime) { shutter = 1f - OutCubic(Mathf.Clamp01(t / 0.24f)); yield return null; }
            shutter = 0f;
            Active = false; EchoHud.Visible = true; EchoPlayer.Locked = false; pl.Busy = false;
            if (pendingAutoDeployIndex >= 0 && pendingAutoDeployIndex < EchoTeam.Records.Count)
            {
                EchoTeam.Deploy(pendingAutoDeployIndex);
                EchoHud.Toast("新伙伴 " + EchoTeam.Records[pendingAutoDeployIndex].species + " 已随行出战！");
                pendingAutoDeployIndex = -1;
            }
            foreach (var u in foes) if (u.Alive && !fled && !heroWasDown) u.mob.Provoke();
        }

        bool AllDown() { foreach (var u in foes) if (u.Alive) return false; return true; }
        bool HeroDown() => vit && vit.Hp <= 0;

        // ------------------------------------------------------------------ party actions
        void Pose(Member m, string prefix, Vector3 at) { if (m.hero) { pl.Aim(at, prefix, 0f); pl.PlayClip(prefix + pl.Facing); } }
        static void Step(Transform t, Vector3 p) { p.y = EchoTerrain.Height(p.x, p.z); t.position = p; }
        // the depth of field focuses on the middle of the stage (not on whoever acts) so everybody on the stage stays in the sharp band; only the scenery blurs
        Transform focusAnchor;
        void FocusStage() { if (!focusAnchor) { focusAnchor = new GameObject("battle-focus").transform; focusAnchor.SetParent(transform, false); } focusAnchor.position = stage; EchoDof.Focus = focusAnchor; }
        void Cam(Ent e, float zoom)
        {
            acting = e; actZoom = zoom; FocusStage();
            if (e is Foe) turnYaw = 6f;
            else { int ix = e is Member mm ? party.IndexOf(mm) : -1; turnYaw = ix == 1 ? -14f : ix == 2 ? -8f : -11f; }
        }

        IEnumerator MemberAct(Member m, Skill sk, Ent target)
        {
            if (target == null || !target.Alive) { target = foes.Find(f => f.Alive); if (target == null) yield break; }
            var tr = m.tr; var start = tr.position; var tp = target.tr.position; if (m.hero) pl.Busy = true; Cam(m, 0.05f);
            if (sk != null && sk.isItem)
            {
                Pose(m, "interact_", tp); yield return new WaitForSeconds(0.25f);
                if (sk.itemId == "potion" && Items.TryConsume("potion"))
                {
                    var tm = (Member)target;
                    int healAmt = Mathf.RoundToInt(sk.power * (1f + 0.5f * Mathf.Max(0, hits - 1)));
                    EchoBattleVfx.PlayHeal(tm.tr.position);
                    EchoSfx.Play("revive", 0.5f);
                    if (tm.hero) vit.Heal(healAmt); else { tm.hp = Mathf.Min(tm.max, tm.hp + healAmt); EchoDamageNumber.Show(tm.tr.position + Vector3.up * 2.2f, "+" + healAmt, EchoDamageNumber.Style.Heal); }
                    yield return new WaitForSeconds(0.45f);
                }
                else if (sk.itemId == "trap" && Items.TryConsume("trap"))
                {
                    var foe = (Foe)target;
                    float hpRatio = Mathf.Clamp01((float)foe.HpNow / Mathf.Max(1, foe.HpMax));
                    bool firstCaptureTutorial = !EchoStory.Has("first_capture");
                    float chance = firstCaptureTutorial
                        ? 1.0f
                        : Mathf.Clamp01(0.42f + 0.45f * (1f - hpRatio) + (foe.broken ? 0.35f : 0f) + 0.15f * Mathf.Max(0, hits - 1));
                    EchoBattleVfx.PlayHeal(foe.tr.position); EchoSfx.Play("chip", 0.55f, 1.3f);
                    yield return new WaitForSeconds(0.35f);
                    if (Random.value <= chance)
                    {
                        EchoTeam.Add(foe.name, foe.lv, 0);
                        if (EchoTeam.DeployedId < 0) pendingAutoDeployIndex = EchoTeam.Records.Count - 1;
                        EchoStory.Fire("first_capture");
                        EchoStory.Fire("captured_" + foe.name);
                        EchoDamageNumber.Show(foe.tr.position + Vector3.up * 1.4f, "契约共鸣 · 捕获成功！", EchoDamageNumber.Style.Heal, new Color(0.55f, 1f, 0.78f));
                        EchoSfx.Play("revive", 0.75f, 1.25f);
                        EchoQuest.Progress(foe.name);
                        if (foe.tg) { Allow = true; foe.tg.Hit(foe.HpNow + 999, Vector3.zero, false, 1, false); Allow = false; }
                        if (foe.mob) foe.mob.gameObject.SetActive(false);
                    }
                    else
                    {
                        EchoDamageNumber.Show(foe.tr.position + Vector3.up * 1.4f, "挣脱了！削弱或破盾后再试", EchoDamageNumber.Style.Info, new Color(1f, 0.78f, 0.5f));
                    }
                    yield return new WaitForSeconds(0.45f);
                }
            }
            else if (IsSelfBuffSkill(sk))
            {
                yield return ExecuteSelfBuff(m, sk);
            }
            else if (sk != null && sk.heal)
            {
                var tm = (Member)target; m.Mana -= sk.cost; Pose(m, "cast_", tp);
                var castDir = (tm.tr.position - start); castDir.y = 0; if (castDir.sqrMagnitude > 0.001f) castDir.Normalize();
                var baseScale = tr.localScale;
                Cam(m, 0.09f);
                EchoSfx.Play("chip", 0.35f, 1.35f);
                for (float t = 0; t < 0.22f; t += Time.deltaTime)
                {
                    float k = OutCubic(t / 0.22f);
                    tr.localScale = Vector3.Scale(baseScale, new Vector3(1f - 0.06f * k, 1f + 0.08f * k, 1f));
                    Step(tr, start - castDir * (0.14f * k));
                    yield return null;
                }
                tr.localScale = baseScale; Step(tr, start);
                Cam(tm, 0.14f);
                int healAmt = Mathf.RoundToInt(sk.power * (1f + 0.5f * Mathf.Max(0, hits - 1)));
                EchoBattleVfx.PlayHeal(tm.tr.position);
                EchoCamera.Punch(0.025f, 0.25f);
                EchoSfx.Play("revive", 0.5f);
                if (tm.hero) vit.Heal(healAmt); else { tm.hp = Mathf.Min(tm.max, tm.hp + healAmt); EchoDamageNumber.Show(tm.tr.position + Vector3.up * 2.2f, "+" + healAmt, EchoDamageNumber.Style.Heal); }
                yield return new WaitForSeconds(0.45f);
            }
            else
            {
                var foe = (Foe)target; int elem = sk != null ? sk.elem : Phys; bool magic = sk != null && !IsMeleeSwordSkill(sk);
                var dir = tp - start; dir.y = 0; var fwd = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.right;
                var baseScale = tr.localScale;
                if (magic)
                {
                    m.Mana -= sk.cost; Pose(m, "cast_", tp); Cam(m, 0.12f);
                    SetStageDim(0.55f + 0.12f * Mathf.Clamp(boostLvl, 0, 3), 0.16f);

                    var pullBack = start - fwd * 0.28f; pullBack.y = EchoTerrain.Height(pullBack.x, pullBack.z);
                    var handAnchor = new GameObject("BattleCastHandAnchor");
                    Vector3 handBase = tr.position + Vector3.up * 1.02f + fwd * 0.50f;
                    handAnchor.transform.position = handBase;
                    handAnchor.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
                    var handCharge = EchoBattleVfx.AttachChargeVisual(handAnchor.transform, elem, isCastElement: false, scale: 1.12f + 0.16f * boostLvl);
                    EchoSfx.Play("chip", 0.42f, 1.15f + elem * 0.12f + boostLvl * 0.08f);
                    for (float t = 0; t < 0.24f; t += Time.deltaTime)
                    {
                        float k = OutCubic(t / 0.24f);
                        Step(tr, Vector3.Lerp(start, pullBack, k));
                        tr.localScale = Vector3.Scale(baseScale, new Vector3(1f + 0.10f * k, 1f - 0.09f * k, 1f));
                        handAnchor.transform.position = tr.position + Vector3.up * 1.02f + fwd * 0.50f;
                        if (handCharge) handCharge.SetChargeProgress(0.35f + 0.65f * k, 0.20f + 0.50f * k);
                        yield return null;
                    }
                    for (float t = 0; t < 0.09f; t += Time.deltaTime) // forceful peak compression hold
                    {
                        float sq = t / 0.09f;
                        Vector3 jit = Random.insideUnitSphere * (0.025f * sq);
                        handAnchor.transform.position = tr.position + Vector3.up * 1.02f + fwd * 0.50f + jit;
                        if (handCharge) handCharge.SetChargeProgress(1f, 0.70f + 0.30f * sq);
                        yield return null;
                    }
                    var launchPos = start + fwd * 0.30f; launchPos.y = EchoTerrain.Height(launchPos.x, launchPos.z);
                    for (float t = 0; t < 0.05f; t += Time.deltaTime)
                    {
                        float k = OutQuart(t / 0.05f);
                        Step(tr, Vector3.Lerp(pullBack, launchPos, k));
                        tr.localScale = Vector3.Scale(baseScale, new Vector3(1f - 0.08f * (1f - k), 1f + 0.10f * (1f - k), 1f));
                        handAnchor.transform.position = tr.position + Vector3.up * 1.02f + fwd * 0.50f;
                        yield return null;
                    }
                    tr.localScale = baseScale; Step(tr, launchPos);
                    EchoBattleVfx.ReleaseProjectileVisual(handCharge);
                    Destroy(handAnchor);
                    EchoBattleVfx.ClearStandingBoostAura();
                    Cam(foe, 0.18f);
                    EchoCamera.Punch(0.055f + 0.015f * boostLvl, 0.38f);
                    EchoCamera.Kick(-fwd, 0.24f + 0.08f * boostLvl);
                    EchoSfx.Play(elem == Water ? "splash" : "whoosh", 0.74f, elem == Wind ? 1.48f : 1.08f);
                    yield return HitStop(0.055f + 0.015f * boostLvl);
                    for (int h = 0; h < hits; h++)
                    {
                        if (h > 0)
                        {
                            EchoCamera.Kick(-fwd, 0.12f);
                            EchoSfx.Play(elem == Water ? "splash" : "whoosh", 0.55f, elem == Wind ? 1.5f : 1.12f);
                            yield return new WaitForSeconds(0.14f);
                        }
                        yield return Fly(launchPos + Vector3.up * 1.0f + fwd * 0.35f, foe.tr.position + Vector3.up * 0.85f, elem, h, hits, boostLvl);
                        yield return Hurt(m, foe, elem, HeroDamageScale(m, sk));
                        yield return ApplyPostHitEffects(m, foe, elem, sk);
                    }
                    fxZoomTarget = 0f; fxRollTarget = 0f;
                    SetStageDim(0f, 0.28f);
                    for (float t = 0; t < 0.14f; t += Time.deltaTime) { Step(tr, Vector3.Lerp(launchPos, start, OutCubic(t / 0.14f))); yield return null; }
                    Step(tr, start);
                    yield return new WaitForSeconds(0.22f);
                }
                else
                {
                    var stop = tp - fwd * 1.35f; stop.y = EchoTerrain.Height(stop.x, stop.z);
                    Pose(m, "battle_idle_", tp); Cam(m, 0.08f);
                    if (boostLvl >= 2) SetStageDim(0.28f + 0.12f * boostLvl, 0.12f);
                    var back = start - fwd * 0.65f; back.y = EchoTerrain.Height(back.x, back.z);
                    for (float t = 0; t < 0.14f; t += Time.deltaTime)
                    {
                        float k = OutCubic(t / 0.14f);
                        Step(tr, Vector3.Lerp(start, back, k));
                        tr.localScale = Vector3.Scale(baseScale, new Vector3(1f + 0.11f * k, 1f - 0.10f * k, 1f));
                        yield return null;
                    }
                    if (boost)
                    {
                        EchoSfx.Play("chip", 0.45f, 1.35f + boostLvl * 0.12f);
                    }
                    yield return new WaitForSeconds(0.07f); // coiled tension hold before dash
                    EchoBattleVfx.ClearStandingBoostAura();
                    EchoSfx.Play("whoosh", 0.58f, 1.38f);
                    var actorSpr = m.sr ? m.sr : SpriteOf(m);
                    Color afterTint = boostLvl >= 2 ? new Color(1f, 0.85f, 0.30f, 0.38f) : new Color(0.55f, 0.90f, 1f, 0.34f);
                    float afterTimer = 0f;
                    for (float t = 0; t < 0.09f; t += Time.deltaTime)
                    {
                        float k = OutQuart(t / 0.09f);
                        Step(tr, Vector3.Lerp(back, stop, k));
                        tr.localScale = Vector3.Scale(baseScale, new Vector3(1f - 0.08f * (1f - k), 1f + 0.08f * (1f - k), 1f));
                        if (boost)
                        {
                            afterTimer -= Time.deltaTime;
                            if (afterTimer <= 0f) { afterTimer = 0.04f; EchoBattleVfx.SpawnAfterimage(actorSpr, afterTint, 0.14f, 1.0f); }
                        }
                        yield return null;
                    }
                    tr.localScale = baseScale; Step(tr, stop); Cam(foe, 0.18f);
                    Pose(m, "attack_", tp); yield return new WaitForSeconds(0.09f);
                    for (int h = 0; h < hits; h++)
                    {
                        if (h > 0) { Pose(m, "attack_", tp); EchoSfx.Play("whoosh", 0.48f, 1.45f); yield return new WaitForSeconds(0.12f); }
                        var lunge = stop + fwd * 0.28f; lunge.y = EchoTerrain.Height(lunge.x, lunge.z);
                        for (float t = 0; t < 0.04f; t += Time.deltaTime) { Step(tr, Vector3.Lerp(stop, lunge, OutQuart(t / 0.04f))); yield return null; }
                        Step(tr, lunge);
                        yield return Hurt(m, foe, Phys, HeroDamageScale(m, sk));
                        yield return ApplyPostHitEffects(m, foe, Phys, sk);
                        for (float t = 0; t < 0.05f; t += Time.deltaTime) { Step(tr, Vector3.Lerp(lunge, stop, OutCubic(t / 0.05f))); yield return null; }
                        Step(tr, stop);
                    }
                    SetStageDim(0f, 0.24f);
                    yield return new WaitForSeconds(0.18f);
                    for (float t = 0; t < 0.20f; t += Time.deltaTime)
                    {
                        float k = OutCubic(t / 0.20f);
                        var p = Vector3.Lerp(stop, start, k);
                        p.y = EchoTerrain.Height(p.x, p.z) + Mathf.Sin(k * Mathf.PI) * 0.18f;
                        tr.position = p;
                        yield return null;
                    }
                    Step(tr, start);
                }
                tr.localScale = baseScale;
                if (m.hero) pl.Aim(foe.Alive ? foe.tr.position : tp, "battle_idle_", 0f);
            }
            if (m.hero) pl.Busy = false;
            if (m.Mana < 0) m.Mana = 0; hits = 1; Cam(null, 0f);
        }

        IEnumerator Fly(Vector3 a, Vector3 b, int elem, int hitIndex, int totalHits, int boostLevel)
        {
            bool finisher = boostLevel >= 2 && hitIndex == totalHits - 1;
            float baseScale = finisher ? 1.38f : 0.95f + 0.08f * boostLevel;

            var bolt = new GameObject("bolt-3d");
            bolt.transform.position = a;
            var rig = EchoBattleVfx.AttachProjectileVisual(bolt.transform, elem, false, baseScale);
            if (!rig)
            {
                var g = bolt.AddComponent<SpriteRenderer>(); g.sprite = EchoFx.Disc; g.sharedMaterial = EchoFx.Glow; g.sortingOrder = 70; g.color = ElemCol[elem]; bolt.transform.localScale = Vector3.one * 0.9f * baseScale;
                EchoBattleVfx.AttachProjectileLight(bolt.transform, elem);
            }

            Vector3 span = b - a;
            Vector3 flatDir = new Vector3(span.x, 0f, span.z);
            Vector3 tangent = flatDir.sqrMagnitude > 0.001f ? flatDir.normalized : Vector3.right;
            Vector3 side = Vector3.Cross(Vector3.up, tangent).normalized;
            float sideSign = (hitIndex % 2 == 0) ? 1f : -1f;
            float latAmp = totalHits > 1 ? sideSign * (0.36f + 0.14f * hitIndex) : 0f;

            if (finisher)
            {
                fxZoomTarget = 0.09f;
                fxRollTarget = sideSign * 3.5f;
            }

            float flightDur = finisher ? 0.17f : 0.14f;
            for (float t = 0; t < flightDur; t += Time.deltaTime)
            {
                float k = Mathf.Clamp01(t / flightDur);
                float ease = Mathf.Lerp(k, k * k, 0.55f);
                float arc = Mathf.Sin(k * Mathf.PI);
                Vector3 offset = side * (latAmp * arc) + Vector3.up * (arc * 0.35f);
                var next = Vector3.Lerp(a, b, ease) + offset;
                var fwd = next - bolt.transform.position;
                if (fwd.sqrMagnitude > 0.0001f)
                    bolt.transform.rotation = Quaternion.LookRotation(fwd.normalized);
                bolt.transform.position = next;
                bolt.transform.localScale = Vector3.one * Mathf.Lerp(0.88f, 1.08f, ease);
                yield return null;
            }
            if (rig) EchoBattleVfx.ReleaseProjectileVisual(rig);
            Destroy(bolt);
        }

        readonly Dictionary<Transform, Vector3> recoilOrigins = new Dictionary<Transform, Vector3>();
        readonly Dictionary<Transform, Coroutine> activeRecoils = new Dictionary<Transform, Coroutine>();

        IEnumerator RecoilTarget(Transform tr, Vector3 dir, int tier)
        {
            if (!tr) yield break;
            if (!recoilOrigins.TryGetValue(tr, out var basePos)) basePos = tr.position;
            recoilOrigins[tr] = basePos;
            float dist = tier == 2 ? 0.45f : tier == 1 ? 0.32f : 0.20f;
            var knockPos = basePos + dir * dist; knockPos.y = EchoTerrain.Height(knockPos.x, knockPos.z);
            for (float t = 0; t < 0.045f; t += Time.deltaTime)
            {
                if (!tr) yield break;
                Step(tr, Vector3.Lerp(basePos, knockPos, OutQuart(t / 0.045f)));
                yield return null;
            }
            for (float t = 0; t < 0.11f; t += Time.deltaTime)
            {
                if (!tr) yield break;
                Step(tr, Vector3.Lerp(knockPos, basePos, OutCubic(t / 0.11f)));
                yield return null;
            }
            if (tr) Step(tr, basePos);
            recoilOrigins.Remove(tr);
            activeRecoils.Remove(tr);
        }

        /// <summary>Damage one foe: weakness reveals itself and chips the shield, a broken foe takes more.</summary>
        IEnumerator Hurt(Member by, Foe u, int elem, int baseDmg)
        {
            if (!u.Alive) yield break;
            bool weak = (u.weak & (1 << elem)) != 0, justBroke = false;
            var at = u.tr.position + Vector3.up * 0.9f;
            if (weak)
            {
                u.known |= 1 << elem;
                if (u.shield > 0 && !u.broken) { u.shield--; if (u.shield == 0) { u.broken = true; u.recover = false; justBroke = true; } }
                EchoDamageNumber.Show(at + Vector3.up * 0.8f, "弱点", EchoDamageNumber.Style.Combo, ElemCol[elem]);
            }
            float mult = (weak ? 1.3f : 1f) * (u.broken && !justBroke ? 1.5f : 1f) * ((by.hero && (weak || u.broken) && EchoRunes.IsEquipped("heavy_break")) ? 1.3f : 1f) * Random.Range(0.92f, 1.08f);
            int dmg = Mathf.Max(1, Mathf.RoundToInt(baseDmg * mult)); var dir = u.tr.position - by.tr.position; dir.y = 0;
            EchoBattleVfx.PlayImpact(at, dir, elem, weak, justBroke, boostLvl);
            Allow = true; u.tg.Hit(dmg, dir.normalized, elem == Water, weak ? 2 : 1, justBroke); Allow = false;
            var foeSpr = u.spr ? u.spr : SpriteOf(u);
            if (foeSpr) EchoFeedbackHub.Hurt(foeSpr, dir, elem, weak || justBroke || boostLvl >= 2);
            if (justBroke)
            {
                if (by.hero && EchoRunes.IsEquipped("heavy_break")) Bp = Mathf.Min(3, Bp + 1);
                EchoDamageNumber.Show(at + Vector3.up * 1.55f, "击破！", EchoDamageNumber.Style.Combo, new Color(1f, 0.88f, 0.32f));
                EchoSfx.Play("break", 0.94f, 1.0f);
                EchoSfx.Play("hit", 0.88f, 0.68f);
                u.mob.Tint(new Color(.7f, .7f, .85f));
                StartCoroutine(ShieldBreakImpactRoutine(dir));
            }
            // impact: sparks, a white flash, target knockback recoil, a hard camera kick and a freeze frame
            bool dead = !u.Alive; int tier = dead || justBroke ? 2 : weak ? 1 : (boostLvl >= 2 ? 1 : 0);
            if (u.tr && dir.sqrMagnitude > 0.001f)
            {
                if (activeRecoils.TryGetValue(u.tr, out var prev) && prev != null) StopCoroutine(prev);
                activeRecoils[u.tr] = StartCoroutine(RecoilTarget(u.tr, dir.normalized, tier));
            }
            EchoCamera.Punch(tier == 2 ? .135f : tier == 1 ? .085f : .05f, tier == 2 ? .9f : tier == 1 ? .58f : .36f);
            hitFlash = Mathf.Max(hitFlash, tier == 2 ? .58f : tier == 1 ? .28f : .14f);
            string elemHitSfx = elem == Fire ? "fire" : elem == Water ? "splash" : elem == Wind ? "wind" : "hit";
            EchoSfx.Play(elemHitSfx, tier == 2 ? .82f : tier == 1 ? .62f : .45f, tier == 2 ? .84f : tier == 1 ? 1.12f : 1.0f);
            if (elem != Phys) EchoSfx.Play("hit", tier == 2 ? .72f : .48f, tier == 2 ? .75f : weak ? 1.25f : 1.05f);
            else if (weak) EchoSfx.Play("hit", 0.64f, 1.42f);
            yield return HitStop(tier == 2 ? .22f : tier == 1 ? .14f : .085f);
        }

        IEnumerator ShieldBreakImpactRoutine(Vector3 dir)
        {
            SetStageDim(0.75f, 0.04f);
            fxRollTarget = dir.x >= 0f ? -4.2f : 4.2f;
            fxZoomTarget = 0.11f;

            yield return new WaitForSecondsRealtime(0.16f);
            fxRollTarget = 0f;
            fxZoomTarget = 0f;
            EchoCombatTime.Slow(0.28f, 0.22f);
            SetStageDim(0f, 0.42f);
        }
        float hitFlash;
        /// <summary>Freeze frame: delegates to EchoCombatTime so Update() never cancels the freeze prematurely.</summary>
        IEnumerator HitStop(float real)
        {
            if (real <= 0.004f) yield break;
            EchoCombatTime.Stop(real);
            yield return new WaitForSecondsRealtime(real);
        }

        // ------------------------------------------------------------------ foes
        IEnumerator FoeTurns()
        {
            foreach (var u in foes)
            {
                if (!u.Alive || HeroDown()) continue;
                Cam(u, 0.1f);
                if (u.broken)
                {
                    if (!u.recover) { u.recover = true; EchoDamageNumber.Show(u.tr.position + Vector3.up * 1.6f, "击破中…", EchoDamageNumber.Style.Info, new Color(.8f, .85f, 1f)); yield return new WaitForSeconds(0.7f); continue; }
                    u.broken = false; u.recover = false; u.shield = u.shieldMax; u.mob.Tint(Color.white);
                    EchoDamageNumber.Show(u.tr.position + Vector3.up * 1.6f, "恢复", EchoDamageNumber.Style.Info); yield return new WaitForSeconds(0.4f);
                }
                yield return FoeAct(u);
            }
            Cam(null, 0f);
        }

        Member PickVictim()
        {
            var l = new List<Member>(); foreach (var m in party) if (m.Alive) { l.Add(m); if (m.hero) l.Add(m); }
            return l.Count == 0 ? null : l[Random.Range(0, l.Count)];
        }

        IEnumerator FoeAct(Foe u)
        {
            var m = u.mob; var tr = u.tr; var start = tr.position; var v = PickVictim(); if (v == null) yield break;
            m.BattleFace(v.tr.position); EchoAlert.Show(tr, 1.6f, 0.45f); EchoSfx.Play("alert", 0.4f, 1.2f); yield return new WaitForSeconds(0.5f);
            if (!v.Alive) { v = PickVictim(); if (v == null) yield break; }
            bool ranged = m.kind == EchoMob.Kind.Ghost || m.kind == EchoMob.Kind.Mushroom;
            int dmg = Mathf.RoundToInt(m.Damage * 1.6f * Random.Range(0.9f, 1.1f)); if (v.defend) dmg = Mathf.Max(1, dmg / 2);
            string fx = m.kind == EchoMob.Kind.Ghost ? "curse" : m.kind == EchoMob.Kind.Mushroom ? "poison-mist" : (m.kind == EchoMob.Kind.Beetle ? "blunt-hit" : "claw-swipe");
            var dir = v.tr.position - start; dir.y = 0; var fwd = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.left;
            var baseScale = tr.localScale;
            if (ranged)
            {
                SetStageDim(0.32f, 0.14f);
                var pullBack = start - fwd * 0.25f; pullBack.y = EchoTerrain.Height(pullBack.x, pullBack.z);
                for (float t = 0; t < 0.15f; t += Time.deltaTime)
                {
                    float k = OutCubic(t / 0.15f);
                    Step(tr, Vector3.Lerp(start, pullBack, k));
                    tr.localScale = Vector3.Scale(baseScale, new Vector3(1f + 0.08f * k, 1f - 0.08f * k, 1f));
                    yield return null;
                }
                yield return new WaitForSeconds(0.06f);
                var lungePos = start + fwd * 0.26f; lungePos.y = EchoTerrain.Height(lungePos.x, lungePos.z);
                for (float t = 0; t < 0.06f; t += Time.deltaTime) { Step(tr, Vector3.Lerp(pullBack, lungePos, OutQuart(t / 0.06f))); yield return null; }
                tr.localScale = baseScale; Step(tr, lungePos);
                Cam(v, 0.14f); EchoSfx.Play("whoosh", 0.48f, 0.85f);
                if (fx == "poison-mist")
                    EchoSfx.Play("hiss", 0.45f);
                HurtMember(v, dmg, tr.position, fx);
                SetStageDim(0f, 0.24f);
                yield return new WaitForSeconds(0.18f);
                for (float t = 0; t < 0.14f; t += Time.deltaTime) { Step(tr, Vector3.Lerp(lungePos, start, OutCubic(t / 0.14f))); yield return null; }
                Step(tr, start);
                yield return new WaitForSeconds(0.35f);
            }
            else
            {
                var stop = v.tr.position - fwd * 1.25f; stop.y = EchoTerrain.Height(stop.x, stop.z);
                var back = start - fwd * 0.45f; back.y = EchoTerrain.Height(back.x, back.z);
                for (float t = 0; t < 0.14f; t += Time.deltaTime)
                {
                    float k = OutCubic(t / 0.14f);
                    Step(tr, Vector3.Lerp(start, back, k));
                    tr.localScale = Vector3.Scale(baseScale, new Vector3(1f + 0.10f * k, 1f - 0.09f * k, 1f));
                    yield return null;
                }
                yield return new WaitForSeconds(0.06f);
                EchoSfx.Play("whoosh", 0.52f, 1.32f);
                for (float t = 0; t < 0.12f; t += Time.deltaTime)
                {
                    float k = OutQuart(t / 0.12f);
                    Step(tr, Vector3.Lerp(back, stop, k));
                    tr.localScale = Vector3.Scale(baseScale, new Vector3(1f - 0.08f * (1f - k), 1f + 0.08f * (1f - k), 1f));
                    yield return null;
                }
                tr.localScale = baseScale; Step(tr, stop); Cam(v, 0.16f);
                HurtMember(v, dmg, tr.position, fx); yield return new WaitForSeconds(0.32f);
                for (float t = 0; t < 0.22f; t += Time.deltaTime)
                {
                    float k = OutCubic(t / 0.22f);
                    var p = Vector3.Lerp(stop, start, k);
                    p.y = EchoTerrain.Height(p.x, p.z) + Mathf.Sin(k * Mathf.PI) * 0.16f;
                    tr.position = p;
                    yield return null;
                }
                Step(tr, start);
            }
            tr.localScale = baseScale;
            while (v.hero && pl.Busy && !HeroDown()) yield return null;   // the hurt knock-back / faint coroutine owns the hero for a moment
            m.BattleFace(party[0].slot);
        }

        void HurtMember(Member v, int dmg, Vector3 from, string fx)
        {
            EchoCamera.Punch(.05f, .45f); hitFlash = Mathf.Max(hitFlash, .14f); StartCoroutine(HitStop(.09f));
            var chest = v.tr.position + Vector3.up * 0.9f; var toFoe = from - v.tr.position; toFoe.y = 0;
            EchoBattleVfx.PlayFoeAttack(chest, -toFoe, fx, !v.hero);
            if (v.hero) { vit.Strike(dmg, from, fx); return; }
            v.hp = Mathf.Max(0, v.hp - dmg); EchoDamageNumber.Show(chest + Vector3.up * 1.0f, "-" + dmg, EchoDamageNumber.Style.Hurt);
            EchoSfx.Play("hurt", 0.65f, 1.15f); EchoImpulse.Shake(v.tr.position, dmg >= 15 ? 0.24f : 0.16f);
            if (v.sr) EchoFeedbackHub.Hurt(v.sr, -toFoe, 0, dmg >= 15);
            if (v.hp <= 0) { v.down = true; StartCoroutine(Fade(v)); }
        }
        IEnumerator Fade(Member v)
        {
            EchoDamageNumber.Show(v.tr.position + Vector3.up * 2.2f, "倒下", EchoDamageNumber.Style.Info, new Color(1f, .6f, .55f));
            yield return new WaitForSeconds(0.2f);
            for (float t = 0; t < 0.6f; t += Time.deltaTime) { if (v.sr) v.sr.color = new Color(1, 1, 1, 1f - t / 0.6f); yield return null; }
            if (v.go) v.go.SetActive(false);
        }

        // ------------------------------------------------------------------ input
        void Say(string s) { banner = s; bannerAt = Time.time; }

        void LateUpdate()
        {
            if (!Active || !pl) return;
            EchoPlayer.CombatUntil = Time.time + 1f;
            if (stageSet)
            {
                // Horizon-revealing 8.8° stage framing (+R * 0.15, +up * 0.72) showing distant ridges, banners & cliff cutaway
                EchoCamera.Battle(stage + R * 0.15f + Vector3.up * 0.72f, StageWidth, StagePitch);
                if (needCut) { EchoCamera.BattleCut(); needCut = false; }
                Vector3 shift = Vector3.zero; if (acting != null && acting.tr) { shift = acting.tr.position - stage; shift.y = 0; shift *= 0.22f + 0.78f * introK; }   // opening close-up centres hero, battle shifts gently
                EchoCamera.BattleAim(shift, acting != null ? actZoom : 0f);
                yawCur = Mathf.SmoothDamp(yawCur, turnYaw, ref yawVel, 0.4f, 60f, Time.unscaledDeltaTime);
                fxRollCur = Mathf.SmoothDamp(fxRollCur, fxRollTarget, ref fxRollVel, 0.08f, 120f, Time.unscaledDeltaTime);
                fxZoomCur = Mathf.SmoothDamp(fxZoomCur, fxZoomTarget, ref fxZoomVel, 0.09f, 20f, Time.unscaledDeltaTime);
                EchoCamera.BattleFx(yawCur - 36f * introK, -5f * introK, 5f * introK + fxRollCur, 0.45f * introK + 0.07f * introPush * introK + fxZoomCur, introK > 0.001f);
            }
            if (phase == Phase.Menu || phase == Phase.Magic || phase == Phase.Target) { Navigate(); Mouse(); }
        }

        // OT2 world-anchored floating command menu geometry (900p canvas coordinates, smoothly damped beside acting party member)
        const float CmdBoxW = 192f, CmdBoxH = 192f, CmdRowH = 36f, CmdPad = 6f;
        const float SubBoxOffset = 198f, SubBoxW = 208f, SubRowH = 38f, SubPad = 6f;
        Vector2 menuAnchorCur; bool menuAnchorSet; int menuAnchorFrame = -1;

        Vector2 AnchorMenuOrigin(float W, float H)
        {
            float s = Mathf.Max(0.01f, Screen.height / 900f);
            var cam = Camera.main;
            Vector3 wp = (cur != null && cur.tr) ? cur.tr.position + Vector3.up * 1.15f : stage;
            float sx = 280f, sy = 440f;
            if (cam)
            {
                var scr = cam.WorldToScreenPoint(wp);
                if (scr.z > 0f) { sx = scr.x / s; sy = (Screen.height - scr.y) / s; }
            }
            float bx = Mathf.Clamp(sx + 54f, 120f, Mathf.Max(120f, W - 430f));
            float by = Mathf.Clamp(sy - 86f, 140f, H - 250f);
            var want = new Vector2(bx, by);
            if (!menuAnchorSet || Vector2.Distance(menuAnchorCur, want) > 640f)
            {
                menuAnchorCur = want;
                menuAnchorSet = true;
                menuAnchorFrame = Time.frameCount;
            }
            else if (menuAnchorFrame != Time.frameCount)
            {
                menuAnchorFrame = Time.frameCount;
                float k = 1f - Mathf.Exp(-15f * Mathf.Max(0f, Time.unscaledDeltaTime));
                menuAnchorCur = Vector2.Lerp(menuAnchorCur, want, k);
            }
            return menuAnchorCur;
        }

        Rect BoostPillRect(float W, float H)
        {
            var o = AnchorMenuOrigin(W, H);
            return new Rect(o.x + (CmdBoxW - 168f) * 0.5f, o.y - 30f, 168f, 26f);
        }

        Rect MenuRect(int i)
        {
            float s = Mathf.Max(0.01f, Screen.height / 900f);
            var o = AnchorMenuOrigin(Screen.width / s, 900f);
            return new Rect(o.x, o.y + CmdPad + i * CmdRowH, CmdBoxW, CmdRowH);
        }

        Rect SkillRect(int i)
        {
            float s = Mathf.Max(0.01f, Screen.height / 900f);
            var o = AnchorMenuOrigin(Screen.width / s, 900f);
            return new Rect(o.x + SubBoxOffset, o.y + SubPad + i * SubRowH, SubBoxW, SubRowH);
        }

        static bool Up => Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W); static bool Down => Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
        static bool Left => Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A); static bool Right => Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
        static bool Ok => Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.J) || Input.GetKeyDown(KeyCode.E);
        static bool Back => Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.X) || Input.GetKeyDown(KeyCode.K);

        void CycleBoost()
        {
            int maxB = Mathf.Min(3, Bp);
            if (maxB <= 0) return;
            boostLvl = (boostLvl + 1) % (maxB + 1);
            EchoSfx.Play("chip", 0.4f, 1f + boostLvl * 0.25f);
            if (cur != null && cur.tr)
            {
                EchoBattleVfx.SetStandingBoostAura(cur.tr, boostLvl);
                if (boostLvl > 0) EchoBattleVfx.PlayBoostStep(cur.tr.position, boostLvl);
                if (boostLvl >= 3)
                {
                    EchoBattleVfx.PlayBoostAura(cur.tr.position, 3);
                    EchoCamera.Punch(0.03f, 0.14f);
                    SetStageDim(0.32f, 0.22f);
                }
                else if (boostLvl > 0)
                {
                    SetStageDim(0.10f * boostLvl, 0.20f);
                }
                else
                {
                    SetStageDim(0f, 0.20f);
                }
            }
        }

        void Navigate()
        {
            if (Input.GetKeyDown(KeyCode.Q) || Input.GetKeyDown(KeyCode.Tab))
                CycleBoost();
            if (phase == Phase.Menu)
            {
                if (Up) { menu = (menu + 4) % 5; EchoSfx.PlayUiHover(); }
                if (Down) { menu = (menu + 1) % 5; EchoSfx.PlayUiHover(); }   // 5 commands: 攻击/魔法/道具/防御/逃跑
                if (Ok) PickMenu(menu);
            }
            else if (phase == Phase.Magic)
            {
                var sks = ActiveSubSkills(); int n = sks.Length; if (n == 0) { phase = Phase.Menu; return; }
                if (Up) { magicSel = (magicSel + n - 1) % n; EchoSfx.PlayUiHover(); }
                if (Down) { magicSel = (magicSel + 1) % n; EchoSfx.PlayUiHover(); }
                if (Back || Left) { phase = Phase.Menu; EchoSfx.PlayUiBack(); } else if (Ok) PickMagic(magicSel);
            }
            else if (phase == Phase.Target)
            {
                if (cands.Count == 0) return;
                if (Left || Up) { targetSel = (targetSel + cands.Count - 1) % cands.Count; EchoSfx.PlayUiHover(); }
                if (Right || Down) { targetSel = (targetSel + 1) % cands.Count; EchoSfx.PlayUiHover(); }
                if (Back) GoBack(); else if (Ok) Confirm(targetSel);
            }
        }
        void GoBack() { phase = pendingSkill != null ? Phase.Magic : Phase.Menu; EchoSfx.PlayUiBack(); }

        void PickMenu(int i)
        {
            EchoSfx.PlayUiActive(0.45f);
            if (i == 0) { subIsItem = false; pendingSkill = null; StartTarget(false); }
            else if (i == 1) { subIsItem = false; phase = Phase.Magic; magicSel = 0; }
            else if (i == 2) { subIsItem = true; phase = Phase.Magic; magicSel = 0; }
            else choice = i;
        }
        void PickMagic(int i)
        {
            var sks = ActiveSubSkills(); if (i < 0 || i >= sks.Length) return;
            var sk = sks[i];
            if (sk.isItem)
            {
                if (sk.cost <= 0) { EchoSfx.Play("error", 0.45f); return; }
                EchoSfx.PlayUiActive(0.45f);
                pendingSkill = sk; StartTarget(sk.heal);
            }
            else
            {
                if (cur.Mana < sk.cost) { EchoSfx.Play("error", 0.45f); return; }
                EchoSfx.PlayUiActive(0.45f);
                pendingSkill = sk;
                if (IsSelfBuffSkill(sk)) { cands.Clear(); cands.Add(cur); Confirm(0); }
                else StartTarget(sk.heal);
            }
        }
        void StartTarget(bool allies)
        {
            cands.Clear();
            if (allies) { foreach (var m in party) if (m.Alive) cands.Add(m); } else foreach (var f in foes) if (f.Alive) cands.Add(f);
            if (cands.Count == 0) return; targetSel = 0; phase = Phase.Target;
        }
        void Confirm(int t)
        {
            int spend = Mathf.Clamp(boostLvl, 0, Mathf.Min(3, Bp));
            hits = 1 + spend; Bp -= spend; if (spend > 0) EchoSfx.Play("alert", 0.4f, 1.3f + spend * 0.2f);
            choiceTarget = t; choiceSkill = pendingSkill; choice = pendingSkill != null ? (pendingSkill.isItem ? 2 : 1) : 0;
        }

        // ---- optional mouse: hover a creature to select it, left click confirms, right click goes back
        Ent Hover()
        {
            var cam = Camera.main; if (!cam) return null; float s = Screen.height / 900f; var mp = Input.mousePosition;
            var gp = new Vector2(mp.x / s, (Screen.height - mp.y) / s); foreach (var r in uiRects) if (r.Contains(gp)) return null;
            Ent best = null; float bd = float.MaxValue;
            void Test(Ent e)
            {
                if (e == null || !e.tr || !e.Alive) return;
                var c = e.tr.position + Vector3.up * 0.9f; var a = cam.WorldToScreenPoint(c); if (a.z < 0) return;
                float rad = Mathf.Max(45f * s, Mathf.Abs(cam.WorldToScreenPoint(c + cam.transform.right * 0.9f).x - a.x));
                float d = Vector2.Distance(new Vector2(a.x, a.y), new Vector2(mp.x, mp.y)); if (d < rad && d < bd) { bd = d; best = e; }
            }
            foreach (var f in foes) Test(f); foreach (var m in party) Test(m);
            return best;
        }

        void Mouse()
        {
            bool moved = (Input.mousePosition - lastMouse).sqrMagnitude > 4f; lastMouse = Input.mousePosition;
            if (Input.GetMouseButtonDown(1)) { if (phase == Phase.Target) GoBack(); else if (phase == Phase.Magic) { phase = Phase.Menu; EchoSfx.PlayUiBack(); } return; }
            bool click = Input.GetMouseButtonDown(0);
            if (!moved && !click) return;
            // menu rows: hovering highlights, clicking activates (works from any step, no Esc needed)
            float us = Mathf.Max(0.01f, Screen.height / 900f); var gp = new Vector2(Input.mousePosition.x / us, (Screen.height - Input.mousePosition.y) / us);
            if (click && BoostPillRect(Screen.width / us, 900f).Contains(gp))
            {
                CycleBoost();
                return;
            }
            bool skills = phase == Phase.Magic || (phase == Phase.Target && pendingSkill != null);
            if (skills) { var sks = ActiveSubSkills(); for (int i = 0; i < sks.Length; i++) if (SkillRect(i).Contains(gp)) { if (phase == Phase.Magic && magicSel != i) { magicSel = i; EchoSfx.PlayUiHover(); } if (click) { magicSel = i; PickMagic(i); } return; } }
            for (int i = 0; i < 5; i++) if (MenuRect(i).Contains(gp)) { if (phase == Phase.Menu && menu != i) { menu = i; EchoSfx.PlayUiHover(); } if (click) { menu = i; PickMenu(i); } return; }
            var h = Hover(); if (h == null) return;
            if (phase == Phase.Target)
            {
                int i = cands.IndexOf(h); if (i < 0) return;
                if (targetSel != i) { targetSel = i; EchoSfx.PlayUiHover(); }
                if (click) { EchoSfx.PlayUiActive(0.45f); Confirm(i); }
            }
            else if (phase == Phase.Menu && click && h is Foe)
            {
                pendingSkill = null; StartTarget(false); int i = cands.IndexOf(h); if (i >= 0) { targetSel = i; EchoSfx.PlayUiActive(0.45f); Confirm(i); }   // click a creature in the menu: plain attack on it
            }
        }

        Texture2D px; GUIStyle big;
        // the HUD itself is the UI Toolkit panel in EchoBattleHud.cs; IMGUI only keeps the full-screen overlay (banner, letterbox, flashes)
        void OnGUI()
        {
            if (!Active || !pl) return;
            if (!px) { px = new Texture2D(1, 1); px.SetPixel(0, 0, Color.white); px.Apply(); }
            float s = Screen.height / 900f; var m0 = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float W = Screen.width / s, H = Screen.height / s;
            if (big == null) big = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleLeft, normal = { textColor = Color.white } };
            var font = EchoFont.Source; if (font) big.font = font;
            Overlay(W, H); GUI.matrix = m0;
        }

        void Overlay(float W, float H)
        {
            if (Time.time - bannerAt < 1.5f && banner != null)
            {
                float age = Time.time - bannerAt, a = Mathf.Clamp01((1.5f - age) / 0.5f) * Mathf.Clamp01(age / 0.06f), pop = 1f + 1.1f * (1f - OutCubic(age / 0.3f));   // slams in big, settles
                var c0 = big.fontSize; big.fontSize = Mathf.RoundToInt(54 * pop); big.alignment = TextAnchor.MiddleCenter;
                Txt(big, W * 0.5f - 400, H * 0.2f - 20 * pop, 800, 80 + 40 * pop, banner, new Color(1f, .93f, .6f, a)); big.fontSize = c0; big.alignment = TextAnchor.MiddleLeft;
            }
            if (bars > 0.001f) { float bh = 80f * OutCubic(bars); Box(0, 0, W, bh, Color.black); Box(0, H - bh, W, bh, Color.black); }   // letterbox during the opening shot
            if (flash > 0.001f) Box(0, 0, W, H, new Color(1f, 1f, 1f, flash));
            if (hitFlash > 0.001f) Box(0, 0, W, H, new Color(1f, 1f, 1f, hitFlash));
        }

        // plates sit right on top of each creature's head, not at a fixed height
        // ---- segmented health bar (after pixelfx "Health bar hit"): the frame jolts and flashes red, the lost chunk flashes white, holds, then drains behind a bright edge
        static readonly Color HpInk = new Color32(13, 10, 20, 255), HpTrack = new Color32(25, 20, 36, 255), HpPale = new Color32(255, 216, 204, 255);
        sealed class Gauge { public float v, g, last, hitT = -99f; public bool set; }
        static readonly Color32[] RedBar = { new Color32(255, 154, 134, 255), new Color32(255, 90, 74, 255), new Color32(212, 42, 46, 255), new Color32(140, 20, 32, 255), new Color32(255, 90, 74, 255), new Color32(255, 216, 204, 255) };
        static readonly Color32[] BlueBar = { new Color32(190, 220, 255, 255), new Color32(110, 165, 255, 255), new Color32(60, 105, 215, 255), new Color32(30, 52, 135, 255), new Color32(110, 165, 255, 255), new Color32(205, 228, 255, 255) };   // top, hi, mid, dark, hit-frame, pale chunk
        static void Track(Gauge u, float f, float dt)
        {
            f = Mathf.Clamp01(f);
            if (!u.set) { u.v = u.g = u.last = f; u.set = true; }
            if (f < u.last - 1e-4f) u.hitT = Time.unscaledTime;   // the ghost keeps the old value: that is the chunk that was lost
            if (f > u.last) u.g = Mathf.Max(u.g, f);
            u.v = f; u.last = f;
            if (Time.unscaledTime - u.hitT > .5f) u.g = Mathf.MoveTowards(u.g, f, dt * 1.3f);
            if (u.g < f) u.g = f;
        }

        Vector2 curPos; bool curOn; Ent curEnt;
        static Vector3 Anc(Ent u) => u.ancSet ? u.anc : PlateAnchor(u);
        static void Smooth(Ent u, float k) { if (!u.tr) return; var raw = PlateAnchor(u); u.anc = u.ancSet ? Vector3.Lerp(u.anc, raw, k) : raw; u.ancSet = true; }
        static Vector3 PlateAnchor(Ent u) { if (u is Member mm) return mm.tr.position + Vector3.up * (mm.hero ? 2.6f : 2.0f); var p = u.tr.position; var rd = u.tr.GetComponentInChildren<Renderer>(); float top = rd ? rd.bounds.max.y : p.y + 1.5f; return new Vector3(p.x, top + 0.15f, p.z); }

        void Box(float x, float y, float w, float h, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(new Rect(x, y, w, h), px); GUI.color = o; }

        // pixel icons from the CC0 atlas library (UI2/Icons, copied to Resources/EchoBattleUi); tinted for the menu, native colour for the spell rows
        readonly Dictionary<string, Texture2D> icons = new();
        Texture2D Icon(string n)
        {
            if (!icons.TryGetValue(n, out var t)) { t = Resources.Load<Texture2D>("EchoBattleUi/" + n); if (t) t.filterMode = FilterMode.Point; icons[n] = t; }
            return t;
        }
        static void Txt(GUIStyle st, float x, float y, float w, float h, string t, Color c)
        {
            var o = st.normal.textColor; st.normal.textColor = new Color(0, 0, 0, .8f); GUI.Label(new Rect(x + 1.5f, y + 1.5f, w, h), t, st);
            st.normal.textColor = c; GUI.Label(new Rect(x, y, w, h), t, st); st.normal.textColor = o;
        }
    }
}
