using UnityEngine;

namespace EchoDemo
{
    /// <summary>Creatures wander around their spawn point; they only have east clips, west is the same clip flipped.</summary>
    public class EchoWander : MonoBehaviour
    {
        public bool hold; public float radius = 3f, speed = 1.1f;
        Vector3 home, goal; float wait; Animator anim; SpriteRenderer sr; string current = "";

        void Start()
        {
            home = goal = transform.position; anim = GetComponentInChildren<Animator>(); sr = GetComponentInChildren<SpriteRenderer>();
            wait = Random.Range(0.2f, 3f); Play("idle_e");
        }

        void Update()
        {
            if (hold) { Play("idle_e"); return; }
            var to = goal - transform.position; to.y = 0; goal.y = transform.position.y;
            if (to.magnitude > 0.08f)
            {
                var p = transform.position + to.normalized * speed * Time.deltaTime;
                if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; } else goal = transform.position;
                if (Mathf.Abs(to.x) > 0.02f && sr) sr.flipX = to.x < 0;
                Play("move_e");
            }
            else
            {
                Play("idle_e");
                wait -= Time.deltaTime;
                if (wait <= 0) { goal = home + new Vector3(Random.Range(-radius, radius), 0, Random.Range(-radius * 0.6f, radius * 0.6f)); wait = Random.Range(1.5f, 5f); }
            }
        }

        void Play(string state)
        {
            if (state == current || !anim || !anim.HasState(0, Animator.StringToHash(state))) return;
            current = state; anim.Play(state, 0, Random.value * 0.3f);
        }
    }
}
