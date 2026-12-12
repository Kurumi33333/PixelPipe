using UnityEngine;

namespace EchoDemo
{
    /// <summary>A villager walking a loop of waypoints: plays walk_&lt;dir&gt; while moving (4-direction clips, chosen by the
    /// dominant axis), pauses at each stop facing a random way, and follows the terrace heights. Without walk clips it
    /// just idles in place.</summary>
    public class EchoStroll : MonoBehaviour
    {
        public bool hold; public Vector3[] route; public float speed = 1.6f, pauseMin = 1.5f, pauseMax = 4.5f;
        Animator anim; int next; float wait; string current = "", facing = "s";

        void Start()
        {
            anim = GetComponentInChildren<Animator>();
            wait = Random.Range(0f, 2f); next = route != null && route.Length > 0 ? Random.Range(0, route.Length) : 0;
            Play("idle_s");
        }

        /// <summary>Turn to look at a world point (a conversation partner).</summary>
        public void Face(Vector3 p)
        {
            var d = p - transform.position;
            facing = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0 ? "e" : "w") : (d.z > 0 ? "n" : "s");
            Play(Has("idle_" + facing) ? "idle_" + facing : "idle_s");
        }

        void Update()
        {
            if (hold) return;
            if (route == null || route.Length == 0 || !Has("walk_s")) return;
            if (wait > 0) { wait -= Time.deltaTime; Play(Has("idle_" + facing) ? "idle_" + facing : "idle_s"); return; }   // never walk in place
            var to = route[next] - transform.position; to.y = 0;
            if (to.magnitude < 0.1f)
            {
                next = (next + 1) % route.Length; wait = Random.Range(pauseMin, pauseMax);
                facing = "snew"[Random.Range(0, 4)].ToString(); return;
            }
            var step = to.normalized * Mathf.Min(speed * Time.deltaTime, to.magnitude);
            var p = transform.position + step;
            if (!EchoTerrain.CanStep(transform.position, p)) { next = (next + 1) % route.Length; return; }   // blocked: try the next stop
            p.y = EchoTerrain.Height(p.x, p.z); transform.position = p;
            facing = Mathf.Abs(to.x) > Mathf.Abs(to.z) ? (to.x > 0 ? "e" : "w") : (to.z > 0 ? "n" : "s");
            Play("walk_" + facing);
        }

        bool Has(string s) => anim && anim.HasState(0, Animator.StringToHash(s));

        void Play(string s)
        {
            if (s == current || !Has(s)) return;
            current = s; anim.Play(s, 0, Random.value * 0.2f);
        }
    }
}
