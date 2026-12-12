using UnityEngine;

namespace EchoDemo
{
    /// <summary>Walks an exported PixelPipe character around on the XZ plane (WASD / arrows, Shift = run).
    /// Animator states are the exported clip names: idle_s, walk_e, run_n ...</summary>
    public class EchoPlayer : MonoBehaviour
    {
        public float walkSpeed = 3.2f, runSpeed = 5.6f;
        public static bool Locked;                 // a conversation or menu holds the player still
        public bool Moving, Running;               // read by EchoDust
        public bool SlowMove;                      // the water-ball charge lets the caster shuffle at half speed
        public static float CombatUntil;           // standing still uses battle_idle_ until this time (EchoCast keeps it ahead during a fight, §509)
        public float ShuffleScale = 0.45f;         // speed while a cast owns the body (EchoCast raises it, §503)
        public bool Busy;                          // a skill presentation owns the body (EchoSkill)
        public string Facing => facing;
        public System.Func<Vector2> drive;                  // test hook: a scripted direction replaces the keyboard
        public bool autoWalk, autoRun;                       // scripted demo path (used by the capture run)
        public Vector2 bounds = new Vector2(300, 300);
        public bool useRoomColliderGround;
        public Vector4 roomWalkRect = new Vector4(-24.5f, 24.5f, 1.5f, 34.5f); // minX, maxX, minZ, maxZ
        public bool Dashing { get; private set; }
        float dashReady;
        Animator anim; string facing = "s", current = "";
        float t;

        void Awake()
        {
            anim = GetComponentInChildren<Animator>();
            EchoWorldState.HeroTransform = transform;
            // SpriteLit is also shared by vegetation. Only the hero may draw through occluders.
            var sprite = GetComponentInChildren<SpriteRenderer>(true);
            if (!sprite) return;
            var properties = new MaterialPropertyBlock();
            sprite.GetPropertyBlock(properties);
            properties.SetFloat("_PlayerSilhouette", 1f);
            sprite.SetPropertyBlock(properties);
        }
        void OnEnable() { EchoWorldState.HeroTransform = transform; }

        void Update()
        {
            if (Dashing) return;
            if (!Busy && !Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue && Time.time >= dashReady && Input.GetKeyDown(KeyCode.Space)) { StartCoroutine(Dash()); return; }
            if (Busy && !SlowMove) { Moving = Running = false; return; }
            bool shuffle = Busy;
            Vector2 d = Locked ? Vector2.zero : drive != null ? drive() : autoWalk ? AutoPath() : new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            bool run = !shuffle && !Locked && (Input.GetKey(KeyCode.LeftShift) || autoRun || drive != null);
            if (d.sqrMagnitude > 0.01f)
            {
                d.Normalize();
                if (!shuffle) facing = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (d.x > 0 ? "e" : "w") : (d.y > 0 ? "n" : "s");
                var p = transform.position + new Vector3(d.x, 0, d.y) * ((shuffle ? walkSpeed * ShuffleScale : run ? runSpeed : walkSpeed) * Time.deltaTime);
                TryStepTo(p, d);
            }
            Moving = d.sqrMagnitude > 0.01f; Running = Moving && run;
            if (!shuffle) Play((d.sqrMagnitude > 0.01f ? (run ? "run_" : "walk_") : Time.time < CombatUntil ? "battle_idle_" : "idle_") + facing);
        }

        void TryStepTo(Vector3 p, Vector2 dir)
        {
            var from = transform.position;
            if (useRoomColliderGround)
            {
                p.x = Mathf.Clamp(p.x, roomWalkRect.x, roomWalkRect.y);
                p.z = Mathf.Clamp(p.z, roomWalkRect.z, roomWalkRect.w);
                if (TrySampleRoomGround(p.x, p.z, from.y, out float y))
                {
                    p.y = y;
                    transform.position = p;
                    return;
                }
                bool xFirst = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y);
                if (xFirst)
                {
                    if (TrySampleRoomGround(p.x, from.z, from.y, out y)) { transform.position = new Vector3(p.x, y, from.z); return; }
                    if (TrySampleRoomGround(from.x, p.z, from.y, out y)) { transform.position = new Vector3(from.x, y, p.z); return; }
                }
                else
                {
                    if (TrySampleRoomGround(from.x, p.z, from.y, out y)) { transform.position = new Vector3(from.x, y, p.z); return; }
                    if (TrySampleRoomGround(p.x, from.z, from.y, out y)) { transform.position = new Vector3(p.x, y, from.z); return; }
                }
                return;
            }

