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
                tod.Set(true, true);
                foreach (var (name, spot) in new[] { ("dusk_plaza", new Vector3(0, 0, -4)), ("dusk_village", new Vector3(-9, 0, 5)) })
                {
                    var pos = spot; pos.y = EchoTerrain.Height(pos.x, pos.z); player.transform.position = pos; cam.follow = 100;
                    yield return new WaitForSeconds(1.2f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{name}.png"));
                }
                tod.Set(false, true);
            }
            // running: dust at the heels
            { var rp = new Vector3(-3, 0, -3); rp.y = EchoTerrain.Height(rp.x, rp.z); player.transform.position = rp; cam.follow = 100; player.autoRun = true; player.autoWalk = true;
              yield return new WaitForSeconds(1.4f); yield return new WaitForEndOfFrame();
              Debug.Log($"[Shots] dust particles {player.GetComponent<EchoDust>()?.Count} running {player.Running}"); ScreenCapture.CaptureScreenshot(Path.Combine(dir, "run_0.png")); player.autoRun = false; }
            // dialogue: stand next to the baker and talk; then the altar (inspect prompt) with quest progress
            var baker = EchoInteractable.Find("baker");
            if (baker)
            {
                player.autoWalk = false;
                var bp = baker.transform.position + new Vector3(1.4f, 0, -0.6f); bp.y = EchoTerrain.Height(bp.x, bp.z); player.transform.position = bp; cam.follow = 100;
                yield return new WaitForSeconds(0.9f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "prompt_0.png"));
                EchoHud.Interact();
                yield return new WaitForSeconds(2.2f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "dialogue_0.png"));
                EchoHud.Close();
                // quest progress: herbs glow in the ruins; walking onto one picks it up (toast + counter in the tracker)
                EchoStory.Fire("talk_baker"); EchoStory.Fire("talk_farmer");
                EchoInteractable herb = null; foreach (var it in EchoInteractable.All) if (it.Pickup) { herb = it; break; }
                if (herb)
                {
                    var hp = herb.transform.position + new Vector3(-3.2f, 0, -1.2f); hp.y = EchoTerrain.Height(hp.x, hp.z); player.transform.position = hp; cam.follow = 100;
                    yield return new WaitForSeconds(0.9f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "herb_0.png"));
                    hp = herb.transform.position; player.transform.position = hp;
                    yield return new WaitForSeconds(0.7f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "herb_1.png"));
                }
                var alt = EchoInteractable.Find("altar");
                if (alt)
                {
                    var ap = alt.transform.position + new Vector3(-2.2f, 0, -1.4f); ap.y = EchoTerrain.Height(ap.x, ap.z); player.transform.position = ap; cam.follow = 100;
                    yield return new WaitForSeconds(0.9f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(Path.Combine(dir, "altar_0.png"));
                }
                player.autoWalk = true;
            }
            // the second batch of townsfolk
            foreach (var who in new[] { "smith", "gran" })
            {
                var npc = EchoInteractable.Find(who); if (!npc) continue;
                player.autoWalk = false; Debug.Log($"[Shots] {who} at {npc.transform.position}"); cam.zoom = 0.7f; var np = npc.transform.position + new Vector3(0.9f, 0, -2.6f); np.y = EchoTerrain.Height(np.x, np.z); player.transform.position = np; cam.follow = 100;
                yield return new WaitForSeconds(1.0f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"npc_{who}.png")); cam.zoom = 1f;
            }
            // pause menu: bag, map, quests
            foreach (var (tabIx, tn) in new[] { (0, "bag"), (1, "map"), (2, "quests") })
            {
                EchoHud.OpenMenu(tabIx); yield return new WaitForSeconds(0.5f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"menu_{tn}.png"));
            }
            EchoHud.CloseMenu();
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
