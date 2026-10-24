using UnityEngine;

namespace EchoDemo
{
    /// <summary>Walks an exported PixelPipe character around on the XZ plane (WASD / arrows, Shift = run).
    /// Animator states are the exported clip names: idle_s, walk_e, run_n ...</summary>
    public class EchoPlayer : MonoBehaviour
    {
        public float walkSpeed = 3.2f, runSpeed = 5.6f;
        public static bool Locked;                 // a conversation or menu holds the player still
        public bool Moving, Running;               // read by EchoDust
        public bool autoWalk, autoRun;                       // scripted demo path (used by the capture run)
        public Vector2 bounds = new Vector2(30, 20);
        Animator anim; string facing = "s", current = "";
        float t;

        void Awake() { anim = GetComponentInChildren<Animator>(); }

        void Update()
        {
            Vector2 d = Locked ? Vector2.zero : autoWalk ? AutoPath() : new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            bool run = !Locked && (Input.GetKey(KeyCode.LeftShift) || autoRun);
            if (d.sqrMagnitude > 0.01f)
            {
                d.Normalize();
                facing = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? (d.x > 0 ? "e" : "w") : (d.y > 0 ? "n" : "s");
                var p = transform.position + new Vector3(d.x, 0, d.y) * ((run ? runSpeed : walkSpeed) * Time.deltaTime);
                p.x = Mathf.Clamp(p.x, -bounds.x, bounds.x); p.z = Mathf.Clamp(p.z, -14f, bounds.y);
                if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; }
            }
            Moving = d.sqrMagnitude > 0.01f; Running = Moving && run;
            Play((d.sqrMagnitude > 0.01f ? (run ? "run_" : "walk_") : "idle_") + facing);
        }

        /// <summary>Turn towards a world point (talking to somebody).</summary>
        public void Face(Vector3 p)
        {
            var d = p - transform.position;
            facing = Mathf.Abs(d.x) > Mathf.Abs(d.z) ? (d.x > 0 ? "e" : "w") : (d.z > 0 ? "n" : "s");
            Play("idle_" + facing);
        }

        Vector2 AutoPath()
        {
            t += Time.deltaTime;
            float c = t % 16f;
            return c < 4 ? Vector2.right : c < 8 ? Vector2.up : c < 12 ? Vector2.left : Vector2.down;
        }

        void Play(string state)
        {
            if (state == current) return;
            int hash = Animator.StringToHash(state);
            if (!anim.HasState(0, hash)) state = state.Replace("run_", "walk_");
            if (!anim.HasState(0, Animator.StringToHash(state))) return;
            current = state; anim.Play(state, 0, 0f);
        }
    }
}
