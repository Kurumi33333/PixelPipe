using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>HD-2D before/after capture (handbook §255): same camera, same time, toggle EchoHd2dArea.Enabled.</summary>
    public partial class EchoShots
    {
        IEnumerator Hd2dTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(2.0f);
            var player = FindFirstObjectByType<EchoPlayer>();
            var cam = Camera.main.GetComponent<EchoCamera>();
            if (!player || !cam) { Debug.Log("[HD2DTEST] FAIL no player/camera"); Application.Quit(); yield break; }
            Vector3 at = new Vector3(60f, 0f, -20f);
            player.transform.position = at;
            yield return new WaitForSeconds(1.2f);

            EchoHd2dArea.Enabled = false;
            yield return new WaitForSeconds(1.0f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "hd2d_before.png"));
            yield return new WaitForSeconds(0.6f);

            EchoHd2dArea.Enabled = true;
            yield return new WaitForSeconds(1.2f);
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, "hd2d_after.png"));
            yield return new WaitForSeconds(0.6f);
            Debug.Log("[HD2DTEST] captured before/after");
            Application.Quit();
        }
    }
}
