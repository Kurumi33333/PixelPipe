using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>A mist shade (handbook §207): drifts around its post, notices the player within 7 m, chases, winds up (flashes red
    /// and pops a "！", 0.45 s) and lunges. Hits stagger it and knock it back, which cancels the wind-up — that is the dodge
    /// window. Hit by the skill cone and the water ball through its EchoTarget; killing three finishes the quest step.</summary>
    public class EchoEnemy : MonoBehaviour
    {
        public static readonly List<EchoEnemy> All = new();
        public Vector3 home; public float sight = 7f, leash = 16f, speed = 2.7f; public int damage = 9;
        public Color baseColor = Color.white;   // tint per variant (small / normal / heavy)
        public bool Alert { get; private set; }
        Animator an; string state = ""; void Play(string s) { if (an && s != state && an.HasState(0, Animator.StringToHash(s))) { state = s; an.Play(s, 0, Random.value); } }
        EchoTarget tg; SpriteRenderer sr; Transform vis; float wind, cd, wait, bob, stagger; Vector3 goal; EchoPlayer pl;

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        public void Init(EchoTarget t, SpriteRenderer r, EchoPlayer p)
        {
            tg = t; sr = r; vis = r.transform; an = r.GetComponent<Animator>(); pl = p;
            home = goal = transform.position; wait = Random.Range(0.5f, 2.5f); bob = Random.value * 6f;
            t.onHit += OnHit;
        }

        /// <summary>Interrupt the wind-up and shove the shade back: a landed hit always buys the player space.</summary>
        void OnHit(int dmg, Vector3 dir)
        {
            if (wind > 0f) { wind = 0f; if (sr) sr.color = baseColor; }
            stagger = 0.26f;
            var push = dir; push.y = 0f;
            if (push.sqrMagnitude > 0.001f) tg.Shove(push.normalized * 0.55f);
            if (sr && isActiveAndEnabled) StartCoroutine(FlashHit());
        }

        IEnumerator FlashHit()
        {
            sr.color = new Color(1f, 1f, 1f, 1f);
            yield return new WaitForSeconds(0.07f);
            if (sr) sr.color = baseColor;
        }

        bool Move(Vector3 dir, float sp)
        {
            var p = transform.position + dir * (sp * Time.deltaTime);
            if (!EchoTerrain.CanStep(transform.position, p)) return false;
            p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; return true;
        }

        void Update()
        {
            bob += Time.deltaTime; if (vis) vis.localPosition = new Vector3(vis.localPosition.x, (an ? 0.05f : 0.25f) + Mathf.Sin(bob * 3f) * 0.08f, 0);   // floats a little over the ground
            if (!tg || tg.Hp <= 0 || !pl) { Alert = false; return; }
            if (stagger > 0f) { stagger -= Time.deltaTime; return; }
            if (tg.Stunned) { if (wind > 0) { wind = 0; if (sr) sr.color = baseColor; } return; }   // dazed by a crit (§517): the wind-up is lost too   // staggered: no movement, no attack
            var to = pl.transform.position - transform.position; to.y = 0; float d = to.magnitude; float away = Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(home.x, home.z));
            cd -= Time.deltaTime;
            if (wind > 0)
            {
                wind -= Time.deltaTime; float k = 1f - wind / 0.45f;
                if (sr) sr.color = Color.Lerp(baseColor, new Color(1f, 0.35f, 0.35f), k);
                if (wind <= 0) { if (sr) sr.color = baseColor; if (d < 1.9f) EchoVitals.Instance?.TakeHit(damage, transform.position, "claw-swipe"); cd = 1.6f; }
                return;
            }
            Alert = d < sight && away < leash; Play(Alert ? "walk_e" : "idle_e");
            if (Alert)
            {
                if (d > 1.3f) { var dir = to.normalized; if (!Move(dir, speed) && !Move(new Vector3(dir.x, 0, 0).normalized, speed)) Move(new Vector3(0, 0, dir.z).normalized, speed); }
                else if (cd <= 0) { wind = 0.45f; EchoSfx.Play("alert", 0.55f); EchoAlert.Show(transform, 2.8f, 0.5f); }
                if (vis && Mathf.Abs(to.x) > 0.05f) sr.flipX = to.x < 0;
                return;
            }
            // idle: drift back to the post, then wander a little around it
            if (away > leash) goal = home;
            var g = goal - transform.position; g.y = 0;
            if (g.magnitude > 0.2f) { if (!Move(g.normalized, speed * 0.4f)) goal = transform.position; if (Mathf.Abs(g.x) > 0.05f) sr.flipX = g.x < 0; }
            else { wait -= Time.deltaTime; if (wait <= 0) { goal = home + new Vector3(Random.Range(-4f, 4f), 0, Random.Range(-4f, 4f)); wait = Random.Range(1.5f, 4f); } }
        }
    }
}
