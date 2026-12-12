using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Meadow, village and dusk shots at native resolution (pixel-look check).</summary>
    public partial class EchoShots
    {
        IEnumerator PixTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(2.0f);
            var player = FindFirstObjectByType<EchoPlayer>();
            if (!player) { Application.Quit(); yield break; }
            var spots = new[] { ("meadow", new Vector3(50f, 0f, -20f)), ("village", new Vector3(1f, 0f, -7f)) };
            foreach (var (name, at) in spots)
            {
                player.transform.position = at;
                yield return new WaitForSeconds(1.5f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"pix_{name}.png"));
            }
            var tod = FindFirstObjectByType<EchoTimeOfDay>();
            if (tod)
            {
                tod.Set(true, true);
                player.transform.position = new Vector3(1f, 0f, -7f);
                yield return new WaitForSeconds(1.5f);
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "pix_village_dusk.png"));
                yield return new WaitForSeconds(0.5f);
            }
            Application.Quit();
        }
    }
}
