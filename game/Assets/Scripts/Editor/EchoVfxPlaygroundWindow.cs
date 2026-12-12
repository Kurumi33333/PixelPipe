using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>
    /// Interactive 3D Battle VFX Studio window: click to preview 3D Octopath-style Slash/Cast/Break effects,
    /// customize HDR colors live, inspect EchoVfxPool counts, or jump straight into VFX/Shader Graph node editors.
    /// </summary>
    public sealed class EchoVfxPlaygroundWindow : EditorWindow
    {
        const string PreviewObjectName = "[EchoVfxStudio_Preview]";

        EchoVfxPreset[] presets = System.Array.Empty<EchoVfxPreset>();
        int selectedIndex;
        Color customPrimary = new Color(2.5f, 1.85f, 0.55f, 1f);
        Color customSecondary = new Color(1.5f, 0.78f, 0.16f, 1f);
        float customIntensity = 1.75f;
        float customScale = 1f;
        float customSpeed = 1f;
        bool useCustomColors;

        [MenuItem("Echo/Assets/VFX/3D Battle VFX Studio")]
        public static void Open()
        {
            var win = GetWindow<EchoVfxPlaygroundWindow>("3D VFX Studio");
            win.minSize = new Vector2(340f, 440f);
            win.RefreshPresets();
        }

        void OnEnable()
        {
            RefreshPresets();
        }

        void OnDisable()
        {
            var prev = GameObject.Find(PreviewObjectName);
            if (prev) DestroyImmediate(prev);
        }

        void RefreshPresets()
        {
            presets = Resources.LoadAll<EchoVfxPreset>("Vfx/Presets");
            if (selectedIndex >= presets.Length) selectedIndex = 0;
            if (presets.Length > 0 && presets[selectedIndex])
                CopyFromPreset(presets[selectedIndex]);
        }

        void CopyFromPreset(EchoVfxPreset p)
        {
            customPrimary = p.primaryColor;
            customSecondary = p.secondaryColor;
            customIntensity = p.hdrIntensity;
            customScale = p.scale;
            customSpeed = p.speed;
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("HD-2D 3D 战斗特效可视化工作台", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "所有示范 3D 特效均由 VFX Graph + URP Shader Graph + 3D Mesh + 动态点光源组成。\n" +
                "既可在 Play Mode 下池化触发，也可在 Scene Mode 直接生成临时预览调色。",
                MessageType.Info);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("刷新预设列表")) RefreshPresets();
            if (GUILayout.Button("重建全部 3D 特效底座"))
            {
                EchoVfxStudioBuilder.BuildAll();
                RefreshPresets();
            }
            EditorGUILayout.EndHorizontal();

            if (presets == null || presets.Length == 0)
            {
                EditorGUILayout.Space(8f);
                EditorGUILayout.HelpBox("未找到 Resources/Vfx/Presets 预设，请先点击“重建全部 3D 特效底座”。", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space(6f);
            string[] names = new string[presets.Length];
            for (int i = 0; i < presets.Length; i++) names[i] = presets[i] ? presets[i].name : "<null>";

            int nextIdx = EditorGUILayout.Popup("选择技能预设", selectedIndex, names);
            if (nextIdx != selectedIndex)
            {
                selectedIndex = nextIdx;
                if (presets[selectedIndex]) CopyFromPreset(presets[selectedIndex]);
            }

            var preset = presets[selectedIndex];
            if (!preset) return;

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("选中 Preset (Inspector 编辑)")) Selection.activeObject = preset;
            if (preset.prefab && GUILayout.Button("选中 3D Prefab")) Selection.activeObject = preset.prefab;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(8f);
            useCustomColors = EditorGUILayout.ToggleLeft("临时覆盖实时调参（不修改资产本身）", useCustomColors);
            using (new EditorGUI.DisabledScope(!useCustomColors))
            {
                customPrimary = EditorGUILayout.ColorField(new GUIContent("主发光色 (HDR)"), customPrimary, true, true, true);
                customSecondary = EditorGUILayout.ColorField(new GUIContent("次渐层色 (HDR)"), customSecondary, true, true, true);
                customIntensity = EditorGUILayout.Slider("HDR 泛光强度", customIntensity, 0.2f, 6f);
                customScale = EditorGUILayout.Slider("整体缩放", customScale, 0.25f, 3f);
                customSpeed = EditorGUILayout.Slider("播放倍速", customSpeed, 0.25f, 2.5f);
            }

            EditorGUILayout.Space(10f);
            if (GUILayout.Button("▶ 在当前镜头前方播放预览", GUILayout.Height(32f)))
                SpawnPreview(preset);

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("快捷打开可视化节点图（Shader Graph / VFX Graph）", EditorStyles.boldLabel);
            DrawOpenAssetButton("VFX: 斩击火花 (VFX_EchoHitSparks)", "Assets/Echo/Vfx/Graphs/VFX_EchoHitSparks.vfx");
            DrawOpenAssetButton("VFX: 蓄力法力柱 (VFX_EchoManaPillar)", "Assets/Echo/Vfx/Graphs/VFX_EchoManaPillar.vfx");
            DrawOpenAssetButton("VFX: 3D 护盾碎晶 (VFX_EchoShieldBreak)", "Assets/Echo/Vfx/Graphs/VFX_EchoShieldBreak.vfx");
            DrawOpenAssetButton("ShaderGraph: 3D 剑气弧 (SG_EchoEnergySlash)", "Assets/Echo/Vfx/Shaders/SG_EchoEnergySlash.shadergraph");
            DrawOpenAssetButton("ShaderGraph: 魔法光柱 (SG_EchoMagicPillar)", "Assets/Echo/Vfx/Shaders/SG_EchoMagicPillar.shadergraph");
            DrawOpenAssetButton("ShaderGraph: 空间折射波 (SG_EchoDistortionWave)", "Assets/Echo/Vfx/Shaders/SG_EchoDistortionWave.shadergraph");
        }

        void SpawnPreview(EchoVfxPreset preset)
        {
            Vector3 spawnPos = Vector3.zero;
            Quaternion rot = Quaternion.identity;
            var cam = SceneView.lastActiveSceneView ? SceneView.lastActiveSceneView.camera : Camera.main;
            if (cam)
            {
                spawnPos = cam.transform.position + cam.transform.forward * 5.2f;
                Vector3 fwd = Vector3.ProjectOnPlane(-cam.transform.forward, Vector3.up);
                if (fwd.sqrMagnitude > 0.001f) rot = Quaternion.LookRotation(fwd.normalized);
            }

            if (Application.isPlaying)
            {
                EchoVfxPool.EnsurePrewarmed(preset.prefab, 4);
                var overrides = preset.ToOverrides();
                if (useCustomColors)
                {
                    overrides.overrideColors = true;
                    overrides.primaryColor = customPrimary;
                    overrides.secondaryColor = customSecondary;
                    overrides.hdrIntensity = customIntensity;
                    overrides.scale = customScale;
                    overrides.speed = customSpeed;
                }
                EchoVfxPool.Play(preset.prefab, spawnPos, rot, overrides);
                return;
            }

            var prev = GameObject.Find(PreviewObjectName);
            if (prev) DestroyImmediate(prev);
            var go = Instantiate(preset.prefab, spawnPos, rot);
            go.name = PreviewObjectName;
            go.hideFlags = HideFlags.DontSave;
            var rig = go.GetComponent<EchoVfxRig>();
            if (rig)
            {
                var ov = preset.ToOverrides();
                if (useCustomColors)
                {
                    ov.overrideColors = true;
                    ov.primaryColor = customPrimary;
                    ov.secondaryColor = customSecondary;
                    ov.hdrIntensity = customIntensity;
                    ov.scale = customScale;
                    ov.speed = customSpeed;
                }
                rig.Play(ov);
            }
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        static void DrawOpenAssetButton(string label, string assetPath)
        {
            if (!GUILayout.Button(label)) return;
            var obj = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
            if (obj) AssetDatabase.OpenAsset(obj);
        }
    }
}
