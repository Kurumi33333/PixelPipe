using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Small monsters and village animals built from single 16x16 sprites of the CC0 atlas (Resources/Mobs, handbook §503)
    /// and animated in code: hops squash and stretch, floaters bob, chargers shake before they go. Each kind asks for a
    /// different shot, so the pour / squeeze hand has something to answer:
    ///   Slime     packs that hop at you: a loose wide burst clears them
    ///   Beetle    armoured, loose shots bounce off: squeeze to pierce, or hit it while it is winded after a charge
    ///   Ghost     circles and swoops: quick casts, lead the shot
    ///   Mushroom  stays put and lobs spores onto a marked circle: step out, answer at range
    ///   Critter   harmless animal: wanders, bolts from the player and from any burst
    /// HP, hit reactions, wet / burn and damage numbers come from the EchoTarget on the same object.</summary>
    public sealed class EchoMob : MonoBehaviour
    {
        public enum Kind { Slime, Beetle, Ghost, Mushroom, Critter, Snake, Bat }
        public static readonly List<EchoMob> All = new();
        public Kind kind; public bool Engaged { get; private set; }
        public bool Alive => !tg || tg.Hp > 0;
        public bool Armoured => kind == Kind.Beetle && state != 3;
        EchoTarget tg; EchoBody body; Transform art; SpriteRenderer sr; EchoPlayer pl; Vector3 home, goal, dir; Color tint = Color.white;
        EchoPixelFx fx; string skin; float rest, tele, call, wanderAng, orbit = 1f; Vector3 vel; bool attack, hitDone; int hopPhase;   // pixelfx creatures (§546)
        float size, clock, wait, cd, phase; int state, dmg; float provoked;   // state: 0 idle, 1 wind-up, 2 attack, 3 winded

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        // ------------------------------------------------------------------ building
        static readonly Dictionary<string, Material> mats = new(); static readonly Dictionary<string, Sprite> sprites = new();
        static Sprite Art(string name)
        {
            if (sprites.TryGetValue(name, out var s)) return s;
            var t = Resources.Load<Texture2D>("Mobs/" + name);
            if (t) { t.filterMode = FilterMode.Point; s = Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.06f), t.height); }
            return sprites[name] = s;
        }

        // pixelfx creatures (Resources/Pixelfx/critter-*.png, handbook §546): metres per sheet pixel and the body's height in metres
        static readonly Dictionary<string, Vector2> skinInfo = new Dictionary<string, Vector2>
        {
            { "critter-slime", new Vector2(0.028f, 0.8f) }, { "critter-ghost", new Vector2(0.028f, 1.1f) }, { "critter-frog", new Vector2(0.018f, 0.45f) },
            { "critter-bird", new Vector2(0.018f, 0.45f) }, { "critter-bat", new Vector2(0.025f, 0.5f) }, { "critter-butterfly", new Vector2(0.015f, 0.4f) },
            { "critter-wisp", new Vector2(0.025f, 0.8f) }, { "critter-snake", new Vector2(0.019f, 0.4f) },
        };

        public static EchoMob Spawn(Kind kind, string sprite, Vector3 pos, float size)
        {
            bool skinned = sprite.StartsWith("critter-");
            var art = skinned ? null : Art(sprite); if (!skinned && !art) return null;
            pos.y = EchoTerrain.Height(pos.x, pos.z);
            var root = new GameObject(Name(kind)); root.transform.position = pos;
            var vis = new GameObject("sprite"); vis.transform.SetParent(root.transform, false);
            var a = new GameObject("art"); a.transform.SetParent(vis.transform, false);
            var r = a.AddComponent<SpriteRenderer>();
            EchoPixelFx pf = null;
            if (skinned)
            {
                if (!skinInfo.TryGetValue(sprite, out var info)) info = new Vector2(0.014f, 0.6f);
                pf = EchoPixelFx.Attach(a, sprite, 1f, true, false, 0f, false, 20);
                if (!pf) { Destroy(root); return null; }
                pf.SetHeight(pf.FrameHeightPx * info.x * size); size = info.y * size; pf.Occlude(0.1f);   // the bridge parapet hides it (§552)
            }
            else
            {
                a.transform.localScale = Vector3.one * size; a.AddComponent<EchoBillboard>(); r.sprite = art;
                // one material per picture (§506); §642: ground animals/mobs use Echo/SpriteLit + cast real sun shadows instead of unlit Sprites/Default!
                if (!mats.TryGetValue(sprite, out var mm) || !mm)
                {
                    var litSh = Shader.Find("Echo/SpriteLit");
                    if (litSh)
                    {
                        mm = new Material(litSh) { name = "Mob " + sprite, enableInstancing = false };
                        mm.SetTexture("_MainTex", art.texture);
                        mm.SetFloat("_Bump", 1.5f);
                        mm.SetFloat("_Cutoff", 0.5f);
                    }
                    else
                    {
                        mm = new Material(Shader.Find("Sprites/Default")) { name = "Mob " + sprite, mainTexture = art.texture, enableInstancing = false };
                    }
                    mats[sprite] = mm;
                }
                r.sharedMaterial = mm; r.sortingOrder = 20;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            var sd = new GameObject("shadow"); sd.transform.SetParent(root.transform, false); sd.transform.localPosition = Vector3.up * 0.03f; sd.transform.rotation = Quaternion.Euler(90, 0, 0);
            sd.transform.localScale = new Vector3(size * 0.7f, size * 0.45f, 1); var ss = sd.AddComponent<SpriteRenderer>(); ss.sprite = EchoFx.Disc; ss.sharedMaterial = EchoFx.Glow; ss.color = new Color(0, 0, 0, 0.38f); ss.sortingOrder = 2;
            var m = root.AddComponent<EchoMob>(); m.kind = kind; m.art = a.transform; m.sr = r; m.size = size; m.home = m.goal = pos; m.phase = Random.value * 6f; m.wait = Random.Range(0.5f, 3f);
            if (pf) { m.fx = pf; m.skin = sprite; m.wanderAng = Random.value * 6.28f; m.orbit = Random.value < 0.5f ? -1f : 1f; m.rest = Random.value * 2f; pf.Seek(Random.Range(0, Mathf.Max(1, sprite == "critter-slime" ? 19 : sprite == "critter-frog" ? 36 : pf.FrameCount))); }
            m.pl = FindFirstObjectByType<EchoPlayer>();
            if (kind != Kind.Critter)
            {
                int hp = kind == Kind.Slime ? 46 : kind == Kind.Beetle ? 70 : kind == Kind.Ghost ? 26 : kind == Kind.Snake ? 52 : kind == Kind.Bat ? 38 : 48;
                m.dmg = kind == Kind.Slime ? 6 : kind == Kind.Beetle ? 14 : kind == Kind.Ghost ? 8 : kind == Kind.Snake ? 9 : kind == Kind.Bat ? 6 : 10;
                var t = root.AddComponent<EchoTarget>(); t.respawn = 45f; t.Bind(vis.transform); t.Configure(hp, true, size + 0.5f); m.tg = t;
                // §531: a struck creature answers in its own voice (slime squelch, shade wail, beetle chitter, beast grunt) over the blow
                string voice = kind == Kind.Slime ? "vslime" : kind == Kind.Ghost ? "vshade" : kind == Kind.Beetle ? "vbeetle" : kind == Kind.Snake ? "vsnake" : kind == Kind.Bat ? "vbat" : "vbeast";
                t.onHit += (d, dir) => { if (t.Hp > 0) EchoSfx.Play(voice, 0.55f, Mathf.Lerp(1.15f, 0.9f, Mathf.Clamp01(size / 2f))); };
                t.onDown = () => { EchoSfx.Play("vdie", 0.6f, Mathf.Lerp(1.25f, 0.85f, Mathf.Clamp01(size / 2f))); m.Engaged = false; m.state = 0; EchoPixelFx.Play("mob-poof", root.transform.position, size * 2.6f); EchoFx.Burst(root.transform.position + Vector3.up * 0.4f, new Color(0.9f, 0.95f, 0.8f, 0.9f), 16, 3f, 0.2f, 0.6f, 1.2f, 0.9f); if (kind == Kind.Ghost && EchoStory.Has("talk_apothecary")) EchoStory.Add("shade", 2, "shades_done"); };
                t.onRespawn = () => { root.transform.position = m.home; m.state = 0; m.provoked = 0; };
            }
            return m;
        }

        static string Name(Kind k) => k == Kind.Snake ? "星痕狐" : k == Kind.Bat ? "晶鸣鸟" : k == Kind.Slime ? "苔绒团" : k == Kind.Beetle ? "岩壳龟" : k == Kind.Ghost ? "浅层雾影" : k == Kind.Mushroom ? "孢子花兽" : "小动物";

        /// <summary>A shot landed on it, or near it: it knows where the player is from now on.</summary>
        public int Damage => dmg; public Vector3 Home { get => home; set => home = value; }
        /// <summary>Turn-based battle (§572): face a point.</summary>
        public void BattleFace(Vector3 at) { var d = at - transform.position; if (sr && Mathf.Abs(d.x) > 0.05f) sr.flipX = fx ? d.x < 0 : d.x > 0; }
        public void Provoke() { provoked = Time.time + 12f; }
        public void Tint(Color c) { tint = c; if (sr) sr.color = c; }

        /// <summary>A burst went off: animals bolt, monsters nearby wake up.</summary>
        public static void Startle(Vector3 at, float radius)
        {
            foreach (var m in All)
            {
                if (!m || Vector3.Distance(m.transform.position, at) > radius) continue;
                if (m.kind == Kind.Critter) { var away = m.transform.position - at; away.y = 0; m.goal = m.transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.right) * 6f; m.wait = 0; m.cd = 2.5f; }
                else m.Provoke();
            }
        }

        /// <summary>A blow reached an animal (§527): it has no HP to lose, but it is struck like any creature: the hurt flash, a yelp,
        /// and it bolts away from the blow. `cone` > 0 only strikes animals in front of `dir` (a punch); 0 strikes all round (a burst).
        /// Returns how many were struck.</summary>
        public static int StrikeAnimals(Vector3 at, float radius, Vector3 dir, float cone = 0f)
        {
            int n = 0;
            foreach (var m in All)
            {
                if (!m || m.kind != Kind.Critter) continue;
                var to = m.transform.position - at; to.y = 0; float d = to.magnitude;
                if (d > radius || (cone > 0f && d > 0.01f && Vector3.Dot(to / d, dir) <= cone)) continue;
                var away = d > 0.01f ? to / d : (dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.right);
                EchoFeedbackHub.Hurt(m.sr, away); EchoSfx.Play("chip", 0.5f, 1.1f); EchoSfx.Play(m.skin == "critter-frog" ? "vfrog" : m.skin == "critter-bird" ? "vbird" : "vbeast", 0.45f, 1.3f);
                m.goal = m.transform.position + away * 7f; m.wait = 0; m.cd = 3f; n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ motion helpers
        static readonly Collider[] wallHits = new Collider[8];
        bool NearWall(Vector3 p)
        {
            int n = Physics.OverlapSphereNonAlloc(new Vector3(p.x, EchoTerrain.Height(p.x, p.z) + 0.5f, p.z), 0.45f, wallHits, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) { var c = wallHits[i]; if (c && !c.transform.IsChildOf(transform) && !c.GetComponentInParent<EchoTarget>() && !c.GetComponentInParent<EchoMob>() && !c.GetComponentInParent<EchoPlayer>()) return true; }
            return false;
        }

        static readonly float[] SteerAngles = { 0f, 28f, -28f, 58f, -58f, 86f, -86f };
        int steerSide = 1;

        bool CanOccupy(Vector3 p) => EchoTerrain.CanStep(transform.position, p) && (!fx || !NearWall(p));

        bool Move(Vector3 d, float speed)
        {
            d.y = 0f;
            if (d.sqrMagnitude < 0.0001f) return false;
            d.Normalize();
            float stepLen = speed * Time.deltaTime;
            Vector3 chosen = Vector3.zero;
            bool moved = false;

            for (int i = 0; i < SteerAngles.Length; i++)
            {
                float ang = SteerAngles[i] * steerSide;
                Vector3 dir = ang == 0f ? d : (Quaternion.Euler(0f, ang, 0f) * d);
                Vector3 cand = transform.position + dir * stepLen;
                if (CanOccupy(cand))
                {
                    chosen = cand;
                    moved = true;
                    if (ang != 0f) steerSide = ang > 0f ? 1 : -1;
                    break;
                }
            }

            if (!moved)
            {
                Vector3 p = transform.position + d * stepLen;
                Vector3 px = new Vector3(p.x, transform.position.y, transform.position.z);
                Vector3 pz = new Vector3(transform.position.x, transform.position.y, p.z);
                if (CanOccupy(px)) { chosen = px; moved = true; }
                else if (CanOccupy(pz)) { chosen = pz; moved = true; }
            }

            if (!moved) { steerSide = -steerSide; return false; }

            chosen.y = EchoTerrain.Height(chosen.x, chosen.z);
            transform.position = chosen;
            if (Mathf.Abs(d.x) > 0.1f) sr.flipX = fx ? d.x < 0 : d.x > 0;   // the pixelfx sheets face right, the old atlas animals face left (§549)
            return true;
        }

        /// <summary>Squash and stretch about the feet: sy > 1 is tall and thin.</summary>
        void Pose(float lift, float sy) { if (fx) { art.localPosition = Vector3.up * lift; return; } art.localPosition = Vector3.up * lift; art.localScale = new Vector3(size / Mathf.Sqrt(sy), size * sy, size); }

        Vector3 ToPlayer(out float d) { var to = pl ? pl.transform.position - transform.position : Vector3.right * 99f; to.y = 0; d = to.magnitude; return d > 0.01f ? to / d : Vector3.right; }

        void Bite(float reach) { ToPlayer(out float d); if (d < reach) EchoVitals.Instance?.TakeHit(dmg, transform.position, "claw-swipe"); }

        void Warn(float t01) { sr.color = Color.Lerp(tint, new Color(1f, 0.4f, 0.35f), t01); }

        // ------------------------------------------------------------------ brains
        void Update()
        {
            phase += Time.deltaTime; cd -= Time.deltaTime;
            if (EchoBattle.Active && kind != Kind.Critter) return;   // turn-based battle (§572): the foes stand and wait for their turn
            if (kind == Kind.Critter) { if (fx) { if (skin == "critter-frog") Frog(); else Flyer(); } else Critter(); return; }
            if (!tg || tg.Hp <= 0 || !pl) { Engaged = false; return; }
            if (tg.Stunned) { if (fx) fx.Speed = 0.3f; Pose(fx && kind == Kind.Bat ? 0.8f : 0, 0.92f); if (state == 1) { state = 0; sr.color = tint; } return; }   // dazed by a crit (§517)
            if (!body) body = GetComponent<EchoBody>();
            if (body && body.Flying) { Pose(0.12f, 0.85f); if (state == 1) { state = 0; sr.color = tint; } return; }   // thrown: a hit cancels the wind-up
            var to = ToPlayer(out float d); float away = Vector3.Distance(transform.position, home);
            float sight = kind == Kind.Mushroom ? 11f : kind == Kind.Bat ? 9f : kind == Kind.Snake ? 5.5f : 7f;
            bool sameTier = Mathf.Abs(pl.transform.position.y - transform.position.y) < 0.95f;
            bool was = Engaged;
            Engaged = sameTier && (d < sight || Time.time < provoked) && away < 22f && d < 26f;
            if (Engaged && !was) EchoAlert.Show(transform, size + 0.9f, 6f, true);   // locked on
            switch (kind) { case Kind.Slime: if (fx) SlimeHop(to, d); else Slime(to, d); break; case Kind.Snake: Snake(to, d); break; case Kind.Bat: Bat(to, d); break; case Kind.Beetle: Beetle(to, d); break; case Kind.Ghost: Ghost(to, d); break; default: Mushroom(to, d); break; }
        }

        /// <summary>Hops: crouch, leap 1.3 m in an arc, land flat, wait. The hop that would land on the player is the bite, and it is
        /// announced by a longer, redder crouch.</summary>
        void Slime(Vector3 to, float d)
        {
            clock += Time.deltaTime;
            if (state == 0)
            {
                Pose(0, 1f + Mathf.Sin(phase * 3f) * 0.05f); wait -= Time.deltaTime; if (wait > 0) return;
                bool bite = Engaged && d < 2.2f; dir = Engaged ? to : (home + new Vector3(Random.Range(-3f, 3f), 0, Random.Range(-3f, 3f)) - transform.position).normalized; dir.y = 0;
                state = 1; clock = 0; wait = bite ? 0.42f : 0.16f; cd = bite ? 1f : 0f;
            }
            else if (state == 1)
            {
                float k = Mathf.Clamp01(clock / wait); Pose(0, 1f - 0.32f * k); if (cd > 0.5f) Warn(k);
                if (clock >= wait) { state = 2; clock = 0; sr.color = tint; }
            }
            else
            {
                const float T = 0.42f; float k = clock / T; bool attack = cd > 0f;
                Move(dir, (attack ? 2.6f : 1.3f) / T); Pose(Mathf.Sin(k * Mathf.PI) * (attack ? 0.75f : 0.45f), 1f + 0.3f * Mathf.Cos(k * Mathf.PI));
                if (k >= 1f) { if (attack) Bite(1.1f); Pose(0, 0.7f); state = 0; wait = Engaged ? Random.Range(0.25f, 0.5f) : Random.Range(1.2f, 3.2f); }
            }
        }

        /// <summary>Walks at you, stops, shakes for 0.7 s along a fixed line, then runs that line at 9 m/s. After the run it is
        /// winded for 1.4 s and its armour is open.</summary>
        void Beetle(Vector3 to, float d)
        {
            clock += Time.deltaTime;
            if (state == 0)
            {
                Pose(Mathf.Abs(Mathf.Sin(phase * 9f)) * 0.04f, 1f);
                if (!Engaged) { var g = home - transform.position; g.y = 0; if (g.magnitude > 0.5f) Move(g.normalized, 0.9f); return; }
                if (d > 3.5f || cd > 0f) Move(to, 1.5f);
                if (d < 7.5f && cd <= 0f) { state = 1; clock = 0; dir = to; EchoSfx.Play("alert", 0.55f); EchoAlert.Show(transform, size + 0.9f, 0.5f); }
            }
            else if (state == 1)
            {
                float k = clock / 0.7f; Warn(k); Pose(0, 0.9f); art.localPosition = new Vector3(Mathf.Sin(clock * 70f) * 0.05f, 0, 0); sr.flipX = dir.x < 0;
                if (k >= 1f) { state = 2; clock = 0; sr.color = tint; EchoSfx.Play("whoosh", 0.5f, 0.8f); }
            }
            else if (state == 2)
            {
                Pose(0.03f, 0.88f); bool ok = Move(dir, 9f); EchoFx.Burst(transform.position + Vector3.up * 0.1f, new Color(0.75f, 0.7f, 0.55f, 0.6f), 1, 0.6f, 0.22f, 0.4f, 0.1f, 0.3f);
                ToPlayer(out float dd); bool struck = dd < 1.05f; if (struck) { EchoVitals.Instance?.TakeHit(dmg, transform.position); EchoImpulse.Shake(transform.position, 0.35f); }
                if (struck || !ok || clock > 0.95f) { state = 3; clock = 0; cd = 3.2f; if (!ok) EchoImpulse.Shake(transform.position, 0.2f); }
            }
            else
            {
                Pose(0, 0.8f + Mathf.Sin(phase * 14f) * 0.05f); sr.color = Color.Lerp(tint, new Color(0.7f, 0.85f, 1f), 0.5f);
                if (clock > 1.4f) { state = 0; sr.color = tint; }
            }
        }

        /// <summary>Floats a metre up, circles at four metres, and every few seconds dives straight through where the player stood.</summary>
        void Ghost(Vector3 to, float d)
        {
            clock += Time.deltaTime; float bob = 0.9f + Mathf.Sin(phase * 2.4f) * 0.15f;
            // shy like a Boo: while the player looks straight at it (and it is not already diving) it freezes, flickers and holds its attack
            if (Engaged && state != 2 && Watched(d))
            {
                if (state == 1) { state = 0; cd = Mathf.Max(cd, 1.2f); }
                Pose(bob, 1f); art.localPosition += new Vector3(Mathf.Sin(phase * 60f) * 0.02f, 0, 0); sr.color = new Color(tint.r, tint.g, tint.b, 0.5f); if (fx) fx.Speed = 0.25f; return;
            }
            if (fx) fx.Speed = 1f; if (state == 0) sr.color = tint;
            if (state == 0)
            {
                Pose(bob, 1f);
                if (!Engaged) { var g = home - transform.position; g.y = 0; if (g.magnitude > 1f) Move(g.normalized, 1.2f); return; }
                var side = new Vector3(-to.z, 0, to.x); Move((side + to * Mathf.Clamp((d - 4f) * 0.6f, -1f, 1f)).normalized, 3.2f);
                if (cd <= 0f && d < 6.5f) { state = 1; clock = 0; EchoAlert.Show(transform, size + 0.9f, 0.5f); }
            }
            else if (state == 1)
            {
                float k = clock / 0.5f; Warn(k); Pose(bob + 0.25f * k, 1f + 0.15f * k); dir = to;
                if (k >= 1f) { state = 2; clock = 0; sr.color = tint; EchoSfx.Play("whoosh", 0.4f, 1.5f); }
            }
            else
            {
                Pose(Mathf.Lerp(bob, 0.45f, Mathf.Sin(Mathf.Clamp01(clock / 0.7f) * Mathf.PI)), 1.2f); Move(dir, 8.5f);
                if (cd <= 0f) { ToPlayer(out float dd); if (dd < 0.9f) { EchoVitals.Instance?.TakeHit(dmg, transform.position, "curse"); cd = 0.5f; } }
                if (clock > 0.7f) { state = 0; cd = Random.Range(2.2f, 3.4f); }
            }
        }

        /// <summary>Rooted. Puffs up, then lobs a spore that lands 0.9 s later on a circle drawn where the player was standing.</summary>
        void Mushroom(Vector3 to, float d)
        {
            clock += Time.deltaTime; sr.flipX = to.x < 0;
            if (state == 0) { Pose(0, 1f + Mathf.Sin(phase * 2f) * 0.04f); if (Engaged && cd <= 0f && d < 11f) { state = 1; clock = 0; EchoAlert.Show(transform, size + 0.9f, 0.5f); } }
            else
            {
                float k = clock / 0.55f; Pose(0, 1f + 0.25f * k); Warn(k * 0.6f);
                if (k >= 1f) { Pose(0, 0.75f); sr.color = tint; state = 0; cd = Random.Range(2.6f, 3.6f); StartCoroutine(Spore(pl.transform.position)); }
            }
        }

        IEnumerator Spore(Vector3 land)
        {
            land.y = EchoTerrain.Height(land.x, land.z) + 0.08f; EchoSfx.Play("whoosh", 0.35f, 0.7f);
            var ring = new GameObject("spore-mark").AddComponent<SpriteRenderer>(); ring.sprite = EchoFx.Ring; ring.sharedMaterial = EchoFx.Glow; ring.sortingOrder = 39;
            ring.transform.position = land; ring.transform.rotation = Quaternion.Euler(90, 0, 0); ring.transform.localScale = Vector3.one * (1.5f / 0.9f);
            var ball = new GameObject("spore").AddComponent<SpriteRenderer>(); ball.sprite = EchoFx.Disc; ball.sharedMaterial = EchoFx.Glow; ball.sortingOrder = 69; ball.color = new Color(0.75f, 0.95f, 0.45f); ball.transform.localScale = Vector3.one * 0.45f; ball.gameObject.AddComponent<EchoBillboard>();
            var from = transform.position + Vector3.up * size;
            for (float t = 0; t < 0.9f; t += Time.deltaTime)
            {
                float k = t / 0.9f; ball.transform.position = Vector3.Lerp(from, land, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 3.2f;
                ring.color = new Color(1f, 0.4f, 0.3f, 0.3f + 0.55f * k); yield return null;
            }
            Destroy(ball.gameObject); Destroy(ring.gameObject);
            EchoPixelFx.Play("poison-mist", land, 2.6f); EchoSfx.Play("hiss", 0.4f); EchoImpulse.Shake(land, 0.12f);
            if (pl && Vector3.Distance(pl.transform.position, land) < 1.5f && EchoVitals.Instance && EchoVitals.Instance.TakeHit(dmg, land)) EchoVitals.Instance.Poison(3f);
        }

        // ------------------------------------------------------------------ pixelfx creatures (handbook §546)
        /// <summary>Boo rule: the player is facing the creature and close enough to see it.</summary>
        bool Watched(float d)
        {
            if (!pl || d > 9f) return false;
            var to = ToPlayer(out _); string f = pl.Facing;
            var face = f == "e" ? Vector3.right : f == "w" ? Vector3.left : f == "n" ? Vector3.forward : Vector3.back;
            return Vector3.Dot(face, -to) > 0.55f;
        }

        void SlimeHop(Vector3 to, float d) { Slime(to, d); }

        /// <summary>Slithers in a lazy S towards you; coils for a beat (the tell), lunges once, then slides back out of reach: hit and run.</summary>
        void Snake(Vector3 to, float d)
        {
            clock += Time.deltaTime; fx.Speed = state == 1 ? 2.2f : 1f;
            if (state == 0)
            {
                Pose(0, 1f);
                if (!Engaged) { var g = home - transform.position; g.y = 0; if (g.magnitude > 0.8f) Move(g.normalized, 0.7f); else Move(new Vector3(Mathf.Cos(phase * 0.7f), 0, Mathf.Sin(phase * 0.7f)), 0.5f); return; }
                var side = new Vector3(-to.z, 0, to.x) * Mathf.Sin(phase * 2.2f) * 0.8f;
                if (cd > 0f) Move((-to + side).normalized, 2.2f);            // recovering: backs off
                else { Move((to * Mathf.Clamp(d - 2f, -0.5f, 1f) + side).normalized, 1.6f); if (d < 2.6f) { state = 1; clock = 0; dir = to; EchoAlert.Show(transform, size + 0.9f, 0.5f); EchoSfx.Play("vsnake", 0.5f, 0.9f); } }
            }
            else if (state == 1)
            {
                float k = clock / 0.5f; Warn(k); Pose(0, 1f); art.localPosition = new Vector3(Mathf.Sin(clock * 55f) * 0.03f, 0, 0); sr.flipX = dir.x < 0;
                if (k >= 1f) { state = 2; clock = 0; sr.color = tint; hitDone = false; EchoSfx.Play("whoosh", 0.35f, 1.4f); }
            }
            else
            {
                Pose(0.02f, 1f); bool ok = Move(dir, 7f);
                ToPlayer(out float dd); if (!hitDone && dd < 0.95f) { hitDone = true; EchoVitals.Instance?.TakeHit(dmg, transform.position, "claw-swipe"); }
                if (clock > 0.38f || !ok) { state = 0; cd = Random.Range(2.2f, 3.2f); }
            }
        }

        /// <summary>Flutters erratically around the player at head height; every few seconds picks a moment, hovers, dives, bites and flies off high.</summary>
        void Bat(Vector3 to, float d)
        {
            clock += Time.deltaTime; float flutter = Mathf.Sin(phase * 7f) * 0.12f + Mathf.Sin(phase * 3.1f) * 0.1f;
            if (state == 0)
            {
                Pose(1.3f + flutter, 1f);
                if (!Engaged) { var g = home - transform.position; g.y = 0; Move(g.magnitude > 1.5f ? g.normalized : new Vector3(Mathf.Cos(phase), 0, Mathf.Sin(phase * 1.3f)), 1.4f); return; }
                wanderAng += orbit * Time.deltaTime * 1.1f + Mathf.Sin(phase * 2.3f) * Time.deltaTime;
                var ring = pl.transform.position + new Vector3(Mathf.Cos(wanderAng), 0, Mathf.Sin(wanderAng)) * 3.2f; var g2 = ring - transform.position; g2.y = 0;
                Move(g2.normalized, Mathf.Clamp(g2.magnitude * 1.6f, 1f, 4.5f));
                if (cd <= 0f && d < 5.5f) { state = 1; clock = 0; dir = to; EchoAlert.Show(transform, size + 0.9f, 0.5f); EchoSfx.Play("vbat", 0.55f, 1.1f); }
            }
            else if (state == 1)
            {
                float k = clock / 0.4f; Warn(k * 0.8f); Pose(1.5f + 0.2f * k, 1f); dir = to;
                if (k >= 1f) { state = 2; clock = 0; sr.color = tint; hitDone = false; EchoSfx.Play("whoosh", 0.35f, 1.7f); }
            }
            else if (state == 2)
            {
                float k = Mathf.Clamp01(clock / 0.45f); Pose(Mathf.Lerp(1.5f, 0.35f, k), 1f); Move(dir, 6.5f);
                ToPlayer(out float dd); if (!hitDone && dd < 0.9f && k > 0.4f) { hitDone = true; EchoVitals.Instance?.TakeHit(dmg, transform.position, "claw-swipe"); }
                if (clock > 0.55f) { state = 3; clock = 0; wanderAng = Mathf.Atan2(-to.z, -to.x); }
            }
            else
            {
                float k = Mathf.Clamp01(clock / 0.9f); Pose(Mathf.Lerp(0.5f, 2.4f, k), 1f); Move(-to, 5f);
                if (clock > 1.1f) { state = 0; cd = Random.Range(2f, 3.4f); }
            }
        }

        /// <summary>Frog: sits and croaks, hops away in short arcs when you come within three metres or a burst goes off.</summary>
        void Frog()
        {
            clock += Time.deltaTime; ToPlayer(out float d); call -= Time.deltaTime;
            if (state == 0)
            {
                Pose(0, 1f); rest -= Time.deltaTime;
                if (call <= 0f) { call = Random.Range(5f, 11f); if (d < 14f) EchoSfx.Play("vfrog", Mathf.Lerp(0.35f, 0.12f, d / 14f), Random.Range(0.9f, 1.15f)); }
                bool scared = (pl && d < 3f) || cd > 0f;
                if (scared || rest <= 0f)
                {
                    var away = transform.position - (pl ? pl.transform.position : transform.position); away.y = 0;
                    dir = scared ? (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.right) : (home - transform.position + new Vector3(Random.Range(-2f, 2f), 0, Random.Range(-2f, 2f))).normalized;
                    if (cd > 0f) { var g = goal - transform.position; g.y = 0; if (g.sqrMagnitude > 0.1f) dir = g.normalized; }
                    state = 1; clock = 0; EchoSfx.Play("hop", 0.15f, 1.3f);
                }
            }
            else
            {
                const float T = 0.34f; float k = clock / T; Move(dir, (cd > 0f ? 2.2f : 1.3f) / T); Pose(Mathf.Sin(k * Mathf.PI) * 0.35f, 1f);
                if (k >= 1f) { state = 0; rest = Random.Range(1.5f, 5f); }
            }
        }

        /// <summary>Birds, butterflies and wisps: drift in loose loops around home with a nudge away from neighbours; birds and butterflies
        /// bolt upward when the player gets within four metres, then settle back.</summary>
        void Flyer()
        {
            ToPlayer(out float d); call -= Time.deltaTime;
            bool bird = skin == "critter-bird", wisp = skin == "critter-wisp", fly = skin == "critter-butterfly";
            bool scared = !wisp && ((pl && d < 4f) || cd > 0f);
            // heading turns slowly towards a target that itself drifts: steady flight with gentle curves, never a jitter
            wanderAng += orbit * (bird ? 0.35f : 0.5f) * Time.deltaTime + (Mathf.PerlinNoise(phase * 0.15f, rest) - 0.5f) * (bird ? 1.2f : 1.8f) * Time.deltaTime;
            var want = new Vector3(Mathf.Cos(wanderAng), 0, Mathf.Sin(wanderAng));
            var toHome = home - transform.position; toHome.y = 0; if (toHome.magnitude > 4f) want = Vector3.Lerp(want, toHome.normalized, Mathf.Clamp01((toHome.magnitude - 4f) / 3f)).normalized;
            foreach (var o in All) { if (!o || o == this || o.kind != Kind.Critter || !o.fx) continue; var off = transform.position - o.transform.position; off.y = 0; if (off.magnitude < 1.5f && off.sqrMagnitude > 0.001f) want += off.normalized * 0.6f; }
            if (scared && pl) { var away = transform.position - pl.transform.position; away.y = 0; if (away.sqrMagnitude > 0.01f) want = away.normalized; }
            if (dir.sqrMagnitude < 0.01f) dir = want;
            dir = Vector3.RotateTowards(dir, want.normalized, (scared ? 6f : bird ? 1.6f : 2.2f) * Time.deltaTime, 0f); dir.y = 0; dir.Normalize();
            float sp = scared ? 4.5f : bird ? 1.6f : wisp ? 0.5f : 0.7f;
            var np = transform.position + dir * (sp * Time.deltaTime); np.y = EchoTerrain.Height(np.x, np.z); transform.position = np;   // fliers cross water and rocks
            // mirror to the direction of travel on screen, with a little hysteresis so a near-vertical heading does not flicker
            var cam = Camera.main; float sx = cam ? Vector3.Dot(dir, cam.transform.right) : dir.x;
            if (sx > 0.15f) sr.flipX = false; else if (sx < -0.15f) sr.flipX = true;
            float h = scared ? 3f : bird ? 1.8f + Mathf.Sin(phase * 0.8f) * 0.4f : wisp ? 1.1f : 1.2f + Mathf.Sin(phase * 1.1f) * 0.25f;
            vel.y = Mathf.Lerp(vel.y, h, Time.deltaTime * 2f); Pose(vel.y + (fly ? Mathf.Sin(phase * 5f) * 0.05f : 0f), 1f);
            if (call <= 0f) { call = Random.Range(6f, 14f); if (bird && d < 13f) EchoSfx.Play("vbird", Mathf.Lerp(0.3f, 0.1f, d / 13f), Random.Range(0.9f, 1.2f)); }
        }

        /// <summary>Village animals: little hops between idle pauses; they keep two and a half metres from the player and run from bursts.</summary>
        void Critter()
        {
            clock += Time.deltaTime; ToPlayer(out float d);
            if (pl && d < 2.5f && cd <= 0f) { var away = transform.position - pl.transform.position; away.y = 0; goal = transform.position + away.normalized * 4f; wait = 0; cd = 1.2f; }
            // keep a body's width apart: two animals standing in one spot swap which is drawn in front, and one seems to turn into the other
            foreach (var o in All)
            {
                if (!o || o == this) continue; var off = transform.position - o.transform.position; off.y = 0; float od = off.magnitude;
                if (od < 0.7f) { Move(od > 0.01f ? off / od : new Vector3(Mathf.Cos(phase), 0, Mathf.Sin(phase)), 1.6f); if (wait > 0f && o.kind == Kind.Critter) goal = transform.position; }
            }
            var g = goal - transform.position; g.y = 0; bool fleeing = cd > 0f;
            if (g.magnitude > 0.25f && wait <= 0f)
            {
                if (!Move(g.normalized, fleeing ? 4.2f : 1.1f)) goal = transform.position;
                float h = Mathf.Abs(Mathf.Sin(phase * (fleeing ? 16f : 9f))); Pose(h * (fleeing ? 0.22f : 0.12f), 1f + 0.12f * h);
            }
            else
            {
                Pose(0, 1f + Mathf.Sin(phase * 2.5f) * 0.03f); wait -= Time.deltaTime;
                if (wait <= 0f && g.magnitude <= 0.25f) { goal = home + new Vector3(Random.Range(-3.5f, 3.5f), 0, Random.Range(-3.5f, 3.5f)); wait = Random.Range(1.5f, 5f); }
            }
        }
    }

    /// <summary>Puts the monsters and animals into the valley once the town exists: packs in the meadows south and east of the
    /// village, chickens, cats, a dog, rabbits and frogs around the houses and the pond.</summary>
    public sealed class EchoMobSpawner : MonoBehaviour
    {
        public static void Boot()
        {
            if (FindFirstObjectByType<EchoMobSpawner>()) return;
            var go = new GameObject("EchoMobSpawner");
            go.AddComponent<EchoMobSpawner>();
        }

        IEnumerator Start()
        {
            float t = 0; while ((!FindFirstObjectByType<EchoPlayer>() || !EchoTerrain.T) && t < 60f) { t += Time.unscaledDeltaTime; yield return null; }
            yield return new WaitForSeconds(1.5f);
            if (!FindFirstObjectByType<EchoPlayer>() || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nomobs") >= 0) yield break;
            int n = 0;
            // packs: (centre, kind, sprite, size, count). Slimes, ghosts, frogs, birds, butterflies, wisps, snakes and bats are the pixelfx
            // critter sheets (handbook §546); beetles, mushrooms, spiders and the farm animals keep the old atlas pictures (no matching sheet).
            n += Pack(new Vector2(16, -50), EchoMob.Kind.Slime, new[] { "critter-slime" }, 0.9f, 5);
            n += Pack(new Vector2(34, -46), EchoMob.Kind.Slime, new[] { "critter-slime" }, 1f, 4);
            n += Pack(new Vector2(34, -46), EchoMob.Kind.Beetle, new[] { "beetle_a" }, 1.05f, 1);
            n += Pack(new Vector2(-6, -52), EchoMob.Kind.Mushroom, new[] { "mushroom_a", "mushroom_b" }, 0.95f, 2);
            n += Pack(new Vector2(-6, -52), EchoMob.Kind.Ghost, new[] { "critter-ghost" }, 1f, 2);
            n += Pack(new Vector2(50, -24), EchoMob.Kind.Beetle, new[] { "beetle_b", "spider_a" }, 1.1f, 2);
            n += Pack(new Vector2(50, -24), EchoMob.Kind.Slime, new[] { "critter-slime" }, 0.85f, 3);
            n += Pack(new Vector2(40, -34), EchoMob.Kind.Snake, new[] { "critter-snake" }, 1f, 2);
            n += Pack(new Vector2(-14, -46), EchoMob.Kind.Bat, new[] { "critter-bat" }, 1f, 3);
            // animals
            n += Pack(new Vector2(-12, -8), EchoMob.Kind.Critter, new[] { "chicken_a", "chicken_b" }, 0.55f, 4);
            n += Pack(new Vector2(7, 5), EchoMob.Kind.Critter, new[] { "cat_a", "cat_b" }, 0.6f, 2);
            n += Pack(new Vector2(-5, 9), EchoMob.Kind.Critter, new[] { "dog_a" }, 0.7f, 1);
            n += Pack(new Vector2(22, -28), EchoMob.Kind.Critter, new[] { "rabbit_a", "rabbit_b" }, 0.5f, 3);
            n += Pack(new Vector2(24, -36), EchoMob.Kind.Critter, new[] { "critter-frog" }, 1f, 3);
            n += Pack(new Vector2(4, -22), EchoMob.Kind.Critter, new[] { "critter-bird" }, 1f, 3);
            n += Pack(new Vector2(10, -14), EchoMob.Kind.Critter, new[] { "critter-butterfly" }, 1f, 3);
            n += Pack(new Vector2(-6, -44), EchoMob.Kind.Critter, new[] { "critter-wisp" }, 1f, 2);
            Debug.Log($"[MOB] spawned {n}");
        }

        static int Pack(Vector2 centre, EchoMob.Kind kind, string[] sprites, float size, int count)
        {
            int made = 0;
            for (int i = 0; i < count; i++)
            {
                for (int tries = 0; tries < 30; tries++)
                {
                    var c = centre + Random.insideUnitCircle * (2.5f + tries * 0.3f); var p = new Vector3(c.x, EchoTerrain.Height(c.x, c.y), c.y);
                    if (!EchoTerrain.CanStep(p + Vector3.right * 0.3f, p)) continue;
                    if (EchoMob.Spawn(kind, sprites[Random.Range(0, sprites.Length)], p, size * Random.Range(0.92f, 1.1f))) made++;
                    break;
                }
            }
            return made;
        }
    }
}
