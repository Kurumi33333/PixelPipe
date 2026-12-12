using UnityEngine;

namespace EchoDemo
{
    /// <summary>命中反馈预设（handbook §226/§230）：0 蹭伤、1 普通、2 暴击·反应，外加火焰/冰/雷三个属性预设。
    /// 真正的播放交给 <see cref="EchoFeedbackHub"/>；这里只负责挑预设并预载工作台像素序列帧。</summary>
    public static class EchoFeel
    {
        static CombatFeedbackProfile[] presets;
        static CombatFeedbackProfile fire, ice, bolt;

        /// <summary>Build every preset, the workbench sprites, materials and the flash-light pool once at scene start,
        /// so the first fire/hit in play does not stall on creating them (measured: 26 ms and 34 ms first-use frames).</summary>
        public static void Warm()
        {
            for (int i = 0; i < 3; i++) Profile(i);
            FireProfile(); IceProfile(); BoltProfile(); ResonanceProfile();
            if (EchoFx.Disc && EchoFx.Ring && EchoFx.Glow && EchoFx.SpriteMat()) { }
            EchoLightFlash.Play(new Vector3(0, -500f, 0), Color.black, 0f, 0.1f, 0.05f);
        }

        /// <summary>0 = chip, 1 = normal hit, 2 = crit / reaction. §524: every tier lands harder than before: a real pause of the whole
        /// game on contact (EchoCombatTime), a longer white flash, about twice the knockback and a stronger camera impulse, each with its own sound.</summary>
        public static CombatFeedbackProfile Profile(int tier)
        {
            if (presets == null)
            {
                presets = new CombatFeedbackProfile[3];
                presets[0] = Make("Chip", new Color(1f, 0.96f, 0.85f, 0.9f), 7, 2.0f, 0.13f, 0.26f, 0.15f, 0.5f,
                                  flash: 0.06f, stop: 0.02f, shake: 0f, zoom: 0.022f, knock: 0.10f, audio: "chip", priority: 0, impulse: 0.18f, vfx: "hit-spark");
                presets[1] = Make("Hit", new Color(1f, 0.9f, 0.62f, 0.95f), 15, 3.1f, 0.19f, 0.38f, 0.12f, 0.7f,
                                  flash: 0.10f, stop: 0.06f, shake: 0f, zoom: 0.045f, knock: 0.22f, audio: "hit", priority: 1, impulse: 0.42f, vfx: "hit-spark");
                presets[2] = Make("Crit", new Color(1f, 0.82f, 0.42f, 1f), 26, 4.0f, 0.24f, 0.5f, 0.10f, 0.9f,
                                  flash: 0.14f, stop: 0.12f, shake: 0f, zoom: 0.075f, knock: 0.36f, audio: "crit", priority: 2, impulse: 0.62f, vfx: "crit-hit");
            }
            return presets[Mathf.Clamp(tier, 0, 2)];
        }

        /// <summary>Play the preset for this tier. `visual` is the target's sprite child: flash and knockback only touch it.</summary>
        public static void Hit(Vector3 at, int tier, Vector3 dir, Transform visual = null)
            => EchoFeedbackHub.Play(Profile(tier), at, dir, visual);

        /// <summary>火焰命中：只加真实火焰特效，镜头/闪白交给同一次 Hit 的档位，避免双重反馈。</summary>
        public static void Fire(Vector3 at, Vector3 dir, Transform visual = null) => EchoFeedbackHub.Play(FireProfile(), at, dir, visual);
        public static void Ice(Vector3 at, Vector3 dir, Transform visual = null) => EchoFeedbackHub.Play(IceProfile(), at, dir, visual);
        public static void Bolt(Vector3 at, Vector3 dir, Transform visual = null) => EchoFeedbackHub.Play(BoltProfile(), at, dir, visual);

        /// <summary>共鸣（湿 + 雷）：比暴击更强的一档，但仍然是单次事件——靠 Cinemachine 自己的信号上限防止无限叠加。</summary>
        public static void Resonance(Vector3 at, Vector3 dir, Transform visual = null) => EchoFeedbackHub.Play(ResonanceProfile(), at, dir, visual);

        static CombatFeedbackProfile resonance;
        static CombatFeedbackProfile ResonanceProfile()
        {
            if (resonance == null)
                resonance = Make("Resonance", new Color(0.72f, 0.9f, 1f, 1f), 22, 3.6f, 0.22f, 0.45f, 0f, 0.8f,
                                 flash: 0.11f, stop: 0.08f, shake: 0f, zoom: 0.060f, knock: 0.12f, audio: "chime", priority: 3, impulse: 0.40f, vfx: "lightning-impact");
            resonance.lightKind = 2;
            return resonance;
        }

        static CombatFeedbackProfile FireProfile()
        {
            if (fire == null)
                fire = Make("Fire", new Color(1f, 0.55f, 0.2f, 0.95f), 18, 3.4f, 0.22f, 0.45f, -0.05f, 0.8f,
                            flash: 0f, stop: 0f, shake: 0f, zoom: 0f, knock: 0.04f, audio: "", priority: 1, impulse: 0.10f, vfx: "fire-impact");
            fire.lightKind = 1;
            return fire;
        }

        static CombatFeedbackProfile IceProfile()
        {
            if (ice == null)
                ice = Make("Ice", new Color(0.7f, 0.9f, 1f, 0.95f), 16, 3.0f, 0.2f, 0.4f, 0.05f, 0.7f,
                           flash: 0f, stop: 0f, shake: 0f, zoom: 0f, knock: 0.04f, audio: "ice", priority: 1, impulse: 0.08f, vfx: "ice-impact");
            return ice;
        }

        static CombatFeedbackProfile BoltProfile()
        {
            if (bolt == null)
                bolt = Make("Bolt", new Color(0.8f, 0.9f, 1f, 0.95f), 14, 3.2f, 0.18f, 0.35f, 0.05f, 0.7f,
                            flash: 0f, stop: 0f, shake: 0f, zoom: 0f, knock: 0.04f, audio: "zap", priority: 1, impulse: 0.08f, vfx: "lightning-impact");
            bolt.lightKind = 2;
            return bolt;
        }

        static CombatFeedbackProfile Make(string name, Color burstColor, int count, float speed, float size, float life, float gravity, float spreadUp,
                                          float flash, float stop, float shake, float zoom, float knock, string audio, int priority, float impulse, string vfx)
        {
            var p = ScriptableObject.CreateInstance<CombatFeedbackProfile>();
            p.name = name;
            p.burst.color = burstColor; p.burst.count = count; p.burst.speed = speed; p.burst.size = size; p.burst.life = life; p.burst.gravity = gravity; p.burst.spreadUp = spreadUp;
            p.flashColor = Color.white; p.flashSeconds = flash; p.hitStopSeconds = stop;
            p.shake = shake; p.cameraZoomPunch = zoom; p.knockback = knock; p.audioId = audio; p.priority = priority; p.impulse = impulse;
            p.pixelFx = vfx;
            p.pixelFxHeight = vfx == "fire-impact" ? 3f : vfx == "crit-hit" ? 3.2f : 2f;
            p.pixelFxDirectional = vfx != "fire-impact";
            EchoPixelFx.Preload(vfx);
            return p;
        }
    }
}
