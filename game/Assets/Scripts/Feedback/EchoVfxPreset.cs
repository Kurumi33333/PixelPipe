using UnityEngine;

namespace EchoDemo
{
    /// <summary>
    /// Reusable, visual-editor-friendly 3D HD-2D VFX preset. One VFX Graph / Mesh prefab can spawn unlimited
    /// elemental variants (Fire, Ice, Lightning, Holy, Shadow) via Inspector parameters without writing code.
    /// </summary>
    [CreateAssetMenu(menuName = "Echo/3D VFX Preset", fileName = "VfxPreset")]
    public sealed class EchoVfxPreset : ScriptableObject
    {
        [Header("3D 特效预制体（包含 VFX Graph / 3D Mesh / 点光源）")]
        public GameObject prefab;
        [Min(1)] public int prewarmCount = 4;

        [Header("颜色与规格自定义（不改图即可一键换元素）")]
        public bool overrideColors = true;
        [ColorUsage(true, true)] public Color primaryColor = new Color(2.2f, 1.35f, 0.38f, 1f);
        [ColorUsage(true, true)] public Color secondaryColor = new Color(1.4f, 0.55f, 0.15f, 1f);
        [Range(0.2f, 8f)] public float hdrIntensity = 1.6f;
        [Min(0.05f)] public float scale = 1f;
        [Min(0.1f)] public float speed = 1f;

        [Header("HD-2D 实时点光源联动")]
        public bool overrideLight = true;
        [Min(0f)] public float lightIntensity = 16f;
        [Min(0.5f)] public float lightRange = 7.5f;
        [Min(0.05f)] public float lightDuration = 0.42f;

        [Header("Octopath 打击感协同（顿帧 / 震屏 / 音频 / 可选像素火花点缀）")]
        [Min(0f)] public float hitStopSeconds = 0.05f;
        [Min(0f)] public float cameraImpulse = 0.28f;
        [Min(0f)] public float cameraZoomPunch = 0.04f;
        public string audioId;
        public string pixelAccentFx;
        [Min(0.2f)] public float pixelAccentHeight = 1.6f;

        public EchoVfxOverrides ToOverrides()
        {
            return new EchoVfxOverrides
            {
                overrideColors = overrideColors,
                primaryColor = primaryColor,
                secondaryColor = secondaryColor,
                hdrIntensity = hdrIntensity,
                scale = scale,
                speed = speed,
                overrideLight = overrideLight,
                lightIntensity = lightIntensity,
                lightRange = lightRange,
                lightDuration = lightDuration,
            };
        }

        /// <summary>Triggers the full 3D HD-2D package (VFX Graph + 3D Mesh + Point Light + Hit-Stop + Camera Shake + optional pixel accent).</summary>
        public static void Trigger(EchoVfxPreset preset, Vector3 pos, Quaternion rot)
        {
            if (!preset || !preset.prefab) return;
            EchoVfxPool.EnsurePrewarmed(preset.prefab, Mathf.Max(1, preset.prewarmCount));
            EchoVfxPool.Play(preset.prefab, pos, rot, preset.ToOverrides());

            if (preset.hitStopSeconds > 0f) EchoCombatTime.Stop(preset.hitStopSeconds);
            if (preset.cameraZoomPunch > 0f) EchoWorldState.RequestCameraPunch(preset.cameraZoomPunch, 0.02f);
            if (preset.cameraImpulse > 0f) EchoImpulse.Shake(pos, preset.cameraImpulse);
            if (!string.IsNullOrEmpty(preset.audioId)) EchoSfx.Play(preset.audioId, 0.85f, 1f);
            if (!string.IsNullOrEmpty(preset.pixelAccentFx)) EchoPixelFx.Play(preset.pixelAccentFx, pos, preset.pixelAccentHeight);
        }
    }
}
