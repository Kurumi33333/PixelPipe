using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    public partial class EchoShots
    {
        IEnumerator SceneLife(EchoPlayer player, EchoCamera cam, float timeout = 4f)
        {
            Transform target = cam ? cam.target : null;
            Camera initialCamera = Camera.main;
            bool setup = player && cam && target && initialCamera;
            bool allPass = setup;
            int baselineObjects = 0;
            int maxGrowth = 0;
            int scenePasses = 0;
            Vector3 baseCamera = Vector3.zero;
            Vector3 baseExpected = Vector3.zero;
            float baseCur = 0;
            if (setup)
            {
                yield return new WaitForSecondsRealtime(2f);
                baseCur = cam.Cur;
                baseExpected = target.position + cam.offset * baseCur;
                baseCamera = cam.transform.position;
                baselineObjects = FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length;
            }

            LogItem("setup", setup, $"valid={setup}");
            for (int cycle = 1; cycle <= 3; cycle++)
            {
                bool sceneOk = false;
                if (setup)
                {
                    Vector3 impact = player.transform.position + Vector3.up;
                    EchoImpulse.Shake(impact, 0.3f);
                    EchoFeel.Resonance(impact, Vector3.right, null);
                    EchoLightFlash.ResonanceCharge(impact);
                    const string sceneName = "EchoSceneLifeTemp";
                    Scene temp = SceneManager.CreateScene(sceneName + cycle);
                    bool created = temp.IsValid() && temp.isLoaded;
                    bool unloaded = false, reloaded = false;
                    if (created)
                    {
                        AsyncOperation op = SceneManager.UnloadSceneAsync(temp);
                        if (op != null) { yield return op; unloaded = op.isDone; }
                    }
                    if (unloaded)
                    {
                        Scene second = SceneManager.CreateScene(sceneName + cycle);
                        reloaded = second.IsValid() && second.isLoaded;
                        if (reloaded)
                        {
                            AsyncOperation op = SceneManager.UnloadSceneAsync(second);
                            if (op != null) yield return op;
                        }
                    }
                    sceneOk = created && unloaded && reloaded;
                    if (sceneOk) scenePasses++;
                    yield return new WaitForSecondsRealtime(3f);
                }

                Vector3 impulse = setup ? EchoImpulse.Offset(target.position) : Vector3.zero;
                float cur = setup ? cam.Cur : 0;
                Vector3 expected = setup ? target.position + cam.offset * cur : Vector3.zero;
                float distance = setup ? Vector3.Distance(cam.transform.position, expected) : float.PositiveInfinity;
                bool cameraOk = setup && Camera.main == initialCamera && distance <= 0.05f;
                bool impulseOk = setup && impulse.magnitude <= 0.02f;
                bool zoomOk = setup && Mathf.Abs(cur - 1f) <= 0.01f;
                int flashPoolLights = EchoPerfProbe.ActiveLightCount();
                int baseSceneLights = CountBaseSceneLights();
                bool lightsOk = flashPoolLights == 0;
                bool vfxBusy = EchoVfxPool.AnyBusy();
                bool vfxOk = !vfxBusy;
                int ambience = FindObjectsByType<EchoAmbience>(FindObjectsSortMode.None).Length;
                bool ambienceOk = ambience == 1 && EchoAmbience.Instance;
                int objects = FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length;
                int growth = objects - baselineObjects;
                maxGrowth = Mathf.Max(maxGrowth, growth);
                bool growthOk = growth <= 16;

                LogItem($"cycle{cycle}.emptySceneUnloadReload", sceneOk, $"success={sceneOk}");
                LogItem($"cycle{cycle}.cameraReturned", cameraOk, $"distance={F(distance)}m tolerance=0.05m camera={V(cam ? cam.transform.position : Vector3.zero)} expected={V(expected)} baselineCamera={V(baseCamera)} baselineExpected={V(baseExpected)} baselineCur={F(baseCur)} cur={F(cur)}");
                LogItem($"cycle{cycle}.impulseOffsetZero", impulseOk, $"offset={V(impulse)} magnitude={F(impulse.magnitude)}m tolerance=0.02m");
                LogItem($"cycle{cycle}.cameraCurOne", zoomOk, $"cur={F(cur)} tolerance=0.01");
                LogItem($"cycle{cycle}.baseSceneLights", true, $"activeEnabled={baseSceneLights}");
                LogItem($"cycle{cycle}.flashPoolLightsZero", lightsOk, $"active={flashPoolLights}");
                LogItem($"cycle{cycle}.vfxIdle", vfxOk, $"anyBusy={vfxBusy}");
                LogItem($"cycle{cycle}.singleEchoAmbience", ambienceOk, $"count={ambience} instance={(bool)EchoAmbience.Instance}");
                LogItem($"cycle{cycle}.objectCountGrowth", growthOk, $"baseline={baselineObjects} current={objects} growth={growth} limit=16");
                allPass &= sceneOk && cameraOk && impulseOk && zoomOk && lightsOk && vfxOk && ambienceOk && growthOk;
            }
            Debug.Log($"[SCENELIFE] SUMMARY={(allPass ? "PASS" : "FAIL")} cycles={scenePasses}/3 maxObjectGrowth={maxGrowth}");
        }

        static int CountBaseSceneLights()
        {
            int count = 0;
            foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (!light.isActiveAndEnabled) continue;
                Transform current = light.transform;
                bool inFlashPool = false;
                while (current)
                {
                    if (current.name == "EchoLightFlash Pool") { inFlashPool = true; break; }
                    current = current.parent;
                }
                if (!inFlashPool) count++;
            }
            return count;
        }

        static void LogItem(string item, bool pass, string value) => Debug.Log($"[SCENELIFE] item={item} status={(pass ? "PASS" : "FAIL")} value={value}");
        static string F(float value) => value.ToString("F4", CultureInfo.InvariantCulture);
        static string V(Vector3 value) => $"({F(value.x)},{F(value.y)},{F(value.z)})";
    }
}
