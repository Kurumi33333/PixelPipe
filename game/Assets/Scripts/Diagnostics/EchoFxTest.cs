using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>PixelFX capture (handbook §262): charge orb, Wave/Orb/Bolt flight and hit splash, plus the campfire torch, in the day and at dusk.</summary>
    public partial class EchoShots
    {
        IEnumerator FxTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(2.0f);
            var player = FindFirstObjectByType<EchoPlayer>();
            var magic = player ? player.GetComponent<EchoFreeMagic>() : null;
            if (!magic && player) magic = player.gameObject.AddComponent<EchoFreeMagic>();
            var tod = FindFirstObjectByType<EchoTimeOfDay>();
            if (!player || !magic) { Debug.Log("[FXTEST] FAIL no player/magic"); Application.Quit(); yield break; }
            foreach (var e in FindObjectsByType<EchoEnemy>(FindObjectsSortMode.None)) e.enabled = false;

            Vector3 origin = new Vector3(50f, 0f, -20f);
            foreach (bool dusk in new[] { false, true })
            {
                string tag = dusk ? "dusk" : "day";
                if (tod) tod.Set(dusk, true);
                player.transform.position = origin;
                yield return new WaitForSeconds(1.2f);

                magic.TestCharge(0.8f, 0.2f);
                yield return new WaitForSeconds(0.6f);
                yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"fx_{tag}_charge.png"));
                magic.TestReleaseCharge();

                string[] names = { "wave", "orb", "bolt" };
                float[][] inputs = { new[] { 0.2f, 0.2f }, new[] { 0.5f, 0.5f }, new[] { 0.9f, 0.9f } };
                for (int i = 0; i < 3; i++)
                {
                    foreach (var old in FindObjectsByType<EchoFreeWaterShot>(FindObjectsSortMode.None)) Destroy(old.gameObject);
                    var go = EchoWildSpecies.SpawnStoneback(origin + new Vector3(6f, 0f, 0f));
                    var target = go ? go.GetComponent<EchoTarget>() : null;
                    if (target) target.SetHp(500);
                    yield return new WaitForSeconds(0.4f);
                    magic.TestCast(inputs[i][0], inputs[i][1], Vector3.right);
                    yield return new WaitForSeconds(i == 0 ? 0.55f : 0.18f);
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"fx_{tag}_{names[i]}_fly.png"));
                    yield return new WaitForSeconds(i == 0 ? 0.6f : 0.35f);
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"fx_{tag}_{names[i]}_hit.png"));
                    yield return new WaitForSeconds(0.6f);
                    if (go) Destroy(go);
                }
                if (EchoFire.All.Count > 0)
                {
                    var f = EchoFire.All[0];
                    player.transform.position = f.transform.position + new Vector3(0f, 0f, -3f); Debug.Log($"[FXTEST] fires={EchoFire.All.Count} at={f.transform.position}");
                    yield return new WaitForSeconds(1.2f);
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"fx_{tag}_torch.png"));
                }
            }
            Debug.Log("[FXTEST] captured");
            Application.Quit();
        }
    }
}
