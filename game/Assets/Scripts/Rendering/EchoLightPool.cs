using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Warm overhead spotlight pool that frames the active subject in a broad OT2 central light patch while Vignette darkens
    /// the perimeter. Follows <see cref="EchoPlayer"/> during exploration and centers over <see cref="EchoTerrain.BattleStageCenter"/>
    /// during <see cref="EchoBattle.Active"/>. Broad 92° cone from 18m height yields a seamless ~18m warm pool with zero harsh ring.</summary>
    public class EchoLightPool : MonoBehaviour
    {
        public Transform target;
        public float height = 18f;

        public static readonly Color PoolColor = new Color(1f, 0.90f, 0.74f);
        public const float DefaultHeight = 16.5f;
        public const float DefaultRange = 42f;
        public const float DefaultSpotAngle = 76f;
        public const float DefaultInnerSpotAngle = 28f;
        public const float DefaultIntensity = 34f;

        Light spotLight;

        public static void EnsureRuntimePool()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsurePoolInActiveScene();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsurePoolInActiveScene();

        public static EchoLightPool EnsurePoolInActiveScene()
        {
            var activeName = SceneManager.GetActiveScene().name;
            if (activeName == "FxLab" || activeName == "Boot") return null;

            var existing = FindObjectsByType<EchoLightPool>(FindObjectsSortMode.None);
            if (existing != null && existing.Length > 0)
            {
                EchoLightPool primary = existing[0];
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] && existing[i].name == "LightPool") { primary = existing[i]; break; }
                }
                primary.ConfigureLight();
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] && existing[i] != primary)
                    {
                        var extraLight = existing[i].GetComponent<Light>();
                        if (extraLight) extraLight.enabled = false;
                        existing[i].enabled = false;
                    }
                }
                return primary;
            }

            var go = new GameObject("LightPool");
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            var pool = go.AddComponent<EchoLightPool>();
            pool.ConfigureLight();
            return pool;
        }

        void Awake()
        {
            ConfigureLight();
        }

        public void ConfigureLight()
        {
            height = DefaultHeight;
            if (!spotLight) spotLight = GetComponent<Light>();
            if (!spotLight) spotLight = gameObject.AddComponent<Light>();
            spotLight.type = LightType.Spot;
            spotLight.color = PoolColor;
            spotLight.range = DefaultRange;
            spotLight.spotAngle = DefaultSpotAngle;
            spotLight.innerSpotAngle = DefaultInnerSpotAngle;
            spotLight.intensity = DefaultIntensity;
            spotLight.shadows = LightShadows.None;
            spotLight.enabled = true;
            transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        }

        /// <summary>Retained for API compatibility; ensures calibrated OT2 cone and URP intensity without runaway compounding.</summary>
        public void Tighten()
        {
            ConfigureLight();
        }

        void LateUpdate()
        {
            if (!spotLight) spotLight = GetComponent<Light>();

            if (EchoWorldState.InBattle)
            {
                if (spotLight && !spotLight.enabled) spotLight.enabled = true;
                Vector3 center = EchoTerrain.BattleStageCenter;
                transform.SetPositionAndRotation(center + Vector3.up * height, Quaternion.Euler(90f, 0f, 0f));
                return;
            }

            if (spotLight)
            {
                spotLight.enabled = !EchoCamera.RoomActive;
                spotLight.intensity = DefaultIntensity * Mathf.Lerp(1f, 0.18f, EchoTimeOfDay.CurrentBlend);
            }

            if (!target)
            {
                target = EchoWorldState.ResolveHero();
            }

            if (target)
            {
                transform.SetPositionAndRotation(target.position + Vector3.up * height, Quaternion.Euler(90f, 0f, 0f));
            }
            else if (Camera.main)
            {
                Vector3 focusGuess = Camera.main.transform.position + Camera.main.transform.forward * 16f;
                transform.SetPositionAndRotation(focusGuess + Vector3.up * height, Quaternion.Euler(90f, 0f, 0f));
            }
        }
    }
}
