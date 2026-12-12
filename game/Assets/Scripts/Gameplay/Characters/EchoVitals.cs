using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>The player's HP (handbook §207): enemy hits cost HP, flash red, shove back and play the hurt clip; HP trickles back out of combat;
    /// at zero the player is carried back to the village square. Drawn as a small bar with IMGUI until the HUD gets a proper one.</summary>
    public class EchoVitals : MonoBehaviour
    {
        public static EchoVitals Instance { get; private set; }
        public int Max = 100; public int Hp { get; private set; } = 100;
        public static int Hits;   // total hits taken (capture-run logging)
        EchoPlayer pl; SpriteRenderer sr; float invuln, hitFlashUntil, lastHit = -99, regen; Texture2D px; GUIStyle label;

        void Awake() { Instance = this; Hp = Max; }
        void Start() { pl = GetComponent<EchoPlayer>(); sr = GetComponentInChildren<SpriteRenderer>(); px = new Texture2D(1, 1); px.SetPixel(0, 0, Color.white); px.Apply(); }

        public void Heal(int n)
        {
            if (Hp <= 0) return; int before = Hp; Hp = Mathf.Min(Max, Hp + n); lastHit = Time.time - 3f;
            if (Hp > before) EchoDamageNumber.Show(transform.position + Vector3.up * 2.4f, "+" + (Hp - before), EchoDamageNumber.Style.Heal);
        }

        float poisonUntil, poisonTick, dodgeShown;
        public bool Poisoned => Time.time < poisonUntil && Hp > 0;
        /// <summary>Spores: 2 damage a second for `seconds`, the sprite tinted sickly green meanwhile. Never the killing blow.</summary>
        public void Poison(float seconds)
        {
            if (Hp <= 0) return;
            if (!Poisoned) { poisonTick = Time.time + 1f; EchoDamageNumber.Show(transform.position + Vector3.up * 2.4f, "中毒", EchoDamageNumber.Style.Info, new Color(0.6f, 1f, 0.5f)); }
            poisonUntil = Time.time + seconds;
        }
        public void Invulnerable(float seconds) { invuln = Mathf.Max(invuln, Time.time + seconds); }

        /// <summary>`fx` is the pixelfx sheet drawn on the body for this kind of blow (blunt-hit, claw-swipe, curse). Returns true when it landed.</summary>
        public static bool Allow;   // turn-based battle (§572): only EchoBattle.Strike may hurt the hero, real-time contact damage is retired
        public bool Strike(int dmg, Vector3 from, string fx) { invuln = 0f; Allow = true; bool r = TakeHit(dmg, from, fx); Allow = false; return r; }
        public bool TakeHit(int dmg, Vector3 from, string fx = "blunt-hit")
        {
            if (Hp <= 0 || !Allow) return false;
            if (Time.time < invuln)
            {
                // a blow that meets the invulnerable frames of the roll is a dodge, and says so (once per roll)
                if (pl && pl.Dashing && Time.time > dodgeShown) { dodgeShown = Time.time + 0.5f; EchoDamageNumber.Show(transform.position + Vector3.up * 2.3f, "闪避", EchoDamageNumber.Style.Info, new Color(0.7f, 0.95f, 1f)); EchoSfx.Play("whoosh", 0.35f, 1.6f); }
                return false;
            }
            var chest = transform.position + Vector3.up * 1.0f;
            EchoDamageNumber.Show(chest + Vector3.up * 1.2f, "-" + dmg, EchoDamageNumber.Style.Hurt);
            var toFoe = from - transform.position; toFoe.y = 0;
            if (!EchoBattle.Active) EchoPixelFx.Play(fx, fx == "blunt-hit" ? chest - Vector3.up * 0.45f : chest - Vector3.up * 0.9f, fx == "curse" ? 3.2f : 2.4f, null, toFoe.x > 0f);
            EchoCombat.Break();
            invuln = Time.time + 0.9f; hitFlashUntil = invuln; lastHit = Time.time; Hp = Mathf.Max(0, Hp - dmg); Hits++;
            Debug.Log($"[Combat] player hit for {dmg}, hp {Hp}/{Max}");
            EchoCamera.Punch(-0.01f, 0f); EchoImpulse.Shake(transform.position, 0.22f); EchoSfx.Play("hurt", 0.8f); EchoFeedbackHub.Hurt(sr, transform.position - from); StartCoroutine(Hurt(from));
            return true;
        }

        IEnumerator Hurt(Vector3 from)
        {
            var away = transform.position - from; away.y = 0; away = away.sqrMagnitude < 0.01f ? Vector3.back : away.normalized;
            if (pl) { pl.Busy = true; pl.PlayClip("hurt_" + pl.Facing); }
            for (float t = 0; t < 0.3f; t += Time.deltaTime)
            {
                var p = transform.position + away * (5f * (1 - t / 0.3f) * Time.deltaTime);
                if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; }
                yield return null;
            }
            if (sr) sr.color = Color.white;
            if (Hp <= 0) yield return Faint(); else if (pl) pl.Busy = false;
        }

        IEnumerator Faint()
        {
            Debug.Log("[Combat] player fainted, back to the square");
            poisonUntil = 0; EchoCombat.Break();
            // the body fades while its light rises (pixelfx spawn/soul-rise), then the hero wakes on the square in a healing glow
            EchoPixelFx.Play("soul-rise", transform.position, 4.6f); EchoSfx.Play("vanish", 0.6f, 0.8f);
            for (float t = 0; t < 1.5f; t += Time.deltaTime) { if (sr) sr.color = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - t / 0.9f)); yield return null; }
            float sx = 1.5f * EchoTerraceScene.MapScale, sz = -7f * EchoTerraceScene.MapScale;
            transform.position = new Vector3(sx, EchoTerrain.Height(sx, sz), sz); Hp = Max; invuln = Time.time + 2f; hitFlashUntil = invuln; lastHit = Time.time - 1f;
            if (sr) sr.color = Color.white;
            var wake = EchoPixelFx.Play("heal", transform.position + Vector3.up * 0.05f, 4.2f);
            if (wake) { wake.transform.SetParent(transform, true); wake.Occlude(0.15f); }
            EchoSfx.Play("revive", 0.6f);
            if (pl) pl.Busy = false;
        }

        void Update()
        {
            if (Hp > 0 && Hp < Max && Time.time - lastHit > 6f) { regen += Time.deltaTime * 3f; if (regen >= 1) { Hp = Mathf.Min(Max, Hp + (int)regen); regen = 0; } }
            if (Poisoned && Time.time >= poisonTick)
            {
                poisonTick = Time.time + 1f;
                if (Hp > 1) { Hp -= Mathf.Min(2, Hp - 1); EchoDamageNumber.Show(transform.position + Vector3.up * 2.2f, "-2", EchoDamageNumber.Style.Dot, new Color(0.6f, 1f, 0.5f)); }
            }
            if (sr && Poisoned && Time.time - lastHit > 0.3f && Time.time >= invuln) sr.color = Color.Lerp(Color.white, new Color(0.62f, 1f, 0.55f), 0.55f + 0.3f * Mathf.Sin(Time.time * 6f));
            else if (sr && Time.time < hitFlashUntil && Hp > 0 && Time.time - lastHit > 0.3f) sr.color = new Color(1, 1, 1, 0.55f + 0.45f * Mathf.Sin(Time.time * 30f));
            else if (sr && Hp > 0 && Time.time - lastHit > 0.3f && sr.color != Color.white && !(pl && pl.Dashing)) sr.color = Color.white;
        }
    }
}
