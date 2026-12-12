using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>只暂停指定 Animator 和粒子，不改 Time.timeScale，并限制连续命中的总暂停时长。</summary>
    public sealed class EchoHitStop : MonoBehaviour
    {
        const float MaxStackedSeconds = 0.12f;

        sealed class AnimatorState
        {
            public Animator target;
            public float speed;
        }

        sealed class ParticleState
        {
            public ParticleSystem target;
            public bool wasPlaying;
        }

        static EchoHitStop instance;
        readonly List<AnimatorState> animators = new();
        readonly List<ParticleState> particles = new();
        bool isFrozen;
        float freezeUntil;
        float freezeCapUntil;

        /// <summary>暂停单个 Animator，持续 seconds 秒；与同一窗口内的其它请求共享 0.12 秒上限。</summary>
        public static void Freeze(Animator a, float seconds)
        {
            if (!a || !ValidDuration(seconds)) return;
            EnsureInstance().FreezeAnimator(a, seconds);
        }

        /// <summary>暂停一组 Animator。</summary>
        public static void FreezeAll(IEnumerable<Animator> targets, float seconds)
        {
            FreezeAll(targets, null, seconds);
        }

        /// <summary>暂停一组 Animator 和可选粒子系统；原本未播放的粒子不会被启动。</summary>
        public static void FreezeAll(IEnumerable<Animator> targets, IEnumerable<ParticleSystem> particleTargets, float seconds)
        {
            if (!ValidDuration(seconds)) return;
            if (targets != null)
                foreach (var animator in targets)
                    if (animator) EnsureInstance().FreezeAnimator(animator, seconds);

            if (particleTargets != null)
                foreach (var particle in particleTargets)
                    if (particle) EnsureInstance().FreezeParticle(particle, seconds);
        }

        void Update()
        {
            if (isFrozen && Time.unscaledTime >= freezeUntil) RestoreAll();
        }

        void FreezeAnimator(Animator target, float seconds)
        {
            BeginOrExtend(seconds);
            for (int i = 0; i < animators.Count; i++)
            {
                if (animators[i].target != target) continue;
                target.speed = 0f;
                return;
            }

            animators.Add(new AnimatorState { target = target, speed = target.speed });
            target.speed = 0f;
        }

        void FreezeParticle(ParticleSystem target, float seconds)
        {
            BeginOrExtend(seconds);
            for (int i = 0; i < particles.Count; i++)
            {
                if (particles[i].target != target) continue;
                return;
            }

            bool wasPlaying = target.isPlaying;
            particles.Add(new ParticleState { target = target, wasPlaying = wasPlaying });
            if (wasPlaying) target.Pause(false);
        }

        void BeginOrExtend(float seconds)
        {
            float now = Time.unscaledTime;
            if (!isFrozen || now >= freezeUntil)
            {
                if (isFrozen) RestoreAll();
                isFrozen = true;
                freezeCapUntil = now + MaxStackedSeconds;
                freezeUntil = now;
            }

            freezeUntil = Mathf.Min(freezeCapUntil, Mathf.Max(freezeUntil, now + seconds));
        }

        void RestoreAll()
        {
            for (int i = 0; i < animators.Count; i++)
            {
                var state = animators[i];
                if (state.target) state.target.speed = state.speed;
            }
            for (int i = 0; i < particles.Count; i++)
            {
                var state = particles[i];
                if (state.target && state.wasPlaying) state.target.Play(false);
            }

            animators.Clear();
            particles.Clear();
            isFrozen = false;
        }

        static bool ValidDuration(float seconds) => seconds > 0f && !float.IsNaN(seconds);

        static EchoHitStop EnsureInstance()
        {
            if (instance) return instance;
            instance = FindFirstObjectByType<EchoHitStop>();
            if (instance) return instance;

            var go = new GameObject("EchoHitStop");
            instance = go.AddComponent<EchoHitStop>();
            DontDestroyOnLoad(go);
            return instance;
        }

        void OnDestroy()
        {
            RestoreAll();
            if (instance == this) instance = null;
        }
    }
}
