using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Free-form water magic. Attach to the player: hold LMB to build amount, hold RMB alongside it to compress, then release LMB to cast.
    /// The mana / water bars are the page Assets/UI2/Resources/EchoUi/Magic.uxml on the shared Echo.uss skin (UI Toolkit, no IMGUI).</summary>
    public sealed class EchoFreeMagic : MonoBehaviour
    {
        public const float ChargeSeconds = 1.2f;
        public const float MaxMana = 100f;
        public const float ManaRegenPerSecond = 8f;
        public static bool DebugLog = true;
        static int nextShotId;

        public float Mana { get; private set; } = MaxMana;
        public float MagicAmount { get; private set; }
        public float Compression { get; private set; }
        public bool Charging { get; private set; }

        EchoPlayer player;
        Animator animator;
        Coroutine recovery;
        float windupTime;
        bool windupHeld, ownsBody;
        SpriteRenderer chargeOrb;
        EchoPixelFx chargeFx;
        Vector3 aimPoint;
        VisualElement view, chargeBlock;
        Label manaText, chargeText;
        VisualElement manaFill, waterFill, pressureFill;

        enum Form { Wave, Orb, Bolt }

        public static void Bootstrap()
        {
            var pl = Object.FindFirstObjectByType<EchoPlayer>();
            if (pl && !pl.GetComponent<EchoFreeMagic>()) pl.gameObject.AddComponent<EchoFreeMagic>();
        }

        void Awake() { player = GetComponent<EchoPlayer>(); animator = GetComponentInChildren<Animator>(); }
        void OnDisable() { CancelCharge(); EchoUi.Show(view, false); }

        void Update()
        {
            return;
        }

        void UnusedLegacyUpdate()
        {
            Mana = Mathf.Min(MaxMana, Mana + ManaRegenPerSecond * Time.deltaTime);
            bool canInput = player && (!player.Busy || Charging) && EchoMagic.Form < 3 && !EchoPlayer.Locked && !EchoHud.MenuOpen && !EchoHud.InDialogue;
            if (!Charging)
            {
                if (canInput && !EchoWorldState.UiBlocked && Input.GetMouseButtonDown(0)) BeginCharge();
                return;
            }

            if (!canInput) { CancelCharge(); return; }
            if (Input.GetMouseButton(0)) MagicAmount = Mathf.Min(1f, MagicAmount + Time.deltaTime / ChargeSeconds);
            if (Input.GetMouseButton(1))
            {
                Compression = Mathf.Min(1f, Compression + Time.deltaTime / ChargeSeconds);
                Mana = Mathf.Max(0f, Mana - 4f * Time.deltaTime);
            }
            UpdateAim();
            player.Aim(transform.position + AimDirection(), "cast_", windupHeld ? EchoMagic.WindUp / EchoMagic.ClipLen : -1f);
            windupTime += Time.deltaTime;
            if (!windupHeld && windupTime >= EchoMagic.WindUp) { windupHeld = true; if (animator) animator.speed = 0f; }
            if (chargeOrb)
            {
                chargeOrb.transform.position = transform.position + Vector3.up * 1.05f + AimDirection() * 0.55f;
                if (chargeFx)
                    chargeFx.SetHeight(0.7f + MagicAmount * 1.5f + Compression * 0.8f);
                else
                {
                    chargeOrb.transform.localScale = Vector3.one * (0.18f + MagicAmount * 0.55f + Compression * 0.35f);
                    chargeOrb.color = Color.Lerp(new Color(0.35f, 0.85f, 1f, 0.9f), new Color(0.08f, 0.45f, 1f, 1f), Compression);
                }
            }
            if (Input.GetMouseButtonUp(0)) EndCharge();
        }

        void BeginCharge()
        {
            Charging = true; MagicAmount = 0f; Compression = 0f;
            ownsBody = true; windupHeld = false; windupTime = 0f;
            player.Busy = true; player.SlowMove = true;
            if (animator) animator.speed = 1f;
            var orb = new GameObject("FreeMagicChargeOrb");
            chargeOrb = orb.AddComponent<SpriteRenderer>();
            chargeOrb.sprite = EchoFx.Disc; chargeOrb.sharedMaterial = EchoFx.Glow; chargeOrb.sortingOrder = 72;
            chargeFx = EchoPixelFx.Attach(orb, "water-orb", 1f, true, false, 24f, true, 72);
            if (chargeFx == null) orb.AddComponent<EchoBillboard>();
            UpdateAim();
            player.Aim(transform.position + AimDirection(), "cast_", 0f);
        }

        void EndCharge()
        {
            Charging = false;
            if (chargeOrb) Destroy(chargeOrb.gameObject);
            chargeOrb = null;
            float cost = ManaCost(MagicAmount, Compression);
            if (Mana + 0.0001f < cost)
            {
                Mana = Mathf.Max(0f, Mana);
                var nearest = NearestTarget(transform.position);
                if (nearest) nearest.Popup("法力不足", new Color(0.55f, 0.85f, 1f));
                Debug.Log($"[FREEMAGIC] insufficient mana={Mana:F1} cost={cost:F1}");
                CancelCharge();
                return;
            }
            Mana -= cost;
            Form form = SelectForm(MagicAmount, Compression);
            Vector3 dir = AimDirection();
            SpawnProjectile(form, dir, MagicAmount, Compression);
            recovery = StartCoroutine(RecoverCast());
            if (DebugLog) Debug.Log($"[CAST] form={form.ToString().ToLowerInvariant()} origin={transform.position} dir={dir}");
            Debug.Log($"[FREEMAGIC] cast amount={MagicAmount:F2} compression={Compression:F2} form={form.ToString().ToLowerInvariant()} cost={cost:F1}");
            MagicAmount = Compression = 0f;
        }

        public static float ManaCost(float amount, float compression) => 12f + Mathf.Clamp01(amount) * 18f + Mathf.Clamp01(compression) * 20f;
        public static string FormFor(float amount, float compression) => SelectForm(amount, compression).ToString().ToLowerInvariant();
        static Form SelectForm(float amount, float compression)
        {
            if (amount >= 0.75f && compression >= 0.7f) return Form.Bolt;
            if (amount <= 0.34f && compression <= 0.34f) return Form.Wave;
            return Form.Orb;
        }

        void UpdateAim()
        {
            var cam = Camera.main;
            if (!cam) { aimPoint = transform.position + transform.forward * 8f; return; }
            Plane plane = new Plane(Vector3.up, transform.position);
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            if (plane.Raycast(ray, out float distance)) aimPoint = ray.GetPoint(distance);
        }
        Vector3 AimDirection()
        {
            Vector3 d = aimPoint - transform.position; d.y = 0f;
            return d.sqrMagnitude > 0.001f ? d.normalized : Vector3.right;
        }

        static EchoTarget NearestTarget(Vector3 at)
        {
            EchoTarget best = null; float bestDistance = float.MaxValue;
            foreach (var target in EchoTarget.All)
            {
                if (!target || target.Hp <= 0) continue;
                float d = (target.transform.position - at).sqrMagnitude;
                if (d < bestDistance) { best = target; bestDistance = d; }
            }
            return best;
        }

        /// <summary>Test hook: fire one form without input, used by the automated magic check.</summary>
        public string TestCast(float amount, float compression, Vector3 direction)
        {
            var form = SelectForm(amount, compression);
            SpawnProjectile(form, direction.normalized, amount, compression);
            return form.ToString();
        }

        /// <summary>Test hook: hold a charge at the given amount without input (screenshot run).</summary>
        public void TestCharge(float amount, float compression) { if (!Charging) BeginCharge(); MagicAmount = amount; Compression = compression; }
        public void TestReleaseCharge() { CancelCharge(); }

        void CancelCharge()
        {
            Charging = false;
            if (chargeOrb) Destroy(chargeOrb.gameObject);
            chargeOrb = null; chargeFx = null; MagicAmount = Compression = 0f;
            if (recovery != null) { StopCoroutine(recovery); recovery = null; }
            ReleaseBody();
        }

        System.Collections.IEnumerator RecoverCast()
        {
            if (animator) animator.speed = 1f;
            player.Aim(transform.position + AimDirection(), "cast_", EchoMagic.WindUp / EchoMagic.ClipLen);
            yield return new WaitForSeconds(EchoMagic.ClipLen - EchoMagic.WindUp);
            ReleaseBody(); recovery = null;
        }

        void ReleaseBody()
        {
            if (!ownsBody) return;
            ownsBody = false; player.Busy = false; player.SlowMove = false;
            if (animator) animator.speed = 1f;
        }

        void SpawnProjectile(Form form, Vector3 direction, float amount, float compression)
        {
            float radius = form == Form.Wave ? 2.6f : form == Form.Orb ? 1.2f : 0.5f;
            float speed = form == Form.Wave ? 6f : form == Form.Orb ? 10f : 22f;
            int damage = form == Form.Wave ? 8 : form == Form.Orb ? 14 : 26;
            float splash = form == Form.Orb ? 1.6f : 0f;
            var go = new GameObject("FreeWater" + form);
            go.transform.position = transform.position + Vector3.up * 0.8f + direction * 0.7f;
            var visual = new GameObject("Visual"); visual.transform.SetParent(go.transform, false);
            visual.AddComponent<SpriteRenderer>();
            EchoPixelFx fx = null;
            if (form == Form.Wave)
            {
                visual.transform.localPosition = Vector3.down * 0.8f;
                fx = EchoPixelFx.Attach(visual, "wave-crash", radius * 1.6f, false, direction.x < 0f);
            }
            else if (form == Form.Orb)
                fx = EchoPixelFx.Attach(visual, "water-orb", radius * 2.6f, true, false, 24f, true, 70);
            else
            {
                fx = EchoPixelFx.Attach(visual, "water-jet", 4.2f, true, false, 0f, false, 70);
                if (fx) fx.FaceDirection(direction);
            }
            if (fx == null)
            {
                var renderer = visual.GetComponent<SpriteRenderer>(); renderer.sprite = EchoFx.Disc; renderer.sharedMaterial = EchoFx.Glow;
                renderer.sortingOrder = 70; renderer.color = Color.Lerp(new Color(0.45f, 0.9f, 1f), new Color(0.05f, 0.35f, 1f), compression);
                visual.transform.localScale = Vector3.one * radius * 0.55f;
                visual.AddComponent<EchoBillboard>();
            }
            var shot = go.AddComponent<EchoFreeWaterShot>();
            shot.Init(direction, speed, radius, damage, splash, (int)form, ++nextShotId);
        }

        void Start() { BuildView(); }

        /// <summary>The mana and water bars, mounted once on the player: they borrow the HUD's PanelSettings (same canvas, same
        /// EchoTheme) and import Echo.uss, so the bars are the same vector bars as the rest of the UI.</summary>
        void BuildView()
        {
            if (view != null) return;
            view = EchoUi.Mount(this, "EchoUi/Magic");
            if (view == null) return;
            chargeBlock = view.Q("charge");
            chargeText = view.Q<Label>("charge-text");
            manaText = view.Q<Label>("mana-text");
            manaFill = view.Q("mana-fill"); waterFill = view.Q("water-fill"); pressureFill = view.Q("pressure-fill");
            EchoUi.Show(view, false);
        }

        /// <summary>Same rule as the old IMGUI bars: nothing at full mana while idle, otherwise the mana bar, plus the charge and
        /// pressure bars while a cast is being built.</summary>
        void LateUpdate()
        {
            if (view == null || manaText == null) return;
            bool on = EchoHud.Visible && !EchoBattle.Active && !EchoHud.MenuOpen && !EchoHud.InDialogue && !EchoCapture.IsOpen && !EchoShopkeeper.IsOpen && (Charging || Mana < MaxMana);
            EchoUi.Show(view, on);
            if (!on) return;
            EchoUi.Fill(manaFill, Mana / MaxMana);
            manaText.text = $"法力 {Mana:F0}/{MaxMana:F0}";
            EchoUi.Show(chargeBlock, Charging);
            if (!Charging) return;
            EchoUi.Fill(waterFill, MagicAmount);
            EchoUi.Fill(pressureFill, Compression);
            chargeText.text = $"蓄水 {MagicAmount:P0}   压缩 {Compression:P0}";
        }
    }

    /// <summary>Geometric per-target water projectile hit detection.</summary>
    public sealed class EchoFreeWaterShot : MonoBehaviour
    {
        enum Shape { Wave, Orb, Bolt }
        Vector3 direction, previous;
        float speed, radius, splashRadius, life = 3f;
        int damage, shotId;
        Shape shape;
        readonly HashSet<EchoTarget> hit = new HashSet<EchoTarget>();

        public void Init(Vector3 dir, float travelSpeed, float hitRadius, int hitDamage, float splash, int form, int id)
        {
            direction = dir.sqrMagnitude > 0f ? dir.normalized : Vector3.right;
            speed = travelSpeed; radius = hitRadius; damage = hitDamage;
            splashRadius = splash; shape = (Shape)form; previous = transform.position; shotId = id;
        }

        void Update()
        {
            return;
        }

        void UnusedLegacyUpdate()
        {
            float step = speed * Time.deltaTime;
            Vector3 next = transform.position + direction * step;
            switch (shape)
            {
                case Shape.Wave: DetectWave(next); break;
                case Shape.Orb: DetectSwept(next, radius); break;
                case Shape.Bolt: DetectSwept(next, 0.5f); break;
            }
            transform.position = next; previous = next;
            life -= Time.deltaTime;
            if (life <= 0f) Destroy(gameObject);
        }

        void DetectWave(Vector3 next)
        {
            Vector3 origin = previous; origin.y = 0f;
            Vector3 forward = direction; forward.y = 0f;
            foreach (var target in EchoTarget.All)
            {
                if (!target || target.Hp <= 0 || hit.Contains(target)) continue;
                Vector3 offset = target.transform.position - origin; offset.y = 0f;
                if (offset.sqrMagnitude <= radius * radius &&
                    (offset.sqrMagnitude < 0.0001f || Vector3.Angle(forward, offset) <= 35f))
                    Damage(target, damage, 1);
            }
        }

        void DetectSwept(Vector3 next, float sweepRadius)
        {
            foreach (var target in EchoTarget.All)
            {
                if (!target || target.Hp <= 0 || hit.Contains(target)) continue;
                Vector3 point = target.transform.position + Vector3.up * 0.8f;
                if (DistanceToSegment(point, previous, next) <= sweepRadius)
                    Damage(target, damage, shape == Shape.Orb ? 2 : 2);
            }
        }

        static float DistanceToSegment(Vector3 point, Vector3 start, Vector3 end)
        {
            Vector3 segment = end - start;
            float t = segment.sqrMagnitude > 0f ? Mathf.Clamp01(Vector3.Dot(point - start, segment) / segment.sqrMagnitude) : 0f;
            return Vector3.Distance(point, start + segment * t);
        }

        void Damage(EchoTarget target, int amount, int tier)
        {
            if (!target || hit.Contains(target)) return;
            hit.Add(target);
            target.Hit(amount, direction, false, tier);
            if (shape != Shape.Wave)
                EchoPixelFx.Play("splash", target.transform.position + Vector3.up * 0.6f, shape == Shape.Orb ? 3.4f : 2.2f);
            if (splashRadius > 0f)
            {
                foreach (var nearby in EchoTarget.All)
                {
                    if (!nearby || nearby == target || nearby.Hp <= 0 || hit.Contains(nearby)) continue;
                    Vector3 delta = nearby.transform.position - target.transform.position; delta.y = 0f;
                    if (delta.sqrMagnitude <= splashRadius * splashRadius)
                    {
                        hit.Add(nearby);
                        nearby.Hit(7, direction, false, 1);
                    }
                }
            }
        }
    }
}
