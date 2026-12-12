using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>The punch (F): the approved attack clip drives damage on its hit frame. A straight thrust streak leaves the fist (pixelfx
    /// melee/thrust) and each struck target takes a blunt impact (impacts/blunt-hit); the old sword slash is gone, the hero is unarmed.
    /// Damage rolls through EchoCombat (crit, combo); the third punch of a chain is a sure crit; a punch that meets nothing is a whiff
    /// with no camera kick and no hit-stop (handbook §517).</summary>
    public class EchoSkill : MonoBehaviour
    {
        public const float FrameSec = 0.09f;
        public const int Frames = 8, HitFrame = 4;
        const float ContactSeconds = 0.06f, ChainWindow = 1.4f;
        public bool Casting => pl && pl.Busy;
        EchoPlayer pl; int chain; float chainUntil;

        void Start() { pl = GetComponent<EchoPlayer>(); }

        void Update()
        {
            var water = GetComponent<EchoFreeMagic>();
            if (!Casting && !(water && water.Charging) && !EchoPlayer.Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue && Input.GetKeyDown(KeyCode.F)) Cast();
        }

        public void Cast() { if (!Casting) StartCoroutine(Punch()); }

        IEnumerator Punch()
        {
            pl.Busy = true; string f = pl.Facing; pl.PlayClip("attack_" + f);
            var dir = f == "e" ? Vector3.right : f == "w" ? Vector3.left : f == "n" ? Vector3.forward : Vector3.back;
            if (Time.time > chainUntil) chain = 0;
            chain++; bool finisher = chain >= 3; if (finisher) chain = 0;
            chainUntil = Time.time + Frames * FrameSec + ChainWindow;
            yield return new WaitForSeconds(HitFrame * FrameSec - ContactSeconds);
            var fx = EchoPixelFx.Play("punch-thrust", transform.position + Vector3.up * 1.25f + dir * 1.9f, finisher ? 3.3f : 2.7f, null, false, 0f, true);
            if (fx) fx.FaceDirection(dir);
            EchoSfx.Play("whoosh", 0.45f, finisher ? 0.9f : 1.25f);
            yield return new WaitForSeconds(ContactSeconds);
            int landed = 0; bool anyCrit = false;
            foreach (var tg in FindObjectsByType<EchoTarget>(FindObjectsSortMode.None))
            {
                var d = tg.transform.position - transform.position; d.y = 0;
                if (d.magnitude >= 2.6f || Vector3.Dot(d.normalized, dir) <= 0.4f || tg.Hp <= 0) continue;
                int dmg = EchoCombat.Roll(Random.Range(14, 24), tg, out bool crit, finisher);
                if (!tg.Hit(dmg, dir, false, crit ? 2 : 1, crit)) continue;
                landed++; anyCrit |= crit;
                EchoCombat.Land(tg.transform.position + Vector3.up * 1.6f, crit);
                var mob = tg.GetComponent<EchoMob>(); if (mob) mob.Provoke();
            }
            landed += EchoMob.StrikeAnimals(transform.position, 2.6f, dir, 0.4f);   // a punch strikes an animal in reach too
            if (landed > 0)
            {
                EchoSfx.Play("slash", anyCrit ? 0.8f : 0.6f, anyCrit ? 0.8f : 1f);
            }
            yield return new WaitForSeconds((Frames - HitFrame) * FrameSec);
            pl.Busy = false;
        }
    }
}
