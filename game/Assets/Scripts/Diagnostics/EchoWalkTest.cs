using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Walk audit: `Echo.exe -screen-width 1920 -screen-height 1080 -walktest <dir>` drives the real EchoPlayer (same CanStep rules, same
    /// per-frame stride at a fixed 60 fps) along every road, over every bridge, then runs blocking checks (cliff, river, house wall).
    /// It logs every waypoint, stuck spot, height jump and body-in-collider (clipping) event to `<dir>/walktest.log` and the player log,
    /// and saves screenshots at the interesting spots. Without the flag the component does nothing.</summary>
    public class EchoWalkTest : MonoBehaviour
    {
        StringBuilder log = new(); string dir; EchoPlayer pl; EchoCamera cam; int shotN, clips, stucks, jumps;
        float maxDy;

        void L(string s) { log.AppendLine(s); Debug.Log("[Walk] " + s); }

        static readonly (string name, Vector2[] pts, int[] shotAt)[] Routes =
        {
            ("east: plaza -> stone bridge -> meadow", new[] { V(0, -7), V(10, -2), V(14, -3), V(19.4f, -3), V(25, -4), V(32, -6), V(46, -12), V(62, -10) }, new[] { 3 }),
            ("south: plaza -> second stone bridge -> creek", new[] { V(0, -7), V(3, -12), V(8, -30), V(8.5f, -38), V(9.1f, -43.9f), V(17.6f, -47), V(25.6f, -49.9f), V(30, -52), V(44, -48) }, new[] { 5 }),
            ("north: plaza -> chapel bypass -> tower", new[] { V(0, 6), V(-5.5f, 11), V(-8, 17), V(-8, 24), V(-6, 40), V(-8, 54), V(-10, 66), V(-12, 78) }, new[] { 2, 7 }),
            ("west: plaza -> farm road", new[] { V(-10, -3), V(-20, -6), V(-32, -14), V(-46, -21), V(-62, -26) }, new[] { 4 }),
            ("meadow loop: wooden bridge", new[] { V(32, -6), V(34, 18), V(37, 30), V(38.3f, 37.7f), V(34, 39), V(30.6f, 40), V(26, 41), V(22.9f, 42.3f), V(20, 54), V(6, 60) }, new[] { 5 }),
        };
        static Vector2 V(float x, float z) => new(x, z);

        IEnumerator Start()
        {
            var args = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(args, "-walktest");
            if (i < 0 || i + 1 >= args.Length) yield break;
            dir = args[i + 1]; Directory.CreateDirectory(dir);
            Time.captureFramerate = 60; QualitySettings.vSyncCount = 0;
            yield return new WaitForSeconds(1.5f);
            foreach (var p in FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None)) if (p.enabled) pl = p;
            cam = Camera.main.GetComponent<EchoCamera>();
            L($"walktest start: terrain={EchoTerrain.Active} player={pl} runSpeed={pl.runSpeed} stride={pl.runSpeed / 60f:0.000} m/frame");
            foreach (var r in Routes) yield return Walk(r.name, r.pts, r.shotAt);
            yield return Blocking();
            L($"SUMMARY stucks={stucks} clipFrames={clips} heightJumps(>0.3 m/frame)={jumps} maxDyPerFrame={maxDy:0.000}");
            File.WriteAllText(Path.Combine(dir, "walktest.log"), log.ToString());
            yield return new WaitForSeconds(0.3f); Application.Quit();
        }

        void Tele(Vector2 p) { pl.transform.position = new Vector3(p.x, EchoTerrain.Height(p.x, p.y), p.y); cam.follow = 100; }

        IEnumerator Shot(string name)
        {
            yield return new WaitForSeconds(0.4f); yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"{++shotN:00}_{name}.png")); yield return null;
        }

        static string Blockers(Vector3 p, float r = 0.6f)
        {
            var cs = Physics.OverlapSphere(new Vector3(p.x, p.y + 1.2f, p.z), r + 0.3f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
            if (cs.Length == 0) return "-";
            var l = new List<string>(); foreach (var c in cs) if (l.Count < 3) l.Add(c.transform.root.name + "/" + c.name); return string.Join(",", l);
        }

        /// <summary>Is the player's lower body (ankle to knee, which the 1.2 m-high step sphere never sees) inside any solid?</summary>
        static string Clip(Vector3 p)
        {
            var cs = Physics.OverlapCapsule(p + Vector3.up * 0.15f, p + Vector3.up * 0.55f, 0.3f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore);
            return cs.Length == 0 ? null : cs[0].transform.root.name + "/" + cs[0].name;
        }

        IEnumerator Walk(string name, Vector2[] pts, int[] shotAt)
        {
            L($"--- route: {name} ({pts.Length} waypoints)");
            Tele(pts[0]); yield return new WaitForSeconds(0.2f);
            int wp = 1; Vector2 target = pts[wp]; float t0 = Time.time, stuckT = Time.time; Vector3 stuckP = pl.transform.position, last = pl.transform.position;
            pl.drive = () => { var d = target - new Vector2(pl.transform.position.x, pl.transform.position.z); return d.magnitude < 0.5f ? Vector2.zero : d.normalized; };
            var clipSeen = new HashSet<string>(); float segStart = Time.time; float routeMaxDy = 0; int slides = 0;
            while (wp < pts.Length)
            {
                yield return null;
                var p = pl.transform.position;
                float dy = Mathf.Abs(p.y - last.y); if (dy > maxDy) maxDy = dy; if (dy > routeMaxDy) routeMaxDy = dy;
                if (dy > 0.12f && dy <= 0.3f) L($"  steep stride {dy:0.00} m at ({p.x:0.0},{p.z:0.0}) y {last.y:0.00}->{p.y:0.00}");
                if (dy > 0.3f) { jumps++; L($"  HEIGHT JUMP {dy:0.00} m at ({p.x:0.0},{p.z:0.0}) y {last.y:0.00}->{p.y:0.00}"); }
                last = p;
                var c = Clip(p); if (c != null) { clips++; if (clipSeen.Add(c)) L($"  CLIP body in {c} at ({p.x:0.0},{p.z:0.0},y {p.y:0.00})"); }
                if (new Vector2(p.x - target.x, p.z - target.y).magnitude < 0.6f)
                {
                    L($"  wp{wp} ({target.x:0.0},{target.y:0.0}) reached in {Time.time - segStart:0.0}s, ground y={p.y:0.00}");
                    if (System.Array.IndexOf(shotAt, wp) >= 0) yield return Shot($"{name.Split(':')[0]}_wp{wp}");
                    wp++; if (wp >= pts.Length) break; target = pts[wp]; segStart = Time.time; stuckT = Time.time; stuckP = p; continue;
                }
                if (Time.time - stuckT > 2f)
                {
                    if (Vector3.Distance(p, stuckP) < 0.4f)
                    {
                        stucks++;
                        L($"  STUCK at ({p.x:0.0},{p.z:0.0},y {p.y:0.00}) going to wp{wp} ({target.x:0.0},{target.y:0.0}); blockers={Blockers(p)}; ahead height={EchoTerrain.Height(p.x + (target.x - p.x) * 0.02f, p.z + (target.y - p.z) * 0.02f):0.00}");
                        yield return Shot($"STUCK_{name.Split(':')[0]}_wp{wp}");
                        Tele(target); L($"  SKIP: teleported to wp{wp}"); last = pl.transform.position;
                    }
                    stuckT = Time.time; stuckP = p;
                }
                if (Time.time - t0 > 240f) { L("  ROUTE TIMEOUT"); break; }
            }
            pl.drive = null; L($"route done in {Time.time - t0:0.0}s, max dy/frame {routeMaxDy:0.000}");
        }

        /// <summary>Walk at something that must stop us; report where we ended up.</summary>
        IEnumerator Blocker(string name, Vector2 from, Vector2 dir, float maxSecs, System.Func<Vector3, bool> ok, string expect)
        {
            Tele(from); yield return new WaitForSeconds(0.3f);
            pl.drive = () => dir.normalized; float t0 = Time.time; Vector3 start = pl.transform.position, last = start; float still = 0, climbed = 0;
            while (Time.time - t0 < maxSecs)
            {
                yield return null; var p = pl.transform.position;
                climbed = Mathf.Max(climbed, p.y - start.y);
                if (Vector3.Distance(p, last) < 0.001f) still += 1 / 60f; else still = 0; last = p;
                if (still > 1f) break;
            }
            pl.drive = null; var e = pl.transform.position;
            bool pass = ok(e);
            L($"  {(pass ? "OK  " : "FAIL")} {name}: from ({start.x:0.0},{start.z:0.0}) stopped at ({e.x:0.0},{e.z:0.0}) y {start.y:0.00}->{e.y:0.00}, highest climb {climbed:0.00} m, blocker={Blockers(e)}; expected {expect}");
            if (!pass) yield return Shot("FAIL_" + name.Replace(' ', '_'));
        }

        IEnumerator Blocking()
        {
            L("--- blocking checks (must stop)");
            yield return Blocker("north cliff", V(-30, 40), V(0, 1), 20, e => e.z < 58f, "stop below the cliff foot (z<58) / not climb the face");
            yield return Blocker("river west bank", V(10, -20), V(1, 0), 10, e => e.y > EchoTerrain.WaterY, "stop at the water edge");
            yield return Blocker("west street props", V(-8, -3.5f), V(-1, 0), 10, e => true, "informational: where the first solid prop stops us");
            yield return Blocker("east highland", V(62, -10), V(1, 0), 20, e => e.x < 80f, "stop at the highland slope");
        }
    }
}
