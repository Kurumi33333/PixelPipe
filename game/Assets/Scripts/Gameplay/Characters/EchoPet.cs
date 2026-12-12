using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>The bell-tail rabbit (handbook §207, placeholder art): trots after the player, pounces on the nearest target when Q is pressed (or on its own
    /// when a shade is closing in) and shocks it. Shocking a WET target is the first resonance: triple damage, a bright arc, and the charge jumps to wet targets nearby.</summary>
    public class EchoPet : MonoBehaviour
    {
        public static EchoPet Instance { get; private set; }
        public float cooldown = 3.5f; public int damage = 14;
        public string species = "bell-tail-rabbit";
        public int level = 1;
        public Transform vis; public EchoPlayer pl;
        public bool Passive;   // R toggles: a passive pet only follows, an assisting one pounces on shades by itself
        float cd, hopT; bool busy; Vector3 lastPos; Animator an; string state = "";
        void Play(string s) { if (!an) an = vis ? vis.GetComponent<Animator>() : null; if (an && s != state && an.HasState(0, Animator.StringToHash(s))) { state = s; an.Play(s, 0, 0f); } }

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        public void Refresh() { cd = 0; }
        public bool Ready => !busy && cd <= 0;

        void Update()
        {
            if (!pl) return;
            cd -= Time.deltaTime;
            bool can = !EchoPlayer.Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue;
            if (!busy)
            {
                if (can && Input.GetKeyDown(KeyCode.Q)) PounceAt(Nearest(false));
                else if (can && Input.GetKeyDown(KeyCode.R)) { Passive = !Passive; EchoSfx.Play("toggle", 0.5f, Passive ? 0.85f : 1.15f); Debug.Log("[Pet] " + (Passive ? "passive" : "assist")); }
                else if (cd <= 0 && !Passive) { var e = Nearest(true); if (e) PounceAt(e); }
                Follow();
            }
        }

        string ActiveSpecies
        {
            get
            {
                if (EchoTeam.DeployedPet == this && EchoTeam.Active != null) return EchoTeam.Active.species;
                string petName = gameObject.name.Replace("(Clone)", "").Trim();
                if (petName.StartsWith("EchoPet_"))
                {
                    int levelMarker = petName.LastIndexOf("_Lv");
                    if (levelMarker > "EchoPet_".Length) return petName.Substring("EchoPet_".Length, levelMarker - "EchoPet_".Length);
                }
                return petName;
            }
        }

        EchoPets.SpeciesStats CurrentStats => EchoPets.For(ActiveSpecies);

        EchoTarget Nearest(bool enemiesOnly)
        {
            EchoTarget best = null; float bd = CurrentStats.range;
            foreach (var t in EchoTarget.All)
            {
                if (t.Hp <= 0) continue; if (enemiesOnly && !t.GetComponent<EchoEnemy>()) continue;
                float d = Vector3.Distance(pl.transform.position, t.transform.position); if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        void Follow()
        {
            var side = pl.Facing == "e" ? Vector3.back : pl.Facing == "w" ? Vector3.forward : pl.Facing == "n" ? Vector3.left : Vector3.right;
            var behind = pl.Facing == "e" ? Vector3.left : pl.Facing == "w" ? Vector3.right : pl.Facing == "n" ? Vector3.back : Vector3.forward;
            var goal = pl.transform.position + behind * 1.7f + side * 0.9f;
            var to = goal - transform.position; to.y = 0; float d = to.magnitude;
            if (d > 9f) { transform.position = new Vector3(goal.x, EchoTerrain.Height(goal.x, goal.z), goal.z); return; }
            if (d > 0.35f)
            {
                Vector3 dir = to.normalized;
                float stepLen = Mathf.Min(d * 3f, 6.5f) * Time.deltaTime;
                Vector3 p = transform.position + dir * stepLen;
                if (!EchoTerrain.CanStep(transform.position, p))
                {
                    bool found = false;
                    foreach (float ang in new[] { 35f, -35f, 68f, -68f })
                    {
                        Vector3 cand = transform.position + (Quaternion.Euler(0f, ang, 0f) * dir) * stepLen;
                        if (EchoTerrain.CanStep(transform.position, cand)) { p = cand; found = true; break; }
                    }
                    if (!found)
                    {
                        var px = new Vector3(p.x, transform.position.y, transform.position.z);
                        var pz = new Vector3(transform.position.x, transform.position.y, p.z);
                        p = EchoTerrain.CanStep(transform.position, px) ? px : EchoTerrain.CanStep(transform.position, pz) ? pz : transform.position;
                    }
                }
                p.y = EchoTerrain.Height(p.x, p.z); transform.position = p;
                Play("walk_e"); hopT += Time.deltaTime * 11f; if (vis) { vis.localPosition = new Vector3(0, an ? 0 : Mathf.Abs(Mathf.Sin(hopT)) * 0.22f, 0); var sr = vis.GetComponent<SpriteRenderer>(); if (sr && Mathf.Abs(to.x) > 0.05f) sr.flipX = to.x < 0; }
            }
            else { Play("idle_e"); if (vis && !an) vis.localPosition = new Vector3(0, Mathf.Sin(Time.time * 2f) * 0.02f, 0); }
        }

        public void PounceAt(EchoTarget t) { if (t && Ready) StartCoroutine(Pounce(t)); }

        IEnumerator Pounce(EchoTarget t)
        {
            busy = true; Play("attack_e"); EchoSfx.Play("hop", 0.5f); var attackStats = CurrentStats; cooldown = attackStats.attackInterval; damage = attackStats.damage; cd = attackStats.attackInterval; var from = transform.position; var sr = vis ? vis.GetComponent<SpriteRenderer>() : null;
            var dirv = t.transform.position - from; dirv.y = 0; var land = t.transform.position - dirv.normalized * 0.6f;
            // The jump takes longer the farther the target is (a flat 0.32 s read as a teleport), and is called off if the target dies in mid-air.
            float flight = Mathf.Clamp(dirv.magnitude / 16f, 0.32f, 0.7f); bool lost = false;
            for (float k = 0; k < flight; k += Time.deltaTime)
            {
                if (!t || t.Hp <= 0) { lost = true; break; }
                float u = k / flight; var p = Vector3.Lerp(from, land, u); p.y = EchoTerrain.Height(p.x, p.z) + Mathf.Sin(u * Mathf.PI) * 1.1f; transform.position = p;
                if (sr) sr.flipX = dirv.x < 0; yield return null;
            }
            if (lost || !t || t.Hp <= 0)
            {
                var gp = transform.position; gp.y = EchoTerrain.Height(gp.x, gp.z); transform.position = gp; busy = false; cd = 0.6f; yield break;
            }
            var stats = CurrentStats;
            bool wet = t.Wet; int dmg = stats.damage + Random.Range(0, 5);
            var at = t.transform.position + Vector3.up * 0.9f;
            EchoSfx.Play("zap", 0.7f); EchoFx.Burst(at, new Color(1f, 0.95f, 0.4f, 1f), 14, 3.2f, 0.18f, 0.35f, 0f, 0.6f);
            if (wet)
            {
                dmg *= 3; t.Dry();
                EchoFx.Burst(at, new Color(0.7f, 0.9f, 1f, 1f), 30, 5f, 0.28f, 0.5f, 0f, 1f); EchoFx.Burst(at, Color.white, 10, 1.5f, 0.9f, 0.18f, 0f, 0f);
                var resonanceParticipants = new System.Collections.Generic.List<EchoPet>();
                foreach (var pet in FindObjectsByType<EchoPet>(FindObjectsSortMode.None))
                    if (pet && Vector3.Distance(pet.transform.position, t.transform.position) < 4.5f) resonanceParticipants.Add(pet);
                if (!resonanceParticipants.Contains(this)) resonanceParticipants.Add(this);
                if (dmg < t.Hp) { EchoResonanceCue.PlayLinkage(t, dirv.normalized, resonanceParticipants); t.Popup("共鸣！", new Color(0.65f, 0.9f, 1f)); }   // a killing blow gets the plain burst: the 2 s cue would play over a target that is already gone
                Debug.Log("[Resonance] wet + lightning on " + t.name);
                foreach (var o in EchoTarget.All.ToArray())
                    if (o != t && o.Hp > 0 && o.Wet && Vector3.Distance(o.transform.position, t.transform.position) < 4.5f)
                    { EchoFx.Burst(o.transform.position + Vector3.up * 0.9f, new Color(0.7f, 0.9f, 1f, 1f), 18, 4f, 0.24f, 0.45f, 0f, 1f); o.Hit(dmg / 2, dirv.normalized); o.Dry(); o.Popup("连锁", new Color(0.65f, 0.9f, 1f)); Debug.Log("[Resonance] chained to " + o.name); }
            }
            t.Hit(dmg, dirv.normalized);
            if (stats.slowAmount > 0f) EchoPets.ApplyPlayerSlow(pl, stats.slowAmount, stats.slowDuration);
            for (float k = 0; k < 0.25f; k += Time.deltaTime)
            {
                float u = k / 0.25f; var p = Vector3.Lerp(land, land - dirv.normalized * 1.2f, u); p.y = EchoTerrain.Height(p.x, p.z) + Mathf.Sin(u * Mathf.PI) * 0.5f; transform.position = p; yield return null;
            }
            busy = false;
        }
    }
}
