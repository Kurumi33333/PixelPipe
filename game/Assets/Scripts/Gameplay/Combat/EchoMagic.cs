using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Water-ball magic (handbook §206). Hold the left mouse button to gather mana (the aim follows the cursor on a plane over the ground),
    /// release to throw: a tap throws a quick small ball, a full 1.2 s hold a big one. The cast clip pauses on its wind-up frame while charging.</summary>
    public class EchoMagic : MonoBehaviour
    {
        public const float FullCharge = 1.2f, WindUp = 0.16f, ReleaseAt = 0.24f, ClipLen = 0.48f;
        public bool Charging { get; private set; }
        public static int Form;   // 0 big low-pressure ball, 1 compressed bullet, 2 wide mist (keys 1..3, handbook §210)
        public static readonly string[] FormNames = { "大水球", "压缩水弹", "水雾", "火球", "风刃", "治愈" };
        static readonly string[] Needs = { null, null, null, "learn_fire", "learn_wind", "learn_heal" };
        /// <summary>§521: every spell is available from the start (user request). Set to false to put fire, wind and heal back behind
        /// their story flags (learn_fire / learn_wind / learn_heal).</summary>
        public static bool UnlockAll = true;
        public static bool Unlocked(int f) => UnlockAll || Needs[f] == null || EchoStory.Has(Needs[f]);
        public System.Func<Vector3?> aimOverride;   // test hook: a fixed world aim point instead of the mouse
        EchoPlayer pl; Animator an; float t; SpriteRenderer orb, ring; EchoPixelFx chargeFx; bool frozen;

        void Start() { pl = GetComponent<EchoPlayer>(); an = GetComponentInChildren<Animator>(); }

        static bool AimPoint(Vector3 around, out Vector3 p)
        {
            p = around; var cam = Camera.main; if (!cam) return false;
            var plane = new Plane(Vector3.up, new Vector3(0, around.y + 1f, 0)); var ray = cam.ScreenPointToRay(Input.mousePosition);
            if (!plane.Raycast(ray, out float e)) return false; p = ray.GetPoint(e); return true;
        }

        Vector3 aimAt;   // the world point under the cursor (the ball lands there, up to its range)
        Vector3 AimDir()
        {
            Vector3 p; var o = aimOverride != null ? aimOverride() : null;
            if (o.HasValue) p = o.Value; else AimPoint(transform.position, out p);
            aimAt = p; var d = p - transform.position; d.y = 0;
            return d.sqrMagnitude < 0.01f ? Vector3.right : d.normalized;
        }

        void Update()
        {
            return;
        }

        void UnusedLegacyUpdate()
        {
            bool can = !EchoPlayer.Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue;
            if (!Charging)
            {
                if (can) { for (int i = 0; i < FormNames.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i) && Unlocked(i)) Form = i; }
                var water = GetComponent<EchoFreeMagic>();
                if (can && !pl.Busy && !(Form < 3 && water && water.enabled) && Input.GetMouseButtonDown(0)) Begin();
                return;
            }
            t += Time.deltaTime; var d = AimDir(); pl.Aim(transform.position + d, "cast_", frozen ? 0.33f : -1f);
            if (!frozen && t >= WindUp) { frozen = true; if (an) an.speed = 0; }
            float c = Mathf.Clamp01(t / FullCharge);
            if (orb) { orb.transform.position = transform.position + Vector3.up * 1.15f + d * 0.6f; if (chargeFx) chargeFx.SetHeight(2f + c * 1.4f); }
            if (ring && AimPoint(transform.position, out var ap)) { ring.transform.position = new Vector3(ap.x, EchoTerrain.Height(ap.x, ap.z) + 0.1f, ap.z); ring.transform.localScale = Vector3.one * Mathf.Lerp(1.6f, 4.2f, c); ring.color = new Color(0.55f, 0.85f, 1f, 0.35f + c * 0.4f); }
            if (Input.GetMouseButtonUp(0) || !can) StartCoroutine(Release(c));
        }

        /// <summary>Scripted cast (capture run): hold for `seconds`, then throw along the aim override.</summary>
        public void CastFor(float seconds) { if (!Charging && !pl.Busy) StartCoroutine(Scripted(seconds)); }
        IEnumerator Scripted(float seconds)
        {
            Begin(); float e = 0; while (e < seconds) { e += Time.deltaTime; yield return null; }
            yield return Release(Mathf.Clamp01(t / FullCharge));
        }

        /// <summary>Healing (the mother's lesson): restores HP by the charge and re-readies the pet.</summary>
        void Heal(float c)
        {
            int n = Mathf.RoundToInt(Mathf.Lerp(12, 38, c)); EchoVitals.Instance?.Heal(n); EchoSfx.Play("heal", 0.6f); EchoStory.Fire("healed_once");
            var fx = EchoPixelFx.Play("heal", transform.position + Vector3.up * 0.05f, 4.2f);
            if (fx) fx.transform.SetParent(transform, true);
            Debug.Log("[Magic] heal +" + n);
            if (EchoPet.Instance) EchoPet.Instance.Refresh();
        }

        void Begin()
        {
            Charging = true; t = 0; frozen = false; pl.Busy = true; pl.SlowMove = true;
            var d = AimDir(); pl.Aim(transform.position + d, "cast_", 0f);
            EchoSfx.Play("charge", 0.35f); orb = Make("charge-orb", EchoFx.Disc, 71); ring = Make("aim-ring", EchoFx.Ring, 40); ring.transform.rotation = Quaternion.Euler(90, 0, 0);
            string fx = Form == 3 ? "fire-charge" : Form == 4 ? "wind-charge" : Form == 5 ? "heal-charge" : "water-orb";
            chargeFx = EchoPixelFx.Attach(orb.gameObject, fx, 2f, true, false, Form < 3 ? 24f : 0f, Form < 3, 71);
        }

        SpriteRenderer Make(string n, Sprite s, int order)
        {
            var o = new GameObject(n); var r = o.AddComponent<SpriteRenderer>(); r.sprite = s; r.sharedMaterial = EchoFx.Glow; r.sortingOrder = order;
            if (n == "charge-orb") o.AddComponent<EchoBillboard>();
            return r;
        }

        IEnumerator Release(float c)
        {
            Charging = false; pl.SlowMove = false; if (orb) Destroy(orb.gameObject); if (ring) Destroy(ring.gameObject);
            if (an) an.speed = 1;
            yield return new WaitForSeconds(ReleaseAt - Mathf.Min(t, WindUp));
            var d = AimDir(); pl.Aim(transform.position + d, "cast_", -1f);
            var flat = aimAt - transform.position; flat.y = 0;
            EchoStory.Fire("first_magic"); EchoSfx.Play("cast", 0.6f, 1.2f - c * 0.3f);
            if (Form == 5) Heal(c); else EchoOrb.Launch(transform.position + Vector3.up * 1.1f + d * 0.8f, d, c, Mathf.Max(3f, flat.magnitude - 0.8f), Form);
            EchoCamera.Punch(0.01f + c * 0.03f, 0.01f + c * 0.05f);
            yield return new WaitForSeconds(ClipLen - ReleaseAt);
            pl.Busy = false;
        }
    }
}
