using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>命中反馈入口：将配置中的闪白、受击位移、镜头、粒子、音效和 hit-stop 统一派发。</summary>
    public sealed class EchoFeedbackHub : MonoBehaviour
    {
        const float KnockbackReturnSeconds = 0.12f;

        sealed class FlashState
        {
            public Color original;
            public Coroutine routine;
        }

        sealed class KnockbackState
        {
            public Vector3 original;
            public Coroutine routine;
        }

        static EchoFeedbackHub instance;
        static readonly Dictionary<SpriteRenderer, FlashState> flashes = new();
        static readonly Dictionary<Transform, KnockbackState> knockbacks = new();

        /// <summary>供调试工具监听的反馈事件，参数为配置和命中位置。</summary>
        public static event System.Action<CombatFeedbackProfile, Vector3> Played;

        /// <summary>播放一份命中反馈配置。targetVisual 只用于视觉受击反馈，不移动目标逻辑根节点。</summary>
        public static void Play(CombatFeedbackProfile profile, Vector3 at, Vector3 dir, Transform targetVisual)
        {
            if (!profile) return;
            var hub = EnsureInstance();

            int elem = ResolveProfileElement(profile);
            bool heavy = profile.priority >= 2;
            if (targetVisual)
            {
                if (profile.flashSeconds > 0f || elem != 0)
                {
                    var renderer = targetVisual.GetComponent<SpriteRenderer>();
                    if (!renderer) renderer = targetVisual.GetComponentInChildren<SpriteRenderer>();
                    // §525: a living thing flashes red when it is hurt (mobs, animals, wild species: every EchoTarget that moves a
                    // sprite child). Sprites are tinted by multiplying, so the old white flash changed nothing on a white sprite.
                    var owner = targetVisual.GetComponentInParent<IFeedbackTarget>(); bool living = owner != null && owner.IsLivingTarget;
                    if (renderer && living) Hurt(renderer, dir, elem, heavy);
                    else if (renderer && profile.flashSeconds > 0f) hub.Flash(renderer, profile.flashColor, profile.flashSeconds);
                }

                if (profile.hitStopSeconds > 0f)
                {
                    var animator = targetVisual.GetComponentInChildren<Animator>();
                    if (animator) EchoHitStop.Freeze(animator, profile.hitStopSeconds);
                }

                if (profile.knockback > 0f && dir.sqrMagnitude > 0.0001f)
                    hub.Knockback(targetVisual, dir, profile.knockback);
            }

            // §524: contact freezes the whole game for a few frames. Freezing only the target's Animator (above) did nothing for
            // targets without one (stumps, most mobs), so most hits had no pause at all.
            if (profile.hitStopSeconds > 0f) EchoCombatTime.Stop(profile.hitStopSeconds);
            EchoWorldState.RequestCameraPunch(profile.cameraZoomPunch, profile.shake);
            if (profile.impulse > 0f) EchoImpulse.Shake(at, profile.impulse);
            if (profile.lightKind == 1) { EchoLightFlash.Fire(at); }
            else if (profile.lightKind == 2) { EchoLightFlash.Lightning(at); }
            else if (profile.lightKind == 3) { EchoLightFlash.Ice(at); }

            bool played3d = false;
            var rotation = dir.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(dir.normalized)
                : Quaternion.identity;

            if (profile.vfxPreset && profile.vfxPreset.prefab)
            {
                EchoVfxPool.Play(profile.vfxPreset.prefab, at, rotation, profile.vfxPreset.ToOverrides());
                if (!string.IsNullOrEmpty(profile.vfxPreset.pixelAccentFx))
                    EchoPixelFx.Play(profile.vfxPreset.pixelAccentFx, at, profile.vfxPreset.pixelAccentHeight);
                played3d = true;
            }

            bool playPixel = !played3d || profile.keepPixelAccentWith3D;
            var effect = playPixel && !string.IsNullOrEmpty(profile.pixelFx)
                ? EchoPixelFx.Play(profile.pixelFx, at, profile.pixelFxHeight)
                : null;
            if (effect && profile.pixelFxDirectional) effect.FaceDirection(dir);
            bool pixel = effect != null || played3d;
            var burst = profile.burst;
            if (!pixel && burst != null && burst.enabled && burst.count > 0)
                EchoFx.Burst(at, burst.color, burst.count, burst.speed, burst.size, burst.life, burst.gravity, burst.spreadUp);

            if (!pixel && profile.priority >= 1) hub.ImpactFlash(at, burst != null ? burst.color : profile.flashColor);

            if (!played3d && !pixel && profile.vfxPrefab)
                EchoVfxPool.Play(profile.vfxPrefab, at, rotation);

            if (!string.IsNullOrEmpty(profile.audioId)) EchoSfx.Play(profile.audioId, profile.priority >= 2 ? 0.95f : profile.priority == 1 ? 0.85f : 0.6f, 1f);
            Played?.Invoke(profile, at);
        }

        /// <summary>A quick expanding white disc at the impact point: the cheapest thing that reads as "something hit".</summary>
        void ImpactFlash(Vector3 at, Color tint)
        {
            var o = new GameObject("impact");
            var sr = o.AddComponent<SpriteRenderer>();
            sr.sprite = EchoFx.Disc; sr.sharedMaterial = EchoFx.Glow;
            sr.color = new Color(tint.r, tint.g, tint.b, 0.85f); sr.sortingOrder = 210;
            o.transform.position = at; o.transform.localScale = Vector3.one * 0.4f;
            StartCoroutine(ImpactFlashRoutine(o.transform, sr));
        }

        System.Collections.IEnumerator ImpactFlashRoutine(Transform t, SpriteRenderer sr)
        {
            const float life = 0.13f;
            for (float e = 0f; e < life; e += Time.unscaledDeltaTime)
            {
                if (!t) yield break;
                float k = e / life;
                t.localScale = Vector3.one * Mathf.Lerp(0.4f, 1.5f, k);
                if (sr) { var c = sr.color; c.a = 0.85f * (1f - k); sr.color = c; }
                yield return null;
            }
            if (t) Destroy(t.gameObject);
        }

        static int ResolveProfileElement(CombatFeedbackProfile profile)
        {
            if (!profile) return 0;
            if (profile.lightKind == 1) return 2;
            if (profile.lightKind == 3) return 1;
            if (profile.lightKind == 2) return 3;
            string n = profile.name;
            if (string.IsNullOrEmpty(n)) return 0;
            if (n.IndexOf("Fire", System.StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            if (n.IndexOf("Ice", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Water", System.StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (n.IndexOf("Bolt", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Resonance", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Wind", System.StringComparison.OrdinalIgnoreCase) >= 0) return 3;
            return 0;
        }

        static readonly Color HurtRed = new Color(1f, 0.22f, 0.2f, 1f);
        static readonly int HitRedId = Shader.PropertyToID("_HitRed"), HitWhiteId = Shader.PropertyToID("_HitWhite");
        static readonly int HitElemId = Shader.PropertyToID("_HitElem"), HitElemAmtId = Shader.PropertyToID("_HitElemAmt");
        readonly Dictionary<SpriteRenderer, Coroutine> hurts = new Dictionary<SpriteRenderer, Coroutine>();
        readonly Dictionary<SpriteRenderer, int> hurtLinesFrame = new Dictionary<SpriteRenderer, int>();
        readonly Dictionary<SpriteRenderer, int> hurtConeFrame = new Dictionary<SpriteRenderer, int>();
        readonly Dictionary<SpriteRenderer, int> hurtElemFrame = new Dictionary<SpriteRenderer, int>();
        MaterialPropertyBlock block;

        /// <summary>The hurt flash of a living thing: two white frames followed by a red/elemental ramp cooldown on the sprite.</summary>
        public static void Hurt(SpriteRenderer renderer, Vector3 blow, int elem = 0, bool heavy = false)
        {
            if (!renderer) return;
            var hub = EnsureInstance();
            if (hub.hurts.TryGetValue(renderer, out var running) && running != null) hub.StopCoroutine(running);
            // Echo/SpriteLit sprites flush themselves; every other sprite (mobs, animals: Sprites/Default) gets a copy drawn on top of it
            // through Echo/HurtOverlay, so any creature that can be struck shows the same flash (§527)
            bool own = renderer.sharedMaterial && renderer.sharedMaterial.HasProperty(HitRedId);
            hub.hurts[renderer] = hub.StartCoroutine(hub.HurtRoutine(renderer, own ? null : hub.Overlay(renderer), elem, heavy));
        }

        void SpawnExitCone(Vector3 center, Vector3 exitDir, int elem)
        {
            Vector3 exitPos = center + exitDir * 0.45f;
            Color coneColor = elem == 2 ? new Color(1f, 0.58f, 0.18f, 0.95f)
                            : elem == 1 ? new Color(0.45f, 0.85f, 1f, 0.95f)
                            : elem == 3 ? new Color(0.45f, 1f, 0.68f, 0.95f)
                            : new Color(1f, 0.90f, 0.55f, 0.95f);

            var rot = Quaternion.LookRotation(exitDir);
            var go = new GameObject("exit-cone-burst");
            go.transform.SetPositionAndRotation(exitPos, rot);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop();
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.30f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 13.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            main.startColor = coneColor;
            main.gravityModifier = 0.08f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 24;
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 18f;
            sh.radius = 0.08f;
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.15f)));
            var cl = ps.colorOverLifetime;
            cl.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(coneColor, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            cl.color = g;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = EchoFx.SpriteMat();
            pr.renderMode = ParticleSystemRenderMode.Stretch;
            pr.lengthScale = 3.2f;
            pr.velocityScale = 0.12f;
            ps.Emit(16);
            Destroy(go, 0.55f);

            var ringGo = new GameObject("exit-cone-ring");
            ringGo.transform.SetPositionAndRotation(exitPos, rot);
            var rsr = ringGo.AddComponent<SpriteRenderer>();
            rsr.sprite = EchoFx.Ring;
            rsr.sharedMaterial = EchoFx.Glow;
            rsr.sortingOrder = 212;
            rsr.color = coneColor;
            StartCoroutine(ExitConeRingRoutine(ringGo.transform, rsr, exitPos, exitDir, coneColor));
        }

        IEnumerator ExitConeRingRoutine(Transform t, SpriteRenderer sr, Vector3 startPos, Vector3 dir, Color col)
        {
            const float life = 0.18f;
            for (float e = 0f; e < life; e += Time.unscaledDeltaTime)
            {
                if (!t) yield break;
                float k = e / life;
                float ease = 1f - (1f - k) * (1f - k);
                t.position = startPos + dir * (0.42f * ease);
                t.localScale = Vector3.one * Mathf.Lerp(0.25f, 1.85f, ease);
                if (sr) sr.color = new Color(col.r, col.g, col.b, col.a * (1f - k));
                yield return null;
            }
            if (t) Destroy(t.gameObject);
        }

        static Material overlayMat;
        /// <summary>The copy that carries the flash for a sprite whose own shader cannot: a child renderer one sorting step above it.</summary>
        SpriteRenderer Overlay(SpriteRenderer source)
        {
            var t = source.transform.Find("hurt-overlay"); SpriteRenderer o = t ? t.GetComponent<SpriteRenderer>() : null;
            if (!o)
            {
                var go = new GameObject("hurt-overlay"); go.transform.SetParent(source.transform, false); go.transform.localPosition = new Vector3(0f, 0f, -0.01f);
                o = go.AddComponent<SpriteRenderer>();
                if (!overlayMat) overlayMat = new Material(Shader.Find("Echo/HurtOverlay"));
                o.sharedMaterial = overlayMat;
            }
            o.sortingLayerID = source.sortingLayerID; o.sortingOrder = source.sortingOrder + 1; o.sprite = source.sprite; o.flipX = source.flipX; o.flipY = source.flipY;
            return o;
        }

        IEnumerator HurtRoutine(SpriteRenderer renderer, SpriteRenderer overlay, int elem, bool heavy = false)
        {
            var drawn = overlay ? overlay : renderer;
            Vector3 jitterOrigin = renderer ? renderer.transform.localPosition : Vector3.zero;
            float jitterAmp = heavy ? 0.085f : 0.048f;
            // unscaled: the flash has to show while the hit-stop holds the game still. A frame never advances the beat by more than
            // 1/30 s, so a hitch on the hit frame cannot skip the white or the red beat.
            // beats: crisp white impact frame (0.048s / 0.065s heavy), full hurt red flush + horizontal hit jitter, then cooling off.
            float whiteDur = heavy ? 0.065f : 0.048f;
            for (float t = 0f; t < 0.44f; t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f))
            {
                if (!renderer) yield break;
                float white = t < whiteDur ? 1f : 0f;
                float red = t < whiteDur ? 0f : t < 0.20f ? 1f : 0.65f * (1f - (t - 0.20f) / 0.24f);
                float elemAmt = elem > 0 ? (t < whiteDur ? 0f : t < 0.14f ? 1f : Mathf.Clamp01(1f - (t - 0.14f) / 0.30f)) : 0f;
                if (t < 0.16f)
                {
                    float decay = 1f - t / 0.16f;
                    float jx = Mathf.Sin(t * 145f) * jitterAmp * decay;
                    renderer.transform.localPosition = new Vector3(jitterOrigin.x + jx, jitterOrigin.y, jitterOrigin.z);
                }
                else if (renderer.transform.localPosition != jitterOrigin)
                {
                    renderer.transform.localPosition = jitterOrigin;
                }
                if (overlay) { overlay.sprite = renderer.sprite; overlay.flipX = renderer.flipX; overlay.flipY = renderer.flipY; overlay.enabled = renderer.enabled; }   // follow the animation
                if (drawn) SetHurt(drawn, red, white, elem, elemAmt);
                yield return null;
            }
            if (overlay) Destroy(overlay.gameObject);
            if (renderer)
            {
                renderer.transform.localPosition = jitterOrigin;
                if (!overlay) SetHurt(renderer, 0f, 0f, 0, 0f);
                hurts.Remove(renderer);
            }
        }

        void SetHurt(SpriteRenderer renderer, float red, float white, int elem, float elemAmt)
        {
            if (block == null) block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.SetFloat(HitRedId, red);
            block.SetFloat(HitWhiteId, white);
            block.SetFloat(HitElemId, elem);
            block.SetFloat(HitElemAmtId, elemAmt);
            renderer.SetPropertyBlock(block);
        }


        void Flash(SpriteRenderer renderer, Color color, float seconds)
        {
            if (!renderer || seconds <= 0f) return;
            if (flashes.TryGetValue(renderer, out var state))
            {
                if (state.routine != null) StopCoroutine(state.routine);
            }
            else
            {
                state = new FlashState { original = renderer.color };
                flashes.Add(renderer, state);
            }

            float strength = Mathf.Clamp01(color.a);
            renderer.color = new Color(
                Mathf.Lerp(state.original.r, color.r, strength),
                Mathf.Lerp(state.original.g, color.g, strength),
                Mathf.Lerp(state.original.b, color.b, strength),
                state.original.a);
            state.routine = StartCoroutine(RestoreFlash(renderer, state, seconds));
        }

        IEnumerator RestoreFlash(SpriteRenderer renderer, FlashState state, float seconds)
        {
            // held at full strength for the first 40 %, then eased back to the sprite's own colour
            var from = renderer ? renderer.color : state.original;
            for (float e = 0f; e < seconds; e += Time.unscaledDeltaTime)
            {
                if (!renderer) yield break;
                float k = Mathf.Clamp01((e / seconds - 0.4f) / 0.6f);
                var c = Color.Lerp(from, state.original, k * k); c.a = renderer.color.a; renderer.color = c;
                yield return null;
            }
            if (renderer) { var c = state.original; c.a = renderer.color.a; renderer.color = c; }
            if (renderer && flashes.TryGetValue(renderer, out var current) && current == state)
                flashes.Remove(renderer);
        }

        void Knockback(Transform visual, Vector3 worldDirection, float distance)
        {
            if (!visual || distance <= 0f) return;
            if (knockbacks.TryGetValue(visual, out var state))
            {
                if (state.routine != null) StopCoroutine(state.routine);
            }
            else
            {
                state = new KnockbackState { original = visual.localPosition };
                knockbacks.Add(visual, state);
            }

            Vector3 localDirection = visual.parent
                ? visual.parent.InverseTransformDirection(worldDirection.normalized)
                : worldDirection.normalized;
            Vector3 hitPosition = state.original + localDirection * distance;
            visual.localPosition = hitPosition;
            state.routine = StartCoroutine(ReturnKnockback(visual, state, hitPosition));
        }

        IEnumerator ReturnKnockback(Transform visual, KnockbackState state, Vector3 hitPosition)
        {
            float elapsed = 0f;
            while (elapsed < KnockbackReturnSeconds)
            {
                if (!visual) yield break;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / KnockbackReturnSeconds);
                t = t * t * (3f - 2f * t);
                visual.localPosition = Vector3.Lerp(hitPosition, state.original, t);
                yield return null;
            }

            if (visual) visual.localPosition = state.original;
            if (visual && knockbacks.TryGetValue(visual, out var current) && current == state)
                knockbacks.Remove(visual);
        }

        static EchoFeedbackHub EnsureInstance()
        {
            if (instance) return instance;
            instance = FindFirstObjectByType<EchoFeedbackHub>();
            if (instance) return instance;

            var go = new GameObject("EchoFeedbackHub");
            instance = go.AddComponent<EchoFeedbackHub>();
            DontDestroyOnLoad(go);
            return instance;
        }

        void OnDestroy()
        {
            foreach (var pair in flashes)
                if (pair.Key) pair.Key.color = pair.Value.original;
            foreach (var pair in knockbacks)
                if (pair.Key) pair.Key.localPosition = pair.Value.original;
            flashes.Clear();
            knockbacks.Clear();
            if (instance == this) instance = null;
        }
    }
}
