using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Sole depth-of-field authority (URP <see cref="DepthOfFieldMode.Bokeh"/>, TiltShift disabled) across both Edit Mode and Play Mode:
    /// - Exploration (22° diorama pitch, dist=29.5m): Focal = 215mm, f/2.6 keeps the hero plane crisp while foreground roofs and distant hills melt into bokeh.
    /// - BattleStage: focuses on <see cref="EchoTerrain.BattleStageCenter"/> at 135mm, f/8.0 so all party & foe entities stay sharp while distant scenery blurs.</summary>
    [ExecuteAlways]
    public sealed class EchoDof : MonoBehaviour
    {
        public static EchoDof Instance { get; private set; }
        public static float Focal = 215f, Aperture = 2.6f;
        public static float BattleFocal = 135f, BattleAperture = 8.0f;
        public static bool On = true;
        public static Transform Focus;

        public EchoRenderConfig config;

        GameObject volumeHolder;
        Volume vol;
        VolumeProfile runtimeProfile;
        DepthOfField dof;
        Transform player;
        float currentAperture = Aperture;

        public static void Boot()
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nodof") >= 0) return;
            if (Instance) return;
            var existing = FindFirstObjectByType<EchoDof>();
            if (existing)
            {
                Instance = existing;
                return;
            }
            var go = new GameObject("EchoDof");
            if (Application.isPlaying) DontDestroyOnLoad(go);
            Instance = go.AddComponent<EchoDof>();
        }

        void Awake()
        {
            if (Application.isPlaying && Instance && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            EnsureVolume();
        }

        void OnEnable()
        {
            if (!Instance) Instance = this;
            EnsureVolume();
            UpdateFocusImmediate();
        }

        void EnsureVolume()
        {
            if (!this || !gameObject) return;
            var cfg = EchoRenderConfig.Resolve(config);
            if (!vol)
            {
                volumeHolder = EchoWorldState.CreateTransientGameObject("[EchoDof_Volume]", HideFlags.HideAndDontSave);
                if (Application.isPlaying) DontDestroyOnLoad(volumeHolder);
                vol = volumeHolder.AddComponent<Volume>();
            }
            vol.isGlobal = true;
            vol.priority = 50f;
            vol.enabled = true;

            if (!runtimeProfile)
            {
                runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                runtimeProfile.name = "EchoDof (Runtime)";
                runtimeProfile.hideFlags = HideFlags.HideAndDontSave;
                dof = null;
            }
            if (!dof && !runtimeProfile.TryGet(out dof))
            {
                dof = runtimeProfile.Add<DepthOfField>(true);
            }
            if (dof)
            {
                dof.mode.Override(DepthOfFieldMode.Bokeh);
                dof.bladeCount.Override(cfg.dofBladeCount);
                dof.bladeCurvature.Override(cfg.dofBladeCurvature);
                dof.bladeRotation.Override(0f);
                if (dof.focusDistance.value <= 0.01f) dof.focusDistance.Override(28f);
                if (dof.focalLength.value <= 0.01f) dof.focalLength.Override(cfg.dofFocalLength);
                if (dof.aperture.value <= 0.01f) dof.aperture.Override(cfg.dofAperture);
                currentAperture = cfg.dofAperture;
            }
            if (vol.sharedProfile != runtimeProfile)
                vol.sharedProfile = runtimeProfile;
        }

        void OnDisable()
        {
            if (!Application.isPlaying) CleanupVolume();
        }

        void OnDestroy()
        {
            CleanupVolume();
            if (Instance == this) Instance = null;
        }

        void CleanupVolume()
        {
            if (vol)
            {
                vol.enabled = false;
                vol.sharedProfile = null;
            }
            if (volumeHolder)
            {
                EchoWorldState.SafeDestroy(volumeHolder);
                volumeHolder = null;
                vol = null;
            }
            if (runtimeProfile)
            {
                dof = null;
                EchoWorldState.SafeDestroy(runtimeProfile);
                runtimeProfile = null;
            }
            else
            {
                dof = null;
            }
        }

        void LateUpdate()
        {
            if (Application.isPlaying && Input.GetKeyDown(KeyCode.F6)) On = !On;
            UpdateFocusImmediate();
        }

        public void UpdateFocusImmediate()
        {
            EnsureVolume();
            if (!dof) return;
            var cam = Camera.main;
            if (!cam) return;

            var cfg = EchoRenderConfig.Resolve(config);
            Focal = cfg.dofFocalLength;
            Aperture = cfg.dofAperture;
            BattleFocal = cfg.battleDofFocalLength;
            BattleAperture = cfg.battleDofAperture;

            bool inBattle = Application.isPlaying && EchoWorldState.InBattle;
            float focusDist;
            float targetFocal;
            float targetAperture;

            if (inBattle)
            {
                Vector3 stageCenter = EchoTerrain.BattleStageCenter;
                Vector3 fp = stageCenter;
                if (Focus && (Focus.position - stageCenter).sqrMagnitude < 2500f)
                    fp = Vector3.Lerp(stageCenter, Focus.position, 0.35f);

                float rawDist = Vector3.Dot(fp + Vector3.up * 0.8f - cam.transform.position, cam.transform.forward);
                focusDist = Mathf.Clamp(rawDist, 6f, 40f);
                targetFocal = BattleFocal;
                targetAperture = BattleAperture;
            }
            else
            {
                if (!player) player = EchoWorldState.ResolveHero();
                Vector3 fp = Focus ? Focus.position : (player ? player.position : cam.transform.position + cam.transform.forward * 20f);
                Vector3 camFwdFlat = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (camFwdFlat.sqrMagnitude > 1e-4f) camFwdFlat.Normalize();
                focusDist = Mathf.Max(0.5f, Vector3.Dot(fp + Vector3.up * 0.85f + camFwdFlat * 0.90f - cam.transform.position, cam.transform.forward));
                targetFocal = Focal;
                targetAperture = Aperture;
            }

            dof.focusDistance.value = focusDist;
            dof.focalLength.value = targetFocal;
            currentAperture = Application.isPlaying
                ? Mathf.MoveTowards(currentAperture, targetAperture, Time.unscaledDeltaTime * 8f)
                : targetAperture;
            dof.aperture.value = currentAperture;
            dof.active = On && (inBattle || !EchoCamera.RoomActive);
        }
    }
}
