using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Headless proof run: `Echo.exe -screen-width 1920 -screen-height 1080 -shots <dir>` walks the player to a few
    /// spots, saves a screenshot at each and quits. Without the flag the component does nothing.</summary>
    public class EchoShots : MonoBehaviour
    {
        IEnumerator Start()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-shots");
            if (i < 0 || i + 1 >= args.Length) yield break;
            var dir = args[i + 1]; Directory.CreateDirectory(dir);
            EchoPlayer player = null; foreach (var pl in FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None)) if (pl.enabled) player = pl; var cam = Camera.main.GetComponent<EchoCamera>();
            var spots = new (string, Vector3)[] { ("plaza", new Vector3(0, 0, -4)), ("village", new Vector3(-9, 0, 5)), ("ruins", new Vector3(24, 0, -11)), ("canal", new Vector3(-2, 0, -13.4f)), ("meadow", new Vector3(-13, 0, 2)), ("pasture", new Vector3(14, 0, 3)), ("steps", new Vector3(0, 0, 3)), ("castle", new Vector3(0, 0, 12.5f)), ("windmill", new Vector3(46, 0, 9.5f)) };
            player.autoWalk = true;
            foreach (var (name, spot) in spots)
            {
                var pos = spot; pos.y = EchoTerrain.Height(pos.x, pos.z); player.transform.position = pos; cam.follow = 100;
                yield return new WaitForSeconds(0.6f);
                cam.follow = 5;
                for (int k = 0; k < 2; k++)
                {
                    yield return new WaitForSeconds(0.9f);
                    yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{name}_{k}.png"));
                }
            }
            // dusk: the same two village spots under the dusk preset
            var tod = FindFirstObjectByType<EchoTimeOfDay>();
            if (tod)
            {
                tod.Set(true);
                foreach (var (name, spot) in new[] { ("dusk_plaza", new Vector3(0, 0, -4)), ("dusk_village", new Vector3(-9, 0, 5)) })
                {
                    var pos = spot; pos.y = EchoTerrain.Height(pos.x, pos.z); player.transform.position = pos; cam.follow = 100;
                    yield return new WaitForSeconds(1.2f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{name}.png"));
                }
                tod.Set(false);
            }
            // vista: a lower camera pitch from the west terrace, so the far layers (ridges, clouds) are in frame
            if (EchoTerrain.Active)
            {
                float pitch = 9f, dist = cam.offset.magnitude;
                cam.offset = new Vector3(0, dist * Mathf.Sin(pitch * Mathf.Deg2Rad), -dist * Mathf.Cos(pitch * Mathf.Deg2Rad));
                cam.transform.rotation = Quaternion.Euler(pitch, 0, 0);
                var v = new Vector3(-55f, 0, 10.5f); v.y = EchoTerrain.Height(v.x, v.z); player.autoWalk = false; player.transform.position = v; cam.follow = 100;
                yield return new WaitForSeconds(0.8f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "vista_0.png"));
            }
            yield return new WaitForSeconds(0.5f);
            Application.Quit();
        }
    }
}
