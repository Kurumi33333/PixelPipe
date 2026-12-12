using System.Collections;
using System.IO;
using Unity.Cinemachine;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>M3 隔离场景验证（handbook §232）：Cinemachine Impulse → 暴击轻度 Zoom → 镜头恢复。
    /// 只在一个独立场景里跑，不碰正式战斗摄像机；`-shots <dir>` 时逐帧录制并打印基线/峰值/恢复后的位置与 FOV。</summary>
    public class CineLabRunner : MonoBehaviour
    {
        public CinemachineCamera vcam;
        public CinemachineImpulseSource impulse;
        public Transform target;

        IEnumerator Start()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-shots");
            string dir = i >= 0 && i + 1 < args.Length ? args[i + 1] : EchoShots.OutputPath("cinelab");
            Directory.CreateDirectory(dir);

            yield return new WaitForSeconds(0.6f);
            var brain = Camera.main ? Camera.main.GetComponent<CinemachineBrain>() : null;
            string activeName = brain && brain.ActiveVirtualCamera != null ? brain.ActiveVirtualCamera.Name : "none";
            Debug.Log($"[CineLab] brain={(brain ? brain.name : "none")} active={activeName} camPos={Camera.main.transform.position}");
            Vector3 p0 = Camera.main.transform.position; float fov0 = vcam.Lens.FieldOfView;
            Debug.Log($"[CineLab] baseline pos={p0} fov={fov0:F2}");

            Time.captureFramerate = 60;
            for (int k = 0; k < 15; k++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"cine_{k:000}.png")); }

            if (impulse) { impulse.GenerateImpulseWithForce(0.6f); Debug.Log("[CineLab] impulse 0.6"); }
            Vector3 pPeak = vcam.transform.position; float shake = 0f;
            for (int k = 15; k < 45; k++)
            {
                yield return new WaitForEndOfFrame();
                shake = Mathf.Max(shake, Vector3.Distance(Camera.main.transform.position, p0));
                if (k == 16) pPeak = vcam.transform.position;
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"cine_{k:000}.png"));
            }
            Debug.Log($"[CineLab] impulse peakOffset={shake:F3} atPeak={pPeak}");

            // crit zoom: 28 -> 24 over 0.3 s
            for (float t = 0f; t < 0.3f; t += Time.deltaTime)
            {
                var lens = vcam.Lens; lens.FieldOfView = Mathf.Lerp(fov0, fov0 - 4f, t / 0.3f); vcam.Lens = lens;
                yield return null;
            }
            { var lens = vcam.Lens; lens.FieldOfView = fov0 - 4f; vcam.Lens = lens; }
            Debug.Log($"[CineLab] zoom fov={vcam.Lens.FieldOfView:F2}");
            for (int k = 45; k < 70; k++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"cine_{k:000}.png")); }

            // restore
            for (float t = 0f; t < 0.5f; t += Time.deltaTime)
            {
                var lens = vcam.Lens; lens.FieldOfView = Mathf.Lerp(fov0 - 4f, fov0, t / 0.5f); vcam.Lens = lens;
                yield return null;
            }
            { var lens = vcam.Lens; lens.FieldOfView = fov0; vcam.Lens = lens; }
            for (int k = 70; k < 110; k++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"cine_{k:000}.png")); }

            Time.captureFramerate = 0;
            yield return new WaitForSeconds(0.2f);
            Vector3 pEnd = Camera.main.transform.position; float fovEnd = vcam.Lens.FieldOfView;
            Debug.Log($"[CineLab] recovered pos={pEnd} dist={Vector3.Distance(pEnd, p0):F3} fov={fovEnd:F2} delta={Mathf.Abs(fovEnd - fov0):F2} camFov={Camera.main.fieldOfView:F2}");
            Debug.Log("[CineLab] done");
            Application.Quit();
        }
    }
}
