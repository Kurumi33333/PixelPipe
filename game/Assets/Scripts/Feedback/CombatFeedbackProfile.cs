using UnityEngine;

namespace EchoDemo
{
    /// <summary>命中反馈配置：由技能或目标选择一份配置，再交给 EchoFeedbackHub 统一播放。
    /// 优先播放工作台序列帧，也支持已有的 prefab 与粒子配置。</summary>
    [CreateAssetMenu(menuName = "Echo/Feedback Profile", fileName = "FeedbackProfile")]
    public sealed class CombatFeedbackProfile : ScriptableObject
    {
        [System.Serializable]
        public sealed class BurstSpec
        {
            public bool enabled = true;
            public Color color = new Color(1f, 0.9f, 0.62f, 0.95f);
            [Min(0)] public int count = 15;
            [Min(0f)] public float speed = 3.1f;
            [Min(0f)] public float size = 0.19f;
            [Min(0f)] public float life = 0.38f;
            public float gravity = 0.12f;
            [Min(0f)] public float spreadUp = 0.7f;
        }

        [Header("3D HD-2D 特效预设（可选，支持 VFX Graph + 3D Mesh + 动态光）")]
        public EchoVfxPreset vfxPreset;
        public bool keepPixelAccentWith3D;

        [Header("特效与闪白")]
        public GameObject vfxPrefab;
        public string pixelFx;
        [Min(0.01f)] public float pixelFxHeight = 2f;
        public bool pixelFxDirectional;
        public BurstSpec burst = new BurstSpec();
        public Color flashColor = Color.white;
        [Min(0f)] public float flashSeconds = 0.08f;
        [Min(0f)] public float hitStopSeconds = 0.06f;

        [Header("镜头与受击")]
        [Tooltip("传给 EchoCamera.Punch 的 shakeAmount。")]
        [Min(0f)] public float shake = 0.04f;
        [Min(0f)] public float knockback = 0.12f;
        [Tooltip("动态光：0 无，1 火（暖橙），2 雷（冷白蓝）。")]
        public int lightKind;

        [Tooltip("Cinemachine 冲量力度；0.12 蹭伤，0.3 普通命中，0.38 暴击。")]
        [Min(0f)] public float impulse = 0.3f;

        [Tooltip("传给 EchoCamera.Punch 的 zoomIn。")]
        [Min(0f)] public float cameraZoomPunch = 0.05f;

        [Header("音效与优先级")]
        public string audioId;
        [Min(0)] public int priority;
    }
}
