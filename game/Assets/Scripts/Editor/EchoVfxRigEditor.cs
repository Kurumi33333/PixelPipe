using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace EchoDemo.Editor
{
    /// <summary>Custom Inspector for <see cref="EchoVfxRig"/> providing live preview playback, elemental palette buttons, and graph shortcuts.</summary>
    [CustomEditor(typeof(EchoVfxRig))]
    public sealed class EchoVfxRigEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var rig = (EchoVfxRig)target;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("HD-2D 3D 特效实时预览与快速换色", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("▶ 预览播放", GUILayout.Height(26f)))
            {
                rig.Play();
                SceneView.RepaintAll();
            }
            if (GUILayout.Button("■ 停止", GUILayout.Height(26f), GUILayout.Width(64f)))
            {
                rig.StopAll();
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("圣金")) ApplyPalette(rig, new Color(2.4f, 1.85f, 0.55f, 1f), new Color(1.6f, 0.85f, 0.18f, 1f), 1.6f);
            if (GUILayout.Button("烈火")) ApplyPalette(rig, new Color(2.8f, 0.95f, 0.2f, 1f), new Color(1.8f, 0.22f, 0.05f, 1f), 1.8f);
            if (GUILayout.Button("寒冰")) ApplyPalette(rig, new Color(0.55f, 2.2f, 2.8f, 1f), new Color(0.18f, 0.85f, 2.0f, 1f), 1.6f);
            if (GUILayout.Button("雷霆")) ApplyPalette(rig, new Color(1.6f, 2.1f, 3.0f, 1f), new Color(0.65f, 0.55f, 2.4f, 1f), 1.9f);
            if (GUILayout.Button("暗影")) ApplyPalette(rig, new Color(1.75f, 0.45f, 2.6f, 1f), new Color(0.55f, 0.1f, 1.2f, 1f), 1.7f);
            EditorGUILayout.EndHorizontal();

            var vfx = rig.GetComponentInChildren<VisualEffect>(true);
            if (vfx && vfx.visualEffectAsset)
            {
                EditorGUILayout.Space(4f);
                if (GUILayout.Button($"打开 VFX Graph 节点编辑器 ({vfx.visualEffectAsset.name})"))
                    AssetDatabase.OpenAsset(vfx.visualEffectAsset);
            }

            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(6f);

            base.OnInspectorGUI();
        }

        static void ApplyPalette(EchoVfxRig rig, Color primary, Color secondary, float intensity)
        {
            Undo.RecordObject(rig, "Apply HD-2D Element Palette");
            rig.primaryColor = primary;
            rig.secondaryColor = secondary;
            rig.hdrIntensity = intensity;
            EditorUtility.SetDirty(rig);
            rig.Play();
            SceneView.RepaintAll();
        }
    }
}
