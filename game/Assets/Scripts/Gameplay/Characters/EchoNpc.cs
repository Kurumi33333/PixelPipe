using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>A villager that keeps a daily routine (handbook §207): a list of (hour, place, what they are doing). Walks to the current place, shows the
    /// activity when talked to, and goes indoors (disappears) at places flagged `inside`. Placeholder body: a tinted copy of the adventurer.</summary>
    public class EchoNpc : MonoBehaviour
    {
        public struct Slot { public float hour; public Vector2 at; public string doing; public string[] lines; public bool inside; }
        public string npcName; public Slot[] plan; public float speed = 1.7f; public bool hold;
        List<Vector2> path; int pi; int side = 1; Animator anim; string current = "", facing = "s"; Renderer[] rends; EchoInteractable it; float stuck; Vector3 lastP; int slot = -1;
        EchoPlayer pl; float greetAt;
        public string Doing => slot >= 0 ? plan[slot].doing : "";
        public bool Indoors { get; private set; }

        public void Init(Animator a, EchoInteractable i, Renderer[] r) { anim = a; it = i; rends = r; if (plan == null || plan.Length == 0) { enabled = false; return; } Pick(true); Snap(); greetAt = Time.time + Random.Range(2f, 6f); }

        int Current()
        {
            float h = EchoClock.Hour; int best = plan.Length - 1;   // before the first slot of the day the last one still holds (the night one)
            for (int k = 0; k < plan.Length; k++) if (h >= plan[k].hour) best = k;
            return best;
        }

        void Pick(bool force)
        {
            int c = Current(); if (c == slot && !force) return;
            slot = c; var s = plan[slot]; path = force ? null : Plan(new Vector2(transform.position.x, transform.position.z), s.at); pi = 0;
            if (it) { EchoStory.Override["npc_" + npcName] = s.lines; }
        }

        void Snap() { var p = plan[slot].at; transform.position = new Vector3(p.x, EchoTerrain.Height(p.x, p.y), p.y); SetIndoors(plan[slot].inside); }

        void SetIndoors(bool v)
        {
            if (Indoors == v && rends != null && rends.Length > 0 && rends[0].enabled == !v) return;
            Indoors = v; foreach (var r in rends) if (r) r.enabled = !v; if (it) it.enabled = !v;
        }

        public void Face(Vector3 p)
        {
            var d = p - transform.position; facing = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0 ? "e" : "w") : (d.z > 0 ? "n" : "s"); Play("idle_" + facing);
        }

        void Update()
        {
            if (plan == null || plan.Length == 0) return;   // an NPC without a day plan has nothing to follow
            Pick(false); if (hold) return;
            var s = plan[slot]; var fin = new Vector3(s.at.x, transform.position.y, s.at.y);
            var dest = fin; if (path != null) { while (pi < path.Count - 1 && Vector2.Distance(new Vector2(transform.position.x, transform.position.z), path[pi]) < 0.45f) pi++; if (pi < path.Count) dest = new Vector3(path[pi].x, transform.position.y, path[pi].y); }
            var to = dest - transform.position; to.y = 0; float d = (fin - transform.position).magnitude;
            if (d > 0.4f)
            {
                SetIndoors(false);
                var dir = to.normalized; facing = Mathf.Abs(dir.x) > Mathf.Abs(dir.z) ? (dir.x > 0 ? "e" : "w") : (dir.z > 0 ? "n" : "s");
                var p = Step(transform.position, dir, speed * Time.deltaTime, ref side);
                if ((p - lastP).sqrMagnitude < 0.0000001f) stuck += Time.deltaTime; else stuck = 0; lastP = p;
                if (stuck > 3f) { p = fin; stuck = 0; path = null; }   // blocked for good: jump to the place rather than freeze the routine
                p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; Play("walk_" + facing);
            }
            else { SetIndoors(s.inside); if (!Indoors) { Play("idle_" + facing); Greet(); } }
        }

        /// <summary>Villagers look up and say their current line when the player comes close (handbook §225).</summary>
        static float nextSay;   // only one villager speaks at a time, or the square turns into chatter
        void Greet()
        {
            if (!pl) pl = FindFirstObjectByType<EchoPlayer>();
            if (!pl || Time.time < greetAt || Time.time < nextSay || EchoHud.InDialogue) return;
            var to = pl.transform.position - transform.position; to.y = 0f;
            if (to.magnitude > 3.8f) return;
            greetAt = Time.time + Random.Range(13f, 20f); nextSay = Time.time + 4f;
            Face(pl.transform.position);
            var line = FirstLine();
            if (line != null) EchoSay.Show(transform, line, new Color(1f, 0.97f, 0.88f), 3.4f);
        }

        string FirstLine()
        {
            if (plan == null || slot < 0 || plan[slot].lines == null || plan[slot].lines.Length == 0) return null;
            var s = EchoStory.Format(plan[slot].lines[0]);
            if (string.IsNullOrEmpty(s)) return null;
            int bar = s.IndexOf('|');
            string body = (bar >= 0 ? s.Substring(bar + 1) : s).Trim();
            return body.Length == 0 || body == "……" ? null : s.Trim();
        }

        /// <summary>One step along `dir`, sliding along a wall on the other axis when blocked.</summary>
        static Vector3 Step(Vector3 pos, Vector3 dir, float len, ref int side)
        {
            // straight on if free; otherwise swing round the obstacle, keeping to the side that worked last (fountains, houses, stalls)
            foreach (var a in new[] { 0f, 35f, 70f, 105f, 140f })
                foreach (var sg in a == 0 ? new[] { 1 } : new[] { side, -side })
                {
                    var d = Quaternion.Euler(0, a * sg, 0) * dir; var p = pos + d * len;
                    if (EchoTerrain.CanStep(pos, p)) { if (a > 0) side = sg; return p; }
                }
            return pos;
        }

        /// <summary>The nearest spot to `p` where somebody can stand (outside colliders), searched in a spiral.</summary>
        public static Vector2 FreeSpot(Vector2 p)
        {
            for (float r = 0; r < 9f; r += 0.6f)
                for (int k = 0; k < (r < 0.1f ? 1 : 12); k++)
                {
                    float an = k * Mathf.PI * 2 / 12f; var c = p + new Vector2(Mathf.Cos(an), Mathf.Sin(an)) * r; var w = new Vector3(c.x, EchoTerrain.Height(c.x, c.y), c.y);
                    bool roomy = true;   // clearance all round, so the spot is not a pocket between crates
                    for (int q = 0; q < 8 && roomy; q++) { float qa = q * Mathf.PI / 4f; var o = w + new Vector3(Mathf.Cos(qa), 0, Mathf.Sin(qa)) * 1.0f; roomy = EchoTerrain.CanStep(w, o); }
                    if (roomy) return c;
                }
            return p;
        }

        /// <summary>Grid A* over what CanStep allows (1 m cells, 8 neighbours) so routes go round houses, stalls and the fountain; null when there is none.</summary>
        public static List<Vector2> Plan(Vector2 a, Vector2 b)
        {
            const float M = 12f; var mn = new Vector2(Mathf.Min(a.x, b.x) - M, Mathf.Min(a.y, b.y) - M); var mx = new Vector2(Mathf.Max(a.x, b.x) + M, Mathf.Max(a.y, b.y) + M);
            int w = Mathf.CeilToInt(mx.x - mn.x), h = Mathf.CeilToInt(mx.y - mn.y), n = w * h;
            Vector3 W(int id) { float x = mn.x + id % w + 0.5f, z = mn.y + id / w + 0.5f; return new Vector3(x, EchoTerrain.Height(x, z), z); }
            int Cell(Vector2 p) => Mathf.Clamp(Mathf.FloorToInt(p.y - mn.y), 0, h - 1) * w + Mathf.Clamp(Mathf.FloorToInt(p.x - mn.x), 0, w - 1);
            int s = Cell(a), g = Cell(b); var gs = new float[n]; var from = new int[n]; for (int i = 0; i < n; i++) { gs[i] = float.MaxValue; from[i] = -1; }
            float H(int id) { int dx = Mathf.Abs(id % w - g % w), dz = Mathf.Abs(id / w - g / w); return Mathf.Max(dx, dz) + 0.41f * Mathf.Min(dx, dz); }
            var open = new SortedSet<(float f, int id)>(); gs[s] = 0; open.Add((H(s), s)); var done = new bool[n]; int guard = 0;
            while (open.Count > 0 && guard++ < 12000)
            {
                var cur = open.Min; open.Remove(cur); int c = cur.id; if (done[c]) continue; done[c] = true; if (c == g) break;
                int cx = c % w, cz = c / w; var cw = W(c);
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue; int nx = cx + dx, nz = cz + dz; if (nx < 0 || nz < 0 || nx >= w || nz >= h) continue;
                    int nb = nz * w + nx; if (done[nb]) continue; float ng = gs[c] + (dx != 0 && dz != 0 ? 1.41f : 1f); if (ng >= gs[nb]) continue;
                    if (!EchoTerrain.CanStep(cw, W(nb))) continue;
                    gs[nb] = ng; from[nb] = c; open.Add((ng + H(nb), nb));
                }
            }
            if (from[g] < 0 && g != s) return null;
            var rev = new List<Vector2> { b }; for (int c = g; c != s && c >= 0; c = from[c]) { var p = W(c); rev.Add(new Vector2(p.x, p.z)); }
            rev.Reverse(); return rev;
        }

        public static bool Reachable(Vector2 a, Vector2 b, float speed, out Vector2 end)
        {
            end = b; return Plan(a, b) != null;
        }

        void Play(string state)
        {
            if (state == current || !anim || !anim.HasState(0, Animator.StringToHash(state))) return;
            current = state; anim.Play(state, 0, 0f);
        }
    }
}
