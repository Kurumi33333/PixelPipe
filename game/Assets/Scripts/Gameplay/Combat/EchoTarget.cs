using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>A hittable training stump: takes damage from EchoSkill, wobbles and squashes, pops a floating damage number, and when its HP is gone
    /// it sinks away and returns after a few seconds. First consumer of the skill-presentation hit event.</summary>
    public class EchoTarget : MonoBehaviour, IFeedbackTarget
    {
        public bool IsLivingTarget => visual != null;
        public static readonly System.Collections.Generic.List<EchoTarget> All = new();
        public int maxHp = 60; public float respawn = 5f; float wetUntil; ParticleSystem drips; public bool Wet => Time.time < wetUntil;
        public bool showBar; public float barHeight = 2.4f;                       // enemies show a small HP label above the head
        public System.Action<int, Vector3> onHit;                                  // damage + incoming direction, for stagger/knockback
        TextMesh barText;
        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }
        float burnUntil, nextTick; ParticleSystem flames; public bool Burning => Time.time < burnUntil;
        void Update()
        {
            if (Burning)
            {
                if (!flames) flames = EchoFx.Emitter(transform, Vector3.up * 0.9f, new Color(1f, 0.55f, 0.15f, 0.95f), 14, 0.7f, 0.5f, 0.32f, -0.4f, 0.25f, 40); if (!flames.isPlaying) flames.Play();
                if (Time.time >= nextTick && Hp > 0) { nextTick = Time.time + 0.5f; Hp -= 3; EchoDamageNumber.Show(transform.position + Vector3.up * 1.5f, "3", EchoDamageNumber.Style.Dot); if (Hp <= 0) StartCoroutine(Down()); }
            }
            else if (flames && flames.isPlaying) flames.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            if (Wet) { if (!drips) drips = EchoFx.Emitter(transform, Vector3.up * 1.2f, new Color(0.45f, 0.75f, 1f, 0.9f), 9, 0.9f, 0.25f, 0.13f, 0.9f, 0.45f, 70); if (!drips.isPlaying) drips.Play(); }
            else if (drips && drips.isPlaying) drips.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            if (stars && !Stunned) Destroy(stars.gameObject);
            UpdateBar();
        }
        public int Hp { get; private set; }
        /// <summary>Test hook: reset HP so each magic form starts from the same value.</summary>
        public void SetHp(int hp) { Hp = Mathf.Clamp(hp, 0, maxHp); UpdateBar(); } bool busy; Vector3 baseScale, basePos; static Font font; static Material numMat;
        public Transform visual; public System.Action onDown, onRespawn;   // moving things (enemies) wobble/sink a child sprite instead of themselves
        Transform V => visual ? visual : transform;

        static bool fontWarm;
        /// <summary>Rasterise the damage-number / popup glyphs once, so the first hit does not stall on dynamic-font atlas growth.</summary>
        static void WarmFont()
        {
            var f = EchoFont.Source; if (fontWarm || !f) return; fontWarm = true;
            const string chars = "0123456789/ +-蒸汽！烫共鸣连锁烈焰蔓延击闪避弹开毒";
            f.RequestCharactersInTexture(chars, 48); f.RequestCharactersInTexture(chars, 24);
        }

        void Awake() { Hp = maxHp; baseScale = transform.localScale; basePos = transform.position; WarmFont(); }
        /// <summary>Wobble and sink this child instead of the root (the root is moved by an AI).</summary>
        public void Bind(Transform v) { visual = v; baseScale = v.localScale; }
        public void Dry() { wetUntil = 0; }
        public void Popup(string text, Color c) { Number(text, c); }

        /// <summary>Returns true when the hit landed. Water leaves the target wet for 8 s (wet targets take 25% more).
        /// `tier` picks the feel preset (0 chip, 1 normal, 2 crit / reaction), see EchoFeel.</summary>
        public bool Hit(int dmg, Vector3 dir, bool water = false, int tier = 1, bool crit = false)
        {
            if (Hp <= 0 || Realtime()) return false;
            if (crit) tier = 2;
            if (Wet) dmg = Mathf.RoundToInt(dmg * 1.25f); if (water) { wetUntil = Time.time + 8f; burnUntil = 0; }
            Debug.Log($"[Skill] hit {name} for {dmg}, hp {Hp - dmg}/{maxHp}"); EchoSfx.Play(water ? "splash" : "hit", 0.55f); Hp -= dmg;
            if (!EchoBattle.Active) StartCoroutine(Wobble(dir));
            EchoDamageNumber.Show(transform.position + Vector3.up * (crit ? 2.0f : 1.6f), dmg.ToString(), crit ? EchoDamageNumber.Style.Crit : EchoDamageNumber.Style.Hit);
            if (crit && Hp > 0) Stun(EchoCombat.StunSeconds);
            if (!EchoBattle.Active) EchoFeel.Hit(transform.position + Vector3.up * 1.0f, tier, dir, visual ? visual : transform);   // flash, knockback, camera, sparks, audio, hit-stop all through the hub
            EnsureBar(); onHit?.Invoke(dmg, dir); UpdateBar();
            if (Hp <= 0) StartCoroutine(Down());
            return true;
        }

        /// <summary>Turn-based battle (§572): a real-time blow on a hostile creature starts a battle (hero first) instead of hurting it.</summary>
        bool Realtime()
        {
            if (EchoBattle.Allow) return false;
            var m = GetComponent<EchoMob>();
            if (m && m.kind != EchoMob.Kind.Critter) { EchoBattle.Ambush(m); return true; }
            return false;
        }

        float stunUntil; EchoPixelFx stars;
        /// <summary>Dazed by a crit: stars circle the head and the owner (EchoEnemy / EchoMob) holds still while it lasts.</summary>
        public bool Stunned => Time.time < stunUntil && Hp > 0;
        public void Stun(float seconds)
        {
            stunUntil = Mathf.Max(stunUntil, Time.time + seconds);
            if (!stars) { stars = EchoPixelFx.Play("status-stunned", transform.position + Vector3.up * (barHeight - 0.5f), 1.3f, true); if (stars) stars.transform.SetParent(transform, true); }
        }

        /// <summary>Set HP before the first hit (Awake already filled Hp from the default maxHp).</summary>
        public void Configure(int hp, bool bar, float barH) { maxHp = hp; Hp = hp; showBar = bar; barHeight = barH; UpdateBar(); }

        void EnsureBar()
        {
            if (!showBar || barText) return;
            Debug.Log($"[Bar] create on {name} hp={Hp}/{maxHp}");
            var o = new GameObject("hpbar"); o.transform.SetParent(transform, false); o.transform.localPosition = new Vector3(0f, barHeight, -0.6f);   // toward the camera, above the head
            o.AddComponent<EchoBillboard>();
            var f = EchoFont.Source;   // the bundled 12 px pixel font (always picked up, even if the HUD bound after the first hit)
            if (f != font) { font = f; numMat = null; }   // numMat caches the font atlas texture, so it has to be rebuilt with the font
            if (!numMat || numMat.mainTexture != font.material.mainTexture) numMat = new Material(EchoDamageNumber.TextShader) { mainTexture = font.material.mainTexture };
            barShadow = AddText(o.transform, new Color(0.08f, 0.06f, 0.05f, 0.9f), 0.025f, 199);
            barText = AddText(o.transform, Color.white, 0f, 200);
            UpdateBar();
        }

        TextMesh barShadow;
        TextMesh AddText(Transform p, Color c, float off, int order)
        {
            var g = new GameObject("t"); g.transform.SetParent(p, false); g.transform.localPosition = new Vector3(off, -off, order == 200 ? 0f : 0.01f);
            var tm = g.AddComponent<TextMesh>();
            tm.font = font; tm.fontSize = 24; tm.characterSize = 0.2f; tm.anchor = TextAnchor.LowerCenter; tm.alignment = TextAlignment.Center; tm.color = c;
            g.GetComponent<MeshRenderer>().sharedMaterial = numMat; g.GetComponent<MeshRenderer>().sortingOrder = order;
            return tm;
        }

        void UpdateBar()
        {
            if (!barText) return;
            float frac = Mathf.Clamp01((float)Hp / maxHp);
            string t = $"{Hp} / {maxHp}";
            barText.text = t; if (barShadow) barShadow.text = t;
            barText.color = Color.Lerp(new Color(1f, 0.55f, 0.45f), new Color(0.72f, 1f, 0.62f), frac);
            bool show = false;   // the nameplate's bar already shows HP; a floating "4 / 22" on top of it is noise
            barText.gameObject.SetActive(show); if (barShadow) barShadow.gameObject.SetActive(show);
        }

        /// <summary>Fire magic (handbook 212): a wet target flashes to steam (x1.5, dries, scalds its neighbours); a dry one takes the hit and burns for 4 s.</summary>
        public void Fire(int dmg, Vector3 dir)
        {
            if (Hp <= 0 || Realtime()) return;
            var vis = visual ? visual : transform;
            var sr = vis.GetComponent<SpriteRenderer>() ?? vis.GetComponentInChildren<SpriteRenderer>();
            if (Wet)
            {
                Dry(); var at = transform.position + Vector3.up * 1.0f; EchoSfx.Play("hiss", 0.7f); EchoFx.Burst(at, new Color(0.9f, 0.93f, 1f, 0.8f), 28, 1.6f, 0.7f, 1.1f, -0.2f, 1f);
                Popup("蒸汽！", new Color(0.85f, 0.92f, 1f)); Hit(Mathf.RoundToInt(dmg * 1.5f), dir, false, 2);
                if (sr) EchoFeedbackHub.Hurt(sr, dir, 2, true);
                Debug.Log("[Resonance] steam on " + name); EchoStory.Fire("steam_burst");
                foreach (var o in All.ToArray()) if (o != this && o.Hp > 0 && Vector3.Distance(o.transform.position, transform.position) < 3f) { o.Hit(dmg / 2, dir); o.Popup("烫", new Color(1f, 0.8f, 0.6f)); }
                return;
            }
            Hit(dmg, dir);
            if (sr) EchoFeedbackHub.Hurt(sr, dir, 2, false);
            burnUntil = Time.time + 4f; Debug.Log("[Magic] ignite " + name);
        }

        /// <summary>Wind magic: damage and a shove; a burning target is fanned into a blaze that jumps to everything within 4.5 m.</summary>
        public void Gust(int dmg, Vector3 dir)
        {
            if (Hp <= 0 || Realtime()) return; bool b = Burning; Hit(dmg, dir, false, b ? 2 : 1); Shove(dir * 1.4f);
            if (!b) return;
            burnUntil = Time.time + 5f; Popup("烈焰蔓延！", new Color(1f, 0.6f, 0.25f)); EchoSfx.Play("chain", 0.6f); Debug.Log("[Resonance] blaze chain from " + name); EchoStory.Fire("blaze_chain");
            foreach (var o in All.ToArray()) if (o != this && o.Hp > 0 && Vector3.Distance(o.transform.position, transform.position) < 4.5f) { o.Hit(dmg / 2, dir); o.burnUntil = Time.time + 5f; }
        }

        public void Shove(Vector3 d) { if (!visual) return; var p = transform.position + d; if (EchoTerrain.CanStep(transform.position, p)) { p.y = EchoTerrain.Height(p.x, p.z); transform.position = p; } }

        IEnumerator Wobble(Vector3 dir)
        {
            var v = V; bool self = !visual;
            for (float t = 0; t < 0.25f; t += Time.unscaledDeltaTime)
            {
                float k = 1 - t / 0.25f, s = Mathf.Sin(t * 60f) * k;
                if (self) transform.position = basePos + dir * (0.12f * s); else v.localPosition = dir * (0.12f * s);
                v.localScale = new Vector3(baseScale.x * (1 + 0.08f * k), baseScale.y * (1 - 0.1f * k), baseScale.z * (1 + 0.08f * k));
                yield return null;
            }
            if (Hp > 0) { if (self) transform.position = basePos; else v.localPosition = Vector3.zero; v.localScale = baseScale; }
        }

        /// <summary>Words and reaction popups ride the shared number look (EchoDamageNumber, §517).</summary>
        void Number(string text, Color col, EchoDamageNumber.Style style = EchoDamageNumber.Style.Info) => EchoDamageNumber.Show(transform.position + Vector3.up * 1.6f, text, style, col);

        IEnumerator Down()
        {
            busy = true; onDown?.Invoke();
            if (!name.StartsWith("训练桩")) { EchoQuest.Progress(name); UnityEngine.Debug.Log($"[QUEST] progress species={name} status={EchoQuest.Status}"); }
            if (EchoTeam.DeployedPet && EchoGrowth.AwardOnce(GetInstanceID(), EchoTeam.ActiveIndex, 12))
            {
                var pet = EchoTeam.Active; if (pet != null) UnityEngine.Debug.Log($"[GROWTH] target={name} exp+12 pet={pet.species} lv={pet.level} exp={pet.exp} hp={pet.curHp}");
            }
            EchoSfx.Play("vanish", 0.5f); var v = V;
            if (!GetComponent<EchoMob>()) EchoPixelFx.Play("poof", transform.position, 2.6f);   // mobs bring their own (mob-poof)
            for (float t = 0; t < 0.35f; t += Time.unscaledDeltaTime) { v.localScale = baseScale * (1 - t / 0.35f * 0.9f); yield return null; }
            yield return new WaitForSeconds(respawn);
            Hp = maxHp; if (!visual) transform.position = basePos; onRespawn?.Invoke(); UpdateBar();
            for (float t = 0; t < 0.3f; t += Time.deltaTime) { v.localScale = baseScale * Mathf.Lerp(0.1f, 1, t / 0.3f); yield return null; }
            v.localScale = baseScale; busy = false;
        }
    }
}