            p.x = Mathf.Clamp(p.x, -bounds.x, bounds.x);
            p.z = Mathf.Clamp(p.z, -bounds.y, bounds.y);
            if (!EchoTerrain.CanStep(from, p))
            {
                var px = new Vector3(p.x, from.y, from.z);
                var pz = new Vector3(from.x, from.y, p.z);
                p = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y)
                    ? (EchoTerrain.CanStep(from, px) ? px : EchoTerrain.CanStep(from, pz) ? pz : from)
                    : (EchoTerrain.CanStep(from, pz) ? pz : EchoTerrain.CanStep(from, px) ? px : from);
            }
            if (p != from)
            {
                p.y = EchoTerrain.Height(p.x, p.z);
                transform.position = p;
            }
        }

        static bool TrySampleRoomGround(float x, float z, float fromY, out float groundY)
        {
            if (Physics.Raycast(new Vector3(x, fromY + 2.5f, z), Vector3.down, out var hit, 8f)
                && Mathf.Abs(hit.point.y - fromY) <= 1.1f)
            {
                groundY = hit.point.y;
                return true;
            }
            groundY = fromY;
            return false;
        }

        /// <summary>Space: an explosive 4.6 m dash with camera punch, afterimages, and linear speed streaks, invulnerable while it lasts.</summary>
        void DashTest() { if (!Dashing) { dashReady = 0; StartCoroutine(Dash()); } }
        System.Collections.IEnumerator Dash()
        {
            Vector2 h = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            var dir = h.sqrMagnitude > 0.01f ? new Vector3(h.x, 0, h.y).normalized : facing == "e" ? Vector3.right : facing == "w" ? Vector3.left : facing == "n" ? Vector3.forward : Vector3.back;
            if (h.sqrMagnitude > 0.01f) facing = Mathf.Abs(h.x) > Mathf.Abs(h.y) ? (h.x > 0 ? "e" : "w") : (h.y > 0 ? "n" : "s");
            Dashing = true; Moving = true; Running = true; dashReady = Time.time + 0.78f;
            Play("run_" + facing);
            if (anim) anim.speed = 1.65f;
            EchoVitals.Instance?.Invulnerable(0.26f);

            EchoSfx.Play("whoosh", 0.62f, 1.38f);
            EchoCamera.Punch(0.09f, 0.24f);
            EchoCamera.Kick(-dir, 0.42f);
            EchoImpulse.Shake(transform.position, 0.22f);
            SpawnDashMotionStreaks(transform.position + Vector3.up * 0.55f, -dir, 18);

            var sr = GetComponentInChildren<SpriteRenderer>();
            const float DashDur = 0.20f, DashDist = 4.6f;
            float prevEase = 0f, afterTimer = 0f, streakTimer = 0f;

            for (float k = 0f; k < DashDur; k += Time.deltaTime)
            {
                float u = Mathf.Clamp01((k + Time.deltaTime) / DashDur);
                float ease = 1f - (1f - u) * (1f - u) * (1f - u);   // OutCubic explosive burst then crisp stop
                float stepDist = (ease - prevEase) * DashDist;
                prevEase = ease;

                var from = transform.position;
                var p = from + dir * stepDist;
                TryStepTo(p, new Vector2(dir.x, dir.z));

                afterTimer -= Time.deltaTime;
                if (afterTimer <= 0f && sr)
                {
                    afterTimer = 0.022f;
                    EchoBattleVfx.SpawnAfterimage(sr, new Color(0.58f, 0.88f, 1.0f, 0.58f), 0.18f, 1.05f);
                }
                streakTimer -= Time.deltaTime;
                if (streakTimer <= 0f)
                {
                    streakTimer = 0.045f;
                    SpawnDashMotionStreaks(transform.position + Vector3.up * 0.52f, -dir, 8);
                }
                yield return null;
            }

            if (anim) anim.speed = 1f;
            if (sr) sr.color = Color.white;
            Vector2 endIn = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            bool keepRun = endIn.sqrMagnitude > 0.01f && !Locked;
            Dashing = false; Moving = keepRun; Running = keepRun;
            // Sync animation immediately on dash end so there is never a 1-2 frame blank/stale pose
            string nextState = (keepRun ? (Input.GetKey(KeyCode.LeftShift) ? "run_" : "walk_") : Time.time < CombatUntil ? "battle_idle_" : "idle_") + facing;
            current = "";
            Play(nextState);
        }

        static void SpawnDashMotionStreaks(Vector3 origin, Vector3 backDir, int count)
        {
            var go = new GameObject("dash-linear-blur");
            go.transform.position = origin;
            if (backDir.sqrMagnitude > 0.001f) go.transform.rotation = Quaternion.LookRotation(backDir);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false;
            main.duration = 0.25f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.11f, 0.19f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(9.5f, 16.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.055f, 0.11f);
            main.startColor = new Color(0.82f, 0.94f, 1.0f, 0.78f);
            main.gravityModifier = 0f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 32;

            var em = ps.emission; em.enabled = false;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Box;
            sh.scale = new Vector3(0.55f, 0.85f, 0.15f);

            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.45f, 0.85f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0.88f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = EchoFx.SpriteMat();
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.lengthScale = 6.2f;
            pr.velocityScale = 0.14f;
            pr.sortingOrder = 68;

            ps.Emit(count);
            Destroy(go, 0.45f);
        }

        /// <summary>Turn towards a world point (talking to somebody).</summary>
        public void Face(Vector3 p)
        {
            var d = p - transform.position;
            facing = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0 ? "e" : "w") : (d.z > 0 ? "n" : "s");
            Play("idle_" + facing);
        }

        /// <summary>Turn towards a world point while a skill owns the body, playing `prefix`+direction (nt >= 0 jumps to that normalized time, nt < 0 keeps the running one).</summary>
        public void Aim(Vector3 p, string prefix, float nt)
        {
            var d = p - transform.position;
            string nf = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0 ? "e" : "w") : (d.z > 0 ? "n" : "s");
            if (nf == facing && current == prefix + nf) return;
            float t0 = nt >= 0 ? nt : (anim && current.StartsWith(prefix) ? anim.GetCurrentAnimatorStateInfo(0).normalizedTime : 0f);
            facing = nf; current = prefix + nf; if (anim.HasState(0, Animator.StringToHash(current))) anim.Play(current, 0, Mathf.Clamp01(t0));
        }

        /// <summary>Play a one-shot clip (`interact_` for picking something up or starting a talk) for `seconds`, holding the body still meanwhile.
        /// Ignored while something else already owns the body.</summary>
        public void Gesture(string prefix, float seconds) { if (!Busy && !Dashing && anim) StartCoroutine(GestureRoutine(prefix, seconds)); }
        System.Collections.IEnumerator GestureRoutine(string prefix, float seconds)
        {
            Busy = true; Moving = Running = false; PlayClip(prefix + facing);
            yield return new WaitForSeconds(seconds);
            Busy = false; current = "";
        }

        /// <summary>Force a clip (skills), even if it is already the current one.</summary>
        public void PlayClip(string state) { current = ""; Play(state); }

        Vector2 AutoPath()
        {
            t += Time.deltaTime;
            float c = t % 16f;
            return c < 4 ? Vector2.right : c < 8 ? Vector2.up : c < 12 ? Vector2.left : Vector2.down;
        }

        void Play(string state)
        {
            if (state == current) return;
            int hash = Animator.StringToHash(state);
            if (!anim.HasState(0, hash)) state = state.Replace("run_", "walk_");
            if (!anim.HasState(0, Animator.StringToHash(state))) return;
            current = state; anim.Play(state, 0, 0f);
        }
    }
}
