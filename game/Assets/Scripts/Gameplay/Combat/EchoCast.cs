using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>The casting hand (handbook §503). One spell, two analog inputs, and the physics follow from them:
    ///   hold left             pour mana in: the charge grows (amount M, 0..1); a tap is simply a very small charge
    ///   + hold right          squeeze it: the charge shrinks and hardens (compression C, 0..1)
    ///   release left          throw it at the cursor
    ///   space while pouring   drop the charge and dodge, 60% of the mana comes back
    /// A loose shot (low C) lobs in an arc, lands where the cursor is and bursts: wide, soaking, shoves everything outward.
    /// A squeezed one (high C) flies flat and fast, punches through several targets and kicks the caster back.
    /// It replaces the mouse handling of EchoMagic and EchoFreeMagic; the keys 1..6 still pick the element.</summary>
    [DefaultExecutionOrder(-50)]
    public sealed class EchoCast : MonoBehaviour
    {
        public const float MaxMana = 100f, Regen = 9f, PourSeconds = 1.1f, SqueezeSeconds = 0.9f, QuickCost = 6f, QuickGap = 0.26f;
        public static EchoCast Instance { get; private set; }
        public float Mana { get; private set; } = MaxMana;
        public float Amount { get; private set; }
        public float Squeeze { get; private set; }
        public bool Pouring { get; private set; }
        public Vector3 AimPoint { get; private set; }
        EchoTarget aimTarget;
        /// <summary>0 water, 1 fire, 2 wind, 3 heal: the hotbar's six slots map onto four elements (1-3 are all water now).</summary>
        public static int Element => EchoMagic.Form < 3 ? 0 : EchoMagic.Form - 2;
        public static readonly int[] Slots = { 0, 3, 4, 5 };

        EchoPlayer pl; Animator an; SpriteRenderer playerSr; float quickCd, spent, squeezePulse, held; bool ownsBody, oldOff;
        SpriteRenderer orb, pulse, landRing; EchoPixelFx orbFx; EchoVfxRig chargeRig; LineRenderer line;
        public static string Suffix(int el) => el == 1 ? "fire" : el == 2 ? "wind" : "water";
        VisualElement view, chargeBlock, manaFill, waterFill, pressureFill; Label manaText, chargeText;
        EchoVec.Gfx reticleGfx; Label reticleBadge;
        Vector3 reticleWorldPt; bool reticleHitTarget, reticleHitObstacle; Shot reticleShot;

        public static void Boot()
        {
            var p = FindFirstObjectByType<EchoPlayer>();
            if (p && !p.GetComponent<EchoCast>()) p.gameObject.AddComponent<EchoCast>();
        }

        void Awake() { Instance = this; pl = GetComponent<EchoPlayer>(); an = GetComponentInChildren<Animator>(); playerSr = GetComponentInChildren<SpriteRenderer>(); pl.ShuffleScale = 0.72f; DisableLegacy(); }
        void DisableLegacy() { var a = GetComponent<EchoMagic>(); var b = GetComponent<EchoFreeMagic>(); if (a) a.enabled = false; if (b) b.enabled = false; oldOff = true; }
        void Start()
        {
            view = EchoUi.Mount(this, "EchoUi/Magic");
            if (view != null)
            {
                chargeBlock = view.Q("charge"); chargeText = view.Q<Label>("charge-text");
                manaText = view.Q<Label>("mana-text"); manaFill = view.Q("mana-fill");
                waterFill = view.Q("water-fill"); pressureFill = view.Q("pressure-fill");

                reticleGfx = new EchoVec.Gfx();
                reticleGfx.pickingMode = PickingMode.Ignore;
                view.Add(reticleGfx);

                reticleBadge = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                EchoVec.FontOn(reticleBadge);
                reticleBadge.style.position = Position.Absolute;
                reticleBadge.style.fontSize = 13;
                reticleBadge.style.unityTextAlign = TextAnchor.MiddleCenter;
                reticleBadge.style.color = new Color(1f, 0.92f, 0.58f, 1f);
                reticleBadge.style.textShadow = new TextShadow { offset = new Vector2(1f, 1f), blurRadius = 0f, color = new Color(0.06f, 0.04f, 0.03f, 0.95f) };
                reticleBadge.style.display = DisplayStyle.None;
                view.Add(reticleBadge);

                EchoUi.Show(view, false);
            }
        }
        void OnDisable() { if (Pouring) Cancel(0f); EchoCamera.Lead = Vector3.zero; }

        // ------------------------------------------------------------------ the numbers every part reads
        public struct Shot
        {
            public int element; public float m, c;
            public float radius, speed, gravity, range, blast, damage, knock; public int pierce;
            public float Power => Mathf.Clamp01((0.25f + m * 0.75f) * (0.5f + c * 0.5f) * 1.25f);   // 0..1, drives every piece of feedback
        }

        /// <summary>Amount and compression to physics. Element only bends the same rules (fire flies flatter and burns, wind has no
        /// weight at all), so the hand learns one thing.</summary>
        public static Shot Solve(int element, float m, float c)
        {
            m = Mathf.Clamp01(m); c = Mathf.Clamp01(c);
            var s = new Shot { element = element, m = m, c = c };
            s.radius = Mathf.Lerp(0.18f, 1.15f, Mathf.Pow(m, 0.85f)) * (1f - 0.6f * c);   // §508: the ball itself grows with the mana: 0.2 m for a tap, over a metre when full
            s.speed = (element == 2 ? 15f : element == 1 ? 9.5f : 10f) + (element == 2 ? 14f : 20f) * c;
            s.gravity = element == 2 ? 0f : Mathf.Lerp(element == 1 ? 9f : 14f, 1.2f, c);
            s.range = Mathf.Lerp(5.5f, 12f, m) + 12f * c;
            s.blast = Mathf.Max(0.35f, (0.7f + 3.6f * m) * (1f - 0.85f * c)) * (element == 2 ? 1.25f : 1f);   // §507: mana is coverage: 0.7 m for a tap, 4.3 m for a full pour
            s.damage = (9f + 24f * m) * (1f + 1.4f * c) * (element == 1 ? 1.1f : element == 2 ? 0.8f : 1f);
            s.knock = (2.2f + 7f * m) * (0.6f + 1.1f * c) * (element == 2 ? 1.7f : 1f);
            s.pierce = c >= 0.55f ? 1 + Mathf.FloorToInt(3f * c * m + 0.5f) : 0;
            return s;
        }
        public static float Cost(float m, float c) => 5f + 25f * m + 14f * c;

        // ------------------------------------------------------------------ input
        void Update()
        {
            if (!oldOff) DisableLegacy();
            if (!Pouring) Mana = Mathf.Min(MaxMana, Mana + Regen * Time.deltaTime);
            bool can = !EchoPlayer.Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue && !pl.Dashing && !EchoWorldState.UiBlocked;
            // §507: one water spell. Keys 1-4 are water, fire, wind, heal (forms 0, 3, 4, 5 of the old six-slot table)
            if (can && !Pouring) for (int i = 0; i < Slots.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i) && EchoMagic.Unlocked(Slots[i])) EchoMagic.Form = Slots[i];
            if (EchoMagic.Form == 1 || EchoMagic.Form == 2) EchoMagic.Form = 0;
            Aim(); Direct(can);
            quickCd -= Time.deltaTime;
            if (!Pouring)
            {
                if (!can || (pl.Busy && !ownsBody)) return;
                if (Input.GetMouseButtonDown(0) && quickCd <= 0f) { if (Mana >= 4f) Begin(); else { quickCd = 0.4f; Dry(); } }
                return;
            }
            if (!can) { Cancel(0.6f); return; }
            if (Input.GetKeyDown(KeyCode.Space)) { Cancel(0.6f); return; }   // EchoPlayer runs after us and takes the same key press as the dodge
            if (Input.GetMouseButton(0) && Amount < 1f && Mana > 0f) { float d = Mathf.Min(1f - Amount, Time.deltaTime / PourSeconds); Amount += d; Pay(25f * d); }
            if (Input.GetMouseButton(1) && Squeeze < 1f && Mana > 0f) { float d = Mathf.Min(1f - Squeeze, Time.deltaTime / SqueezeSeconds); Squeeze += d; Pay(14f * d); }
            Hold();
            if (!Input.GetMouseButton(0)) Release();
        }

        void Pay(float n) { n = Mathf.Min(n, Mana); Mana -= n; spent += n; }

        static readonly RaycastHit[] aimRayHits = new RaycastHit[8];
        void Aim()
        {
            var cam = Camera.main; if (!cam) return;
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            aimTarget = null;

            // 1. Soft snap to living EchoTarget near the cursor ray so angled top-down clicks never shoot past enemies onto far ground
            float bestScore = 0.78f;
            foreach (var t in EchoTarget.All)
            {
                if (!t || t.Hp <= 0 || t.transform.root == transform.root) continue;
                Vector3 chest = t.transform.position + Vector3.up * 0.65f;
                Vector3 toChest = chest - ray.origin;
                float proj = Vector3.Dot(toChest, ray.direction);
                if (proj <= 0.5f) continue;
                float perp = Vector3.Distance(ray.origin + ray.direction * proj, chest);
                if (perp < bestScore) { bestScore = perp; aimTarget = t; }
            }
            if (aimTarget) { AimPoint = aimTarget.transform.position + Vector3.up * 0.65f; return; }

            // 2. Raycast real terrain / props / walls so slopes & steps align accurately with cursor
            int hitCount = Physics.RaycastNonAlloc(ray, aimRayHits, 90f, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue; Vector3 bestPt = Vector3.zero; bool gotHit = false;
            for (int i = 0; i < hitCount; i++)
            {
                var h = aimRayHits[i];
                if (!h.collider || h.transform.root == transform.root) continue;
                if (h.distance < nearest) { nearest = h.distance; bestPt = h.point; gotHit = true; }
            }
            if (gotHit) { AimPoint = bestPt; return; }

            // 3. Fallback horizontal plane at player feet
            var plane = new Plane(Vector3.up, transform.position);
            if (plane.Raycast(ray, out float e)) AimPoint = ray.GetPoint(e);
        }
        Vector3 Dir() { var d = AimPoint - transform.position; d.y = 0; return d.sqrMagnitude < 0.01f ? Vector3.right : d.normalized; }

        /// <summary>The camera half of the hand: look gently toward the aim while a fight is on without drifting the cursor off target.</summary>
        void Direct(bool can)
        {
            bool fight = false; Vector3 mid = Vector3.zero; int n = 0;
            foreach (var m in EchoMob.All) if (m && m.Engaged) { fight = true; mid += m.transform.position; n++; }
            var want = Vector3.zero;
            if (can && (Pouring || fight)) { var d = AimPoint - transform.position; d.y = 0; want = Vector3.ClampMagnitude(d, 6f) * (Pouring ? 0.14f : 0.14f); }
            EchoCamera.Lead = want;
            if (Pouring) EchoCamera.Punch(0.01f + 0.03f * Amount, Squeeze * Squeeze * 0.008f);
            if (fight) EchoCamera.Stage(mid / n, 0.28f, 0.3f);
            if (fight || Pouring) EchoPlayer.CombatUntil = Time.time + 3f;   // guard stance between casts
        }

        // ------------------------------------------------------------------ quick cast
        void Quick()
        {
            if (Element == 3) { quickCd = 0.8f; if (Mana >= 14f) { Mana -= 14f; Heal(0.2f); } else Dry(); return; }
            if (Mana < QuickCost) { quickCd = 0.4f; Dry(); return; }
            Mana -= QuickCost; quickCd = QuickGap;
            Throw(Solve(Element, 0.2f, 0.25f));
            StartCoroutine(Flick(0.14f));
        }

        IEnumerator Flick(float seconds)
        {
            ownsBody = true; pl.Busy = true; pl.SlowMove = true; if (an) an.speed = 1f;
            pl.Aim(transform.position + Dir(), "cast_", 0.34f);
            for (float t = 0; t < seconds && !Pouring; t += Time.deltaTime) yield return null;
            if (!Pouring) Free();
        }

        void Free() { if (!ownsBody) return; ownsBody = false; pl.Busy = false; pl.SlowMove = false; if (an) an.speed = 1f; }
        AudioSource hum;   // the looping bed under a held charge
        void Dry() { EchoSfx.Play("error", 0.4f); }

        // ------------------------------------------------------------------ pour, squeeze, release
        void Begin()
        {
            StopAllCoroutines(); held = 0f; Pouring = true; Amount = 0f; Squeeze = 0f; spent = 0f; Pay(4f); Amount = 0.1f;   // a tap: the smallest charge, 4 mana
            ownsBody = true; pl.Busy = true; pl.SlowMove = true;   // the cast owns the body: EchoPlayer stops choosing idle / walk clips
            pl.Aim(transform.position + Dir(), "cast_", 0f); EchoSfx.Play(Element == 1 ? "chargefire" : Element == 2 ? "chargewind" : "charge", 0.45f);
            if (hum) Destroy(hum.gameObject); hum = EchoSfx.Bed(Element == 1 ? "chargeloopfire" : Element == 2 ? "chargeloopwind" : "chargeloop");   // held for as long as the charge is (§520)   // the element gathering: its own recorded swell (§519)
            var o = new GameObject("cast-orb");
            o.transform.rotation = Quaternion.LookRotation(Dir(), Vector3.up);
            orb = o.AddComponent<SpriteRenderer>(); orb.sprite = EchoFx.Disc; orb.sharedMaterial = EchoFx.Glow; orb.sortingOrder = 72;
            int el = Element;
            chargeRig = EchoBattleVfx.AttachChargeVisual(o.transform, el, isCastElement: true);
            if (chargeRig)
            {
                orb.enabled = false;
                chargeRig.SetChargeProgress(Amount, Squeeze);
            }
            else
            {
                o.AddComponent<EchoBillboard>();
                orb.color = Tint(el);
            }
            orbLight = EchoFxLight.Follow(o.transform, LightTint(el), 1.5f, 2.5f, el == 1 ? 0.18f : 0.06f);   // §602 the charge lights the caster and the ground
            var p = new GameObject("cast-pulse"); pulse = p.AddComponent<SpriteRenderer>(); pulse.sprite = EchoFx.Ring; pulse.sharedMaterial = EchoFx.Glow; pulse.sortingOrder = 73; p.AddComponent<EchoBillboard>();
            var r = new GameObject("cast-land"); landRing = r.AddComponent<SpriteRenderer>(); landRing.sprite = EchoFx.Ring; landRing.sharedMaterial = EchoFx.Glow; landRing.sortingOrder = 40; r.transform.rotation = Quaternion.Euler(90, 0, 0);
            var l = new GameObject("cast-line"); line = l.AddComponent<LineRenderer>(); line.sharedMaterial = EchoFx.Glow; line.positionCount = 0; line.numCapVertices = 0; line.sortingOrder = 41; line.textureMode = LineTextureMode.Stretch;
        }

        /// <summary>Sheet height per metre of radius, so the drawn ball is as wide as the real one (the water orb fills about 45% of its frame).</summary>
        public static float OrbScale(int el) => el == 0 ? 4.6f : 4.2f;
        EchoFxLight orbLight;
        /// <summary>§602 the colour a spell lights the world with: deeper than the sprite tint, so the light reads as the element on bright ground.</summary>
        public static Color LightTint(int el) => el == 1 ? new Color(1f, 0.42f, 0.1f) : el == 2 ? new Color(0.35f, 1f, 0.6f) : el == 3 ? new Color(0.4f, 1f, 0.4f) : new Color(0.15f, 0.55f, 1f);
        public static Color Tint(int el) => el == 1 ? new Color(1f, 0.62f, 0.25f) : el == 2 ? new Color(0.75f, 1f, 0.8f) : el == 3 ? new Color(0.6f, 1f, 0.6f) : new Color(0.45f, 0.82f, 1f);

        /// <summary>Everything the player sees while holding: the charge in the hand at its true size, the squeeze pulse closing on
        /// it, and where it will go: the arc and the burst circle for a loose shot, a long thin lane for a squeezed one.</summary>
        void Hold()
        {
            var s = Solve(Element, Amount, Squeeze); var d = Dir(); var tint = Tint(s.element);
            // §509: the cast clip plays its wind-up (first 0.16 s), then holds on that pose while the charge is held; the release plays the rest
            held += Time.deltaTime; bool wound = held >= EchoMagic.WindUp;
            // the bed swells in under the opening gather, grows with the amount and rises in pitch as it is squeezed
            if (hum) { hum.volume = Mathf.Clamp01((held - 0.35f) / 0.6f) * Mathf.Lerp(0.16f, 0.5f, Amount); hum.pitch = 0.88f + 0.14f * Amount + 0.32f * Squeeze; }
            pl.Aim(transform.position + d, "cast_", wound ? EchoMagic.WindUp / EchoMagic.ClipLen : -1f); if (an) an.speed = wound ? 0f : 1f;
            var hand = transform.position + Vector3.up * 1.02f + d * (0.62f + s.radius * 0.25f);
            float jit = Squeeze * Squeeze * 0.035f;

            // Dynamic occlusion sorting: when aiming away from the camera, tuck the charge orb & pulse behind the player's sprite
            int baseOrder = playerSr ? playerSr.sortingOrder : 0;
            var cam = Camera.main;
            Vector3 camFwdFlat = cam ? new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z).normalized : Vector3.forward;
            bool behindPlayer = cam && Vector3.Dot(d, camFwdFlat) > 0.08f;
            int orbOrder = behindPlayer ? baseOrder - 4 : baseOrder + 4;
            int pulseOrder = behindPlayer ? baseOrder - 2 : baseOrder + 6;
            if (line) line.sortingOrder = behindPlayer ? baseOrder - 3 : baseOrder + 3;

            if (orb)
            {
                orb.transform.position = hand + new Vector3(Random.Range(-jit, jit), Random.Range(-jit, jit), 0);
                orb.transform.rotation = Quaternion.LookRotation(d, Vector3.up);
                if (chargeRig)
                {
                    chargeRig.SetChargeProgress(Amount, Squeeze);
                }
                else
                {
                    if (orbFx) { orbFx.SetSortingOrder(orbOrder); orbFx.SetHeight(Mathf.Lerp(1.45f, 2.85f, Amount) * (1f - 0.25f * Squeeze)); }
                    else { orb.sortingOrder = orbOrder; orb.transform.localScale = Vector3.one * s.radius * 2.2f; }
                    orb.color = Color.Lerp(orbFx ? Color.white : tint, new Color(1.6f, 1.6f, 1.8f), Squeeze * 0.55f);
                }
            }
            if (orbLight) { orbLight.Intensity = Mathf.Lerp(2.5f, 9f, Amount) * (1f + 0.6f * Squeeze); orbLight.Range = Mathf.Lerp(2.5f, 5f, Amount); }
            if (pulse)
            {
                bool sq = Input.GetMouseButton(1) && Squeeze < 1f; squeezePulse = sq ? (squeezePulse + Time.deltaTime / 0.3f) % 1f : 0f;
                pulse.enabled = sq && !chargeRig; pulse.sortingOrder = pulseOrder; pulse.transform.position = hand; pulse.transform.localScale = Vector3.one * Mathf.Lerp(s.radius * 3.2f, s.radius * 0.9f, squeezePulse);
                pulse.color = new Color(tint.r, tint.g, tint.b, 0.25f + 0.6f * squeezePulse);
            }
            // Synchronized physics prediction (matches EchoCastShot.Step: terrain, colliders, and EchoTarget hits)
            var from = hand;
            float dist = Mathf.Min(s.range, Mathf.Max(1.2f, Vector3.Distance(new Vector3(AimPoint.x, 0, AimPoint.z), new Vector3(from.x, 0, from.z))));
            float targetY = aimTarget ? AimPoint.y : Mathf.Max(AimPoint.y, EchoTerrain.Height(from.x + d.x * dist, from.z + d.z * dist) + 0.16f);
            var v0 = Launch(from, d, dist, s, targetY);

            const int MaxSteps = 36;
            const float StepDt = 0.032f;
            float reach = s.radius + 0.42f;
            Vector3 p = from, v = v0;
            Vector3 impactPt = from;
            bool hitTarget = false, hitObstacle = false;
            int ptCount = 1;
            if (line) { line.positionCount = MaxSteps; line.SetPosition(0, p); }

            for (int i = 1; i < MaxSteps; i++)
            {
                v.y -= s.gravity * StepDt;
                Vector3 next = p + v * StepDt;

                foreach (var t in EchoTarget.All)
                {
                    if (!t || t.Hp <= 0 || t.transform == transform) continue;
                    Vector3 c = t.transform.position + Vector3.up * 0.55f;
                    if (Vector3.Distance(c, next) <= reach || Vector3.Distance(c, (p + next) * 0.5f) <= reach)
                    {
                        next = c; hitTarget = true; break;
                    }
                }
                if (hitTarget)
                {
                    if (line) { line.SetPosition(ptCount++, next); }
                    impactPt = next; break;
                }

                float gy = EchoTerrain.Height(next.x, next.z) + 0.12f;
                if (next.y <= gy)
                {
                    next.y = gy;
                    if (line) { line.SetPosition(ptCount++, next); }
                    impactPt = next; hitObstacle = true; break;
                }

                if (Physics.Linecast(p, next, out var rh, ~0, QueryTriggerInteraction.Ignore) && rh.transform.root != transform.root && !(rh.collider is TerrainCollider))
                {
                    next = rh.point - (next - p).normalized * 0.08f;
                    if (line) { line.SetPosition(ptCount++, next); }
                    impactPt = next; hitObstacle = true; break;
                }

                if (line) line.SetPosition(ptCount++, next);
                p = next;
                impactPt = next;
                if (Vector3.Distance(from, next) >= s.range + 1.5f) break;
            }
            if (line)
            {
                line.positionCount = ptCount;
                float w = Mathf.Lerp(0.075f, 0.042f, Squeeze); line.startWidth = w; line.endWidth = w * 0.45f;
                Color lc = hitTarget ? new Color(1f, 0.42f, 0.18f) : hitObstacle ? new Color(1f, 0.72f, 0.22f) : tint;
                line.startColor = new Color(lc.r, lc.g, lc.b, 0.80f); line.endColor = new Color(lc.r, lc.g, lc.b, hitTarget || hitObstacle ? 0.65f : 0.22f);
            }
            if (landRing)
            {
                Vector3 ringPos = impactPt;
                ringPos.y = EchoTerrain.Height(ringPos.x, ringPos.z) + 0.10f;
                bool showBlastRing = s.blast >= 0.42f && s.pierce == 0;
                landRing.enabled = showBlastRing;
                if (showBlastRing)
                {
                    landRing.transform.position = ringPos; landRing.transform.localScale = Vector3.one * (s.blast / 0.9f);
                    Color rc = hitTarget ? new Color(1f, 0.40f, 0.18f) : hitObstacle ? new Color(1f, 0.72f, 0.20f) : tint;
                    landRing.color = new Color(rc.r, rc.g, rc.b, (hitTarget ? 0.34f : 0.22f) + 0.16f * Amount);
                }
            }
            reticleWorldPt = impactPt;
            reticleHitTarget = hitTarget;
            reticleHitObstacle = hitObstacle;
            reticleShot = s;
            if (view != null && chargeText != null) chargeText.text = s.pierce > 0 ? $"注入 {Amount:P0}   压缩 {Squeeze:P0}   穿透 {s.pierce}" : $"注入 {Amount:P0}   压缩 {Squeeze:P0}";
        }

        /// <summary>Launch velocity: reaches targetY at distance dist, supporting sloped terrain and elevated targets for both arcing and flat wind shots.</summary>
        static Vector3 Launch(Vector3 from, Vector3 dir, float dist, Shot s, float targetY = float.NaN)
        {
            float t = Mathf.Max(0.08f, dist / s.speed);
            float endY = float.IsNaN(targetY) ? (EchoTerrain.Height(from.x + dir.x * dist, from.z + dir.z * dist) + 0.25f) : targetY;
            float drop = from.y - endY;
            float vy = s.gravity > 0.01f ? (0.5f * s.gravity * t - drop / t) : (-drop / t);
            return dir * s.speed + Vector3.up * Mathf.Clamp(vy, -5f, 9f);
        }

        void Clear()
        {
            if (orbLight) orbLight.Release(); orbLight = null;
            if (hum) Destroy(hum.gameObject); hum = null;
            EchoBattleVfx.ReleaseProjectileVisual(chargeRig); chargeRig = null;
            if (orb) Destroy(orb.gameObject); if (pulse) Destroy(pulse.gameObject); if (landRing) Destroy(landRing.gameObject); if (line) Destroy(line.gameObject);
            orb = pulse = landRing = null; orbFx = null; line = null;
        }

        void Cancel(float refund)
        {
            Pouring = false; Mana = Mathf.Min(MaxMana, Mana + spent * refund); spent = 0; Amount = Squeeze = 0f; Clear(); Free();
        }

        void Release()
        {
            var s = Solve(Element, Amount, Squeeze); float m = Amount, c = Squeeze;
            Pouring = false; Amount = Squeeze = 0f; spent = 0; Clear(); if (an) an.speed = 1f;
            if (s.element == 3) Heal(m); else Throw(s);
            pl.Aim(transform.position + Dir(), "cast_", Mathf.Max(held, EchoMagic.WindUp) < EchoMagic.WindUp ? -1f : EchoMagic.WindUp / EchoMagic.ClipLen);
            quickCd = 0.12f; StartCoroutine(Recover(EchoMagic.ClipLen - EchoMagic.WindUp));   // the throw half of the clip
        }

        IEnumerator Recover(float seconds) { for (float t = 0; t < seconds && !Pouring; t += Time.deltaTime) yield return null; if (!Pouring) Free(); }

        void Throw(Shot s)
        {
            var d = Dir(); var from = transform.position + Vector3.up * 1.02f + d * (0.62f + s.radius * 0.25f);
            float dist = Mathf.Min(s.range, Mathf.Max(1.2f, Vector3.Distance(new Vector3(AimPoint.x, 0, AimPoint.z), new Vector3(from.x, 0, from.z))));
            float targetY = aimTarget ? AimPoint.y : Mathf.Max(AimPoint.y, EchoTerrain.Height(from.x + d.x * dist, from.z + d.z * dist) + 0.16f);
            EchoCastShot.Spawn(transform, from, Launch(from, d, dist, s, targetY), s);
            float pw = s.Power; EchoStory.Fire("first_magic");
            EchoSfx.Play(s.element == 1 ? "castfire" : s.element == 2 ? "castwind" : "cast", 0.45f + 0.3f * pw, Mathf.Lerp(1.35f, 0.8f, s.m) + s.c * 0.15f);
            EchoCamera.Kick(-d + Vector3.up * 0.15f, 0.05f + 0.5f * pw * (0.4f + s.c));           // recoil: the frame jumps back against the shot
            // §505: nothing leaves the hand except the shot itself (the thrust streak read as a second jet of water)
            if (pw > 0.3f) EchoImpulse.Shake(transform.position, 0.1f + 0.3f * pw);   // the muzzle sheet is the only flash at the hand
            float back = s.c * s.m * 0.55f;                                                        // and a hard squeezed shot shoves the caster
            if (back > 0.08f) { var p = transform.position - d * back; if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; } }
            Debug.Log($"[CAST] el={s.element} m={s.m:F2} c={s.c:F2} speed={s.speed:F1} blast={s.blast:F2} dmg={s.damage:F0} pierce={s.pierce} knock={s.knock:F1}");
        }

        void Heal(float m)
        {
            int n = Mathf.RoundToInt(Mathf.Lerp(10, 40, m)); EchoVitals.Instance?.Heal(n); EchoSfx.Play("heal", 0.6f); EchoStory.Fire("healed_once");
            var fx = EchoPixelFx.Play("heal", transform.position + Vector3.up * 0.05f, 4.2f);
            if (fx) { fx.transform.SetParent(transform, true); fx.Occlude(0.15f); }
            if (fx) { var hl = EchoFxLight.Follow(fx.transform, LightTint(3), 4f + 6f * m, 4f, 0.05f, 0.5f); if (hl) hl.Offset = Vector3.up * 0.9f; }
            if (EchoPet.Instance) EchoPet.Instance.Refresh();
        }

        void LateUpdate()
        {
            if (view == null || manaText == null) return;
            bool on = EchoHud.Visible && !EchoBattle.Active && !EchoHud.MenuOpen && !EchoHud.InDialogue && !EchoCapture.IsOpen && !EchoShopkeeper.IsOpen && (Pouring || Mana < MaxMana);
            EchoUi.Show(view, on);
            if (!on)
            {
                if (reticleGfx != null) reticleGfx.style.display = DisplayStyle.None;
                if (reticleBadge != null) reticleBadge.style.display = DisplayStyle.None;
                return;
            }
            EchoUi.Fill(manaFill, Mana / MaxMana); manaText.text = $"法力 {Mana:F0}/{MaxMana:F0}";
            // Keep bottom charge block hidden during pouring because compact gauges now track right beside the reticle
            EchoUi.Show(chargeBlock, false);
            UpdateReticleOverlay();
        }

        void UpdateReticleOverlay()
        {
            if (reticleGfx == null) return;
            if (!Pouring)
            {
                reticleGfx.style.display = DisplayStyle.None;
                if (reticleBadge != null) reticleBadge.style.display = DisplayStyle.None;
                return;
            }

            var cam = Camera.main;
            if (!cam) return;
            Vector3 sp = cam.WorldToScreenPoint(reticleWorldPt);
            if (sp.z <= 0f)
            {
                reticleGfx.style.display = DisplayStyle.None;
                if (reticleBadge != null) reticleBadge.style.display = DisplayStyle.None;
                return;
            }

            float canvasW = Screen.height > 0 ? Screen.width / (Screen.height / EchoVec.RefH) : EchoVec.RefW;
            Vector2 cv = EchoVec.ToCanvas(sp);
            float rx = Mathf.Clamp(cv.x, 28f, canvasW - 60f);
            float ry = Mathf.Clamp(cv.y, 28f, EchoVec.RefH - 42f);

            reticleGfx.style.display = DisplayStyle.Flex;
            reticleGfx.At(0f, 0f, canvasW, EchoVec.RefH);

            bool locked = reticleHitTarget;
            bool blocked = !locked && reticleHitObstacle;
            Shot shot = reticleShot;
            float amt = Amount, sq = Squeeze;
            Color elemCol = shot.element == 1 ? new Color(1.0f, 0.45f, 0.14f, 1f)
                          : shot.element == 2 ? new Color(0.28f, 0.94f, 0.56f, 1f)
                          : new Color(0.24f, 0.76f, 1.0f, 1f);
            Color mainCol = locked ? new Color(1.0f, 0.34f, 0.16f, 1f)
                          : blocked ? new Color(1.0f, 0.72f, 0.18f, 1f)
                          : elemCol;
            float pulsePhase = Mathf.Sin(Time.unscaledTime * 8f) * 0.5f + 0.5f;

            reticleGfx.draw = (p, w, h) => PaintReticle(p, rx, ry, mainCol, elemCol, locked, blocked, shot.pierce > 0, amt, sq, pulsePhase);
            reticleGfx.MarkDirtyRepaint();

            if (reticleBadge != null)
            {
                bool showBadge = shot.pierce > 0 || locked || blocked;
                reticleBadge.style.display = showBadge ? DisplayStyle.Flex : DisplayStyle.None;
                if (showBadge)
                {
                    reticleBadge.text = shot.pierce > 0 ? $"穿透×{shot.pierce}" : locked ? "锁定" : "受阻";
                    reticleBadge.style.color = shot.pierce > 0 ? new Color(1f, 0.92f, 0.52f, 1f) : mainCol;
                    reticleBadge.style.left = rx - 40f;
                    reticleBadge.style.top = ry + 22f;
                    reticleBadge.style.width = 80f;
                    reticleBadge.style.height = 18f;
                }
            }
        }

        static void PaintReticle(Painter2D p, float cx, float cy, Color mainCol, Color elemCol, bool locked, bool blocked, bool pierce, float amt, float sq, float pulse)
        {
            var ink = new Color(0.06f, 0.05f, 0.04f, 0.90f);

            // 1. Center anchor dot (or lock diamond / obstacle cross)
            if (locked)
            {
                float r = 14f - 2.5f * pulse;
                EchoVec.Poly(p, EchoVec.Dia(cx, cy, 4.5f), new Color(1f, 0.88f, 0.36f, 1f), ink, 1.8f);
                // 4 corner lock brackets
                float b = 6f;
                DrawCorner(p, cx - r, cy - r, b, b, ink, mainCol);
                DrawCorner(p, cx + r, cy - r, -b, b, ink, mainCol);
                DrawCorner(p, cx + r, cy + r, -b, -b, ink, mainCol);
                DrawCorner(p, cx - r, cy + r, b, -b, ink, mainCol);
            }
            else if (blocked)
            {
                float r = 9f;
                DrawLine(p, cx - r, cy - r, cx + r, cy + r, ink, 4.2f);
                DrawLine(p, cx - r, cy + r, cx + r, cy - r, ink, 4.2f);
                DrawLine(p, cx - r, cy - r, cx + r, cy + r, mainCol, 2.2f);
                DrawLine(p, cx - r, cy + r, cx + r, cy - r, mainCol, 2.2f);
            }
            else
            {
                EchoVec.Disc(p, cx, cy, 3.6f, mainCol, ink, 1.6f);
                float i0 = 7f, i1 = 13f;
                DrawLine(p, cx - i1, cy, cx - i0, cy, ink, 3.4f);
                DrawLine(p, cx + i0, cy, cx + i1, cy, ink, 3.4f);
                DrawLine(p, cx, cy - i1, cx, cy - i0, ink, 3.4f);
                DrawLine(p, cx, cy + i0, cx, cy + i1, ink, 3.4f);
                DrawLine(p, cx - i1, cy, cx - i0, cy, mainCol, 1.8f);
                DrawLine(p, cx + i0, cy, cx + i1, cy, mainCol, 1.8f);
                DrawLine(p, cx, cy - i1, cx, cy - i0, mainCol, 1.8f);
                DrawLine(p, cx, cy + i0, cx, cy + i1, mainCol, 1.8f);
            }

            // 2. Pierce sniper chevrons << >>
            if (pierce)
            {
                float xOff = 18f;
                var gold = new Color(1f, 0.90f, 0.42f, 1f);
                DrawLine(p, cx - xOff, cy - 6f, cx - xOff - 5f, cy, ink, 3.8f);
                DrawLine(p, cx - xOff - 5f, cy, cx - xOff, cy + 6f, ink, 3.8f);
                DrawLine(p, cx + xOff, cy - 6f, cx + xOff + 5f, cy, ink, 3.8f);
                DrawLine(p, cx + xOff + 5f, cy, cx + xOff, cy + 6f, ink, 3.8f);
                DrawLine(p, cx - xOff, cy - 6f, cx - xOff - 5f, cy, gold, 2.0f);
                DrawLine(p, cx - xOff - 5f, cy, cx - xOff, cy + 6f, gold, 2.0f);
                DrawLine(p, cx + xOff, cy - 6f, cx + xOff + 5f, cy, gold, 2.0f);
                DrawLine(p, cx + xOff + 5f, cy, cx + xOff, cy + 6f, gold, 2.0f);
            }

            // 3. Compact eye-line vertical gauges right beside the reticle (+28px): Amount (left) & Squeeze (right, 55% pierce tick)
            float gx = cx + 28f, gy = cy - 18f, gw = 4.5f, gh = 36f;
            // Amount bar
            EchoVec.Rect_(p, gx - 1f, gy - 1f, gw + 2f, gh + 2f, ink);
            float ah = Mathf.Clamp01(amt) * gh;
            if (ah > 0.5f) EchoVec.Rect_(p, gx, gy + (gh - ah), gw, ah, elemCol);

            // Squeeze bar + 55% pierce threshold tick
            float sx = gx + 7f;
            EchoVec.Rect_(p, sx - 1f, gy - 1f, gw + 2f, gh + 2f, ink);
            float sh = Mathf.Clamp01(sq) * gh;
            Color sqCol = sq >= 0.55f ? new Color(1f, 0.90f, 0.36f, 1f) : new Color(0.84f, 0.88f, 0.96f, 0.95f);
            if (sh > 0.5f) EchoVec.Rect_(p, sx, gy + (gh - sh), gw, sh, sqCol);
            float tickY = gy + gh * (1f - 0.55f);
            EchoVec.Rect_(p, sx - 1.5f, tickY - 0.8f, gw + 3f, 1.6f, new Color(1f, 0.84f, 0.25f, 1f));
        }

        static void DrawCorner(Painter2D p, float x, float y, float dx, float dy, Color ink, Color col)
        {
            DrawLine(p, x, y, x + dx, y, ink, 3.8f);
            DrawLine(p, x, y, x, y + dy, ink, 3.8f);
            DrawLine(p, x, y, x + dx, y, col, 2.0f);
            DrawLine(p, x, y, x, y + dy, col, 2.0f);
        }

        static void DrawLine(Painter2D p, float x0, float y0, float x1, float y1, Color col, float width)
        {
            p.strokeColor = col;
            p.lineWidth = width;
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.MoveTo(new Vector2(x0, y0));
            p.LineTo(new Vector2(x1, y1));
            p.Stroke();
        }

        /// <summary>Test hook: throw one shot without input.</summary>
        public void TestThrow(float m, float c, Vector3 at) { AimPoint = at; Throw(Solve(Element, m, c)); }
    }

    /// <summary>A thrown charge: flies under its own speed and weight, hits what it sweeps through, bursts on the ground, a wall
    /// or its last target. All consequences come from the Shot numbers.</summary>
    public sealed class EchoCastShot : MonoBehaviour
    {
        EchoCast.Shot s; Vector3 vel, start; Transform owner; int pierceLeft; float life = 4f, trail; EchoPixelFx fx; SpriteRenderer sr; EchoVfxRig rig3d;
        readonly HashSet<EchoTarget> hit = new();

        /// <summary>Where the sprite points. A lobbed shot climbs and then drops, and a long-tailed sprite turned to the true velocity
        /// swings its tail right over at the top of the arc (§523). The climb and fall only count for 30 %, so the tail tilts a little
        /// up, then a little down, and the ball still reads as flying forward.</summary>
        static Vector3 Heading(Vector3 v) => new Vector3(v.x, v.y * 0.3f, v.z);

        public static void Spawn(Transform owner, Vector3 from, Vector3 velocity, EchoCast.Shot shot)
        {
            var go = new GameObject("cast-shot"); go.transform.position = from;
            var o = go.AddComponent<EchoCastShot>(); o.s = shot; o.vel = velocity; o.owner = owner; o.start = from; o.pierceLeft = shot.pierce;
            o.rig3d = EchoBattleVfx.AttachProjectileVisual(go.transform, shot.element, true, Mathf.Lerp(0.75f, 1.3f, shot.m));
            if (o.rig3d == null)
            {
                var v = new GameObject("v"); v.transform.SetParent(go.transform, false); o.sr = v.AddComponent<SpriteRenderer>();
                string name = shot.element == 1 ? "fireball" : shot.element == 2 ? "wind-blade" : "water-orb";
                float h = shot.radius * EchoCast.OrbScale(shot.element) * (shot.element == 0 ? 1f : 1.3f);
                o.fx = EchoPixelFx.Attach(v, name, h, true, false, shot.element == 0 ? 24f : 0f, shot.element == 0, 70);
                if (o.fx) { if (shot.element != 0) o.fx.FaceDirection(Heading(velocity)); }
                { var tc = EchoCast.Tint(shot.element); EchoFx.Emitter(go.transform, Vector3.zero, new Color(tc.r, tc.g, tc.b, 0.75f), 16f + 20f * shot.m, 0.3f, 0.4f, 0.1f + 0.16f * shot.radius, shot.element == 1 ? -0.5f : 0.7f, shot.radius * 0.6f, 25f).Play(); }
                EchoFxLight.Follow(go.transform, EchoCast.LightTint(shot.element), 5f + 9f * shot.m, 3.5f + 2.5f * shot.m, shot.element == 1 ? 0.2f : 0.06f, 0.12f);
                if (!o.fx) { o.sr.sprite = EchoFx.Disc; o.sr.sharedMaterial = EchoFx.Glow; o.sr.sortingOrder = 70; o.sr.color = EchoCast.Tint(shot.element); v.transform.localScale = Vector3.one * shot.radius * 2.4f; v.AddComponent<EchoBillboard>(); }
            }
            else
            {
                go.transform.rotation = velocity.sqrMagnitude > 0.001f ? Quaternion.LookRotation(velocity.normalized) : Quaternion.identity;
            }
        }

        void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0f) return;
            int steps = Mathf.Clamp(Mathf.CeilToInt(vel.magnitude * dt / 0.5f), 1, 6); float h = dt / steps;
            for (int i = 0; i < steps; i++) if (Step(h)) return;
            life -= dt; if (life <= 0f || Vector3.Distance(start, transform.position) > s.range + 4f) Burst(transform.position, vel.normalized, null);
            trail -= dt;
            if (false && trail <= 0f) { trail = 0.05f; var c = EchoCast.Tint(s.element); EchoFx.Burst(transform.position, new Color(c.r, c.g, c.b, 0.7f), 1, 0.3f, 0.09f + 0.1f * s.m, 0.22f, s.element == 1 ? -0.5f : 0.6f, 0.3f); }
        }

        bool Step(float h)
        {
            Vector3 a = transform.position; vel.y -= s.gravity * h; Vector3 b = a + vel * h; var dir = vel.normalized;
            float reach = s.radius + 0.42f;
            foreach (var t in EchoTarget.All.ToArray())
            {
                if (!t || t.Hp <= 0 || hit.Contains(t) || t.transform == owner) continue;
                var c = t.transform.position + Vector3.up * 0.55f;
                if (Seg(c, a, b) > reach) continue;
                hit.Add(t); Strike(t, s.damage, dir, true);
                if (pierceLeft > 0)
                {
                    pierceLeft--; s.damage *= 0.85f; EchoPixelFx.Play("hit-spark", c, 1.25f); EchoCombatTime.Stop(0.02f + 0.03f * s.Power);
                    continue;
                }
                Burst(c, dir, t); return true;
            }
            float gy = EchoTerrain.Height(b.x, b.z) + 0.12f;
            if (b.y <= gy) { b.y = gy; Burst(b, dir, null); return true; }
            if (Physics.Linecast(a, b, out var rh, ~0, QueryTriggerInteraction.Ignore) && rh.transform.root != owner.root && !(rh.collider is TerrainCollider)) { Burst(rh.point - dir * 0.1f, dir, null); return true; }
            transform.position = b;
            if (rig3d && vel.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(vel.normalized);
            if (fx && s.element != 0) fx.FaceDirection(Heading(vel));
            return false;
        }

        static float Seg(Vector3 p, Vector3 a, Vector3 b) { var ab = b - a; float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f; return Vector3.Distance(p, a + ab * t); }

        /// <summary>One target takes the shot (or its burst): armour, the element's own reaction, the shove, and the kill moment.</summary>
        void Strike(EchoTarget t, float dmg, Vector3 dir, bool direct)
        {
            var mob = t.GetComponent<EchoMob>(); bool blocked = mob && mob.Armoured && s.c < 0.5f;
            if (blocked) { dmg *= 0.25f; t.Popup("弹开", new Color(0.8f, 0.8f, 0.85f)); EchoSfx.Play("hit", 0.5f, 1.8f); EchoPixelFx.Play("parry", t.transform.position + Vector3.up * 0.2f, 2.6f); }
            bool crit = false; if (!blocked && direct) dmg = EchoCombat.Roll(Mathf.Max(1, Mathf.RoundToInt(dmg)), t, out crit);   // a direct hit can crit (§517); splash cannot
            int d = Mathf.Max(1, Mathf.RoundToInt(dmg)); float pw = s.Power; int tier = blocked ? 0 : pw > 0.6f ? 2 : pw > 0.25f ? 1 : 0;
            var flat = dir; flat.y = 0; flat = flat.sqrMagnitude > 0.001f ? flat.normalized : Vector3.right;
            if (s.element == 1) t.Fire(d, flat); else if (s.element == 2) t.Gust(d, flat); else t.Hit(d, flat, true, tier, crit);
            if (!t.GetComponent<EchoMob>()) EchoStory.Fire("magic_hit");
            if (!blocked && direct) EchoCombat.Land(t.transform.position + Vector3.up * 1.6f, crit && s.element == 0);
            if (!blocked) EchoBody.Push(t, flat * s.knock * (direct ? 1f : 0.8f));
            if (mob) mob.Provoke();
            if (t.Hp <= 0)
            {
                bool lastOne = true; foreach (var m in EchoMob.All) if (m && m.Engaged && m.Alive) { lastOne = false; break; }
                EchoCombatTime.Slow(lastOne ? 0.22f : 0.5f, lastOne ? 0.32f : 0.1f); EchoCamera.Punch(lastOne ? 0.07f : 0.03f, 0f);
                EchoFx.Burst(t.transform.position + Vector3.up * 0.5f, Color.white, 14, 4.5f, 0.16f, 0.4f, 0.8f, 0.7f);
            }
        }

        /// <summary>The end of the flight: everything inside the blast takes a share and is thrown outward from the centre.</summary>
        void Burst(Vector3 at, Vector3 dir, EchoTarget direct)
        {
            float pw = s.Power; var tint = EchoCast.Tint(s.element);
            foreach (var t in EchoTarget.All.ToArray())
            {
                if (!t || t.Hp <= 0 || t == direct || hit.Contains(t) || t.transform == owner) continue;
                var off = t.transform.position - at; off.y = 0; float dd = off.magnitude; if (dd > s.blast + 0.3f) continue;
                hit.Add(t); float k = 1f - 0.55f * Mathf.Clamp01(dd / Mathf.Max(0.01f, s.blast));
                Strike(t, s.damage * 0.7f * k, dd > 0.05f ? off / dd : dir, false);
            }
            var ground = new Vector3(at.x, EchoTerrain.Height(at.x, at.z) + 0.05f, at.z);
            if (s.element == 0) EchoWorld.WaterEnvironment(ground, Mathf.Max(1.25f, s.blast), s.knock, dir);
            else EchoWorld.BlastEnvironment(ground, Mathf.Max(1.25f, s.blast), dir, s.element);
            bool played3d = EchoBattleVfx.PlayOverworldBurst(at, dir, s.element, pw);
            if (!played3d)
            {
                if (s.blast > 1.3f) EchoPixelFx.Play("cast-burst-" + EchoCast.Suffix(s.element), ground, s.blast * 2.45f, false, dir.x < 0f);   // the dome in the sheet is 85 of 208 px: this makes it the blast radius
                else EchoPixelFx.Play(s.element == 1 ? "fire-impact" : s.element == 2 ? "hit-spark" : "splash", at, Mathf.Max(1.4f, s.blast * 2.1f + s.c), false, dir.x < 0f);
                if (direct) EchoPixelFx.Play("cast-hit", direct.transform.position + Vector3.up * 0.2f, 1.3f + 1.4f * pw);
                EchoFx.Burst(at, new Color(tint.r, tint.g, tint.b, 0.9f), 8 + (int)(30 * pw * (0.4f + s.blast / 3f)), 2.5f + 4f * pw, 0.13f + 0.1f * s.m, 0.5f, s.element == 1 ? -0.3f : 1.4f, 0.8f);
            }
            Ring(ground, s.blast, tint);
            // §602 the burst lights the whole blast area hard, then dies away (was 3-12 for 0.18 s: barely seen in daylight)
            if (s.element == 1) EchoLightFlash.Fire(at + Vector3.up * 0.6f, 1f + pw); else EchoLightFlash.Burst(at + Vector3.up * 0.6f, EchoCast.LightTint(s.element), 10f + 18f * pw, 5f + s.blast * 2f);
            EchoImpulse.Shake(at, 0.12f + 0.56f * pw); EchoCamera.Kick(dir, 0.05f + 0.28f * pw * Mathf.Max(0.35f, s.c));
            EchoCombatTime.Stop(direct ? 0.045f + 0.095f * pw : 0.025f * pw);
            EchoSfx.Play(s.element == 0 ? "splash" : s.element == 1 ? "fire" : "wind", (s.element == 0 ? 0.45f : 0.65f) + 0.4f * pw, Mathf.Lerp(1.28f, 0.76f, s.m));   // fire lands as a blast (§522), not a punch
            if (direct && pw > 0.5f) EchoSfx.Play("hit", 0.52f + 0.28f * pw, 0.85f);
            EchoMob.StrikeAnimals(at, Mathf.Max(0.9f, s.blast), dir);   // animals inside the burst are struck like any creature
            EchoMob.Startle(at, s.blast + 5f);
            if (rig3d) { EchoBattleVfx.ReleaseProjectileVisual(rig3d); rig3d = null; }
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (rig3d) { EchoBattleVfx.ReleaseProjectileVisual(rig3d); rig3d = null; }
        }

        /// <summary>A flat ring on the ground that runs out to the blast radius and fades: the size of the burst, readable at a glance.</summary>
        static void Ring(Vector3 at, float radius, Color c)
        {
            var go = new GameObject("cast-ring"); go.transform.position = at; go.transform.rotation = Quaternion.Euler(90, 0, 0);
            var r = go.AddComponent<SpriteRenderer>(); r.sprite = EchoFx.Ring; r.sharedMaterial = EchoFx.Glow; r.sortingOrder = 42;
            go.AddComponent<EchoRingFx>().Init(r, radius / 0.9f, c);
        }
    }

    public sealed class EchoRingFx : MonoBehaviour
    {
        SpriteRenderer r; float to, t; Color c;
        public void Init(SpriteRenderer sr, float scale, Color col) { r = sr; to = scale; c = col; transform.localScale = Vector3.one * scale * 0.2f; }
        void Update()
        {
            t += Time.unscaledDeltaTime / 0.32f; float k = 1f - (1f - t) * (1f - t);
            transform.localScale = Vector3.one * Mathf.Lerp(to * 0.2f, to, k); r.color = new Color(c.r, c.g, c.b, 0.9f * (1f - t));
            if (t >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>Knockback as motion: a pushed target keeps its velocity, slides, slows by friction, and takes a second hit when
    /// it is thrown into something solid.</summary>
    public sealed class EchoBody : MonoBehaviour
    {
        public Vector3 Velocity; EchoTarget tg;
        public bool Flying => Velocity.sqrMagnitude > 1.5f;
        public static void Push(EchoTarget t, Vector3 v)
        {
            if (!t || !t.visual) return;   // fixed things (training stumps) do not slide
            var b = t.GetComponent<EchoBody>(); if (!b) { b = t.gameObject.AddComponent<EchoBody>(); b.tg = t; }
            v.y = 0; b.Velocity = Vector3.ClampMagnitude(b.Velocity + v, 16f);
        }
        void Update()
        {
            float sp = Velocity.magnitude; if (sp < 0.15f) { Velocity = Vector3.zero; return; }
            var p = transform.position + Velocity * Time.deltaTime;
            if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; }
            else
            {
                if (sp > 5f && tg && tg.Hp > 0)
                {
                    tg.Popup("撞击", new Color(1f, 0.85f, 0.5f)); tg.Hit(Mathf.RoundToInt(sp * 1.1f), -Velocity.normalized, false, 1);
                    EchoImpulse.Shake(transform.position, 0.25f); EchoFx.Burst(transform.position + Vector3.up * 0.3f, new Color(0.8f, 0.75f, 0.65f, 0.8f), 12, 2.5f, 0.2f, 0.5f, 0.6f, 0.5f);
                }
                Velocity = -Velocity * 0.15f;
            }
            Velocity = Vector3.MoveTowards(Velocity, Vector3.zero, 15f * Time.deltaTime);
        }
    }
}
