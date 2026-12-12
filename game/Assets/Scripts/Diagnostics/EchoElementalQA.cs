using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    public partial class EchoShots
    {
        public IEnumerator ElemQA(EchoPlayer player, EchoCamera cam, string dir)
        {
            var run = CaptureElemQA(player, cam, dir);
            while (true)
            {
                object current;
                bool moved;
                try { moved = run.MoveNext(); current = moved ? run.Current : null; }
                catch (Exception ex)
                {
                    Debug.LogError($"[ELEMQA] exception: {ex}");
                    yield break;
                }
                if (!moved) yield break;
                yield return current;
            }
        }

        IEnumerator CaptureElemQA(EchoPlayer player, EchoCamera cam, string dir)
        {
            bool oldLight = EchoLightFlash.Enabled;
            int oldCaptureFramerate = Time.captureFramerate;
            int oldVsync = QualitySettings.vSyncCount;
            int oldTargetFps = Application.targetFrameRate;
            try
            {
                Directory.CreateDirectory(dir);
                Application.runInBackground = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                Time.captureFramerate = 60;

                var stump = FindStump();
                if (!player || !cam || !stump)
                {
                    Debug.LogError($"[ELEMQA] missing dependency player={(bool)player} camera={(bool)cam} stump={(bool)stump}");
                    yield break;
                }

                var spot = stump.transform.position + new Vector3(-4.2f, 0, 0.4f);
                spot.y = EchoTerrain.Height(spot.x, spot.z);
                player.transform.position = spot;
                cam.follow = 100;
                yield return new WaitForSeconds(1f);

                foreach (var element in new[] { "fire", "bolt", "ice" })
                {
                    foreach (bool lightOn in new[] { true, false })
                    {
                        EchoLightFlash.Enabled = lightOn;
                        yield return new WaitForSeconds(0.5f);
                        var at = stump.transform.position + Vector3.up * 1.1f;
                        var direction = (stump.transform.position - player.transform.position).normalized;
                        TriggerElemQA(element, at, direction, stump.transform);
                        if (!lightOn) DisablePoolLights();

                        int written = 0;
                        int lastFrame = element == "bolt" ? 6 : 45;
                        int interval = element == "bolt" ? 1 : 5;
                        for (int frame = 0; frame <= lastFrame; frame++)
                        {
                            if (frame > 0) yield return new WaitForEndOfFrame();
                            if (frame % interval != 0) continue;
                            string path = Path.Combine(dir, $"{element}_{(lightOn ? "on" : "off")}_{written:00}.png");
                            ScreenCapture.CaptureScreenshot(path);
                            written++;
                        }
                        Debug.Log($"[ELEMQA] element={element} light={(lightOn ? "on" : "off")} files={written}");
                        yield return new WaitForSeconds(0.8f);
                    }
                }
            }
            finally
            {
                EchoLightFlash.Enabled = oldLight;
                Time.captureFramerate = oldCaptureFramerate;
                QualitySettings.vSyncCount = oldVsync;
                Application.targetFrameRate = oldTargetFps;
            }
        }

        static void DisablePoolLights()
        {
            foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (light && light.gameObject.name.StartsWith("Flash ", StringComparison.Ordinal))
                {
                    light.intensity = 0f;
                    light.gameObject.SetActive(false);
                }
        }

        static void TriggerElemQA(string element, Vector3 at, Vector3 direction, Transform target)
        {
            switch (element)
            {
                case "fire": EchoFeel.Fire(at, direction, target); break;
                case "bolt": EchoFeel.Bolt(at, direction, target); break;
                case "ice": EchoFeel.Ice(at, direction, target); EchoLightFlash.Ice(at); break;
            }
        }
    }
}
