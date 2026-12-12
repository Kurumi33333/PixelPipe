using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Cancellable, unscaled cinematic resonance presentation. Combat and damage remain owned by EchoPet.</summary>
    public sealed class EchoResonanceCue : MonoBehaviour
    {
        const float ChargeSeconds = 0.72f, SyncSeconds = 0.62f, CollapseSeconds = 0.18f, AfterglowSeconds = 0.48f;
        const int MaxParticles = 40;
        static EchoResonanceCue active;
        readonly List<GameObject> owned = new List<GameObject>();
        readonly List<SpriteRenderer> outlines = new List<SpriteRenderer>(), halos = new List<SpriteRenderer>(), runes = new List<SpriteRenderer>();
        readonly List<LineRenderer> beams = new List<LineRenderer>();
        readonly List<EchoPet> pets = new List<EchoPet>();
        readonly List<Vector3> starts = new List<Vector3>(), anchors = new List<Vector3>(), originalScales = new List<Vector3>();
        readonly List<bool> originalFlips = new List<bool>();
        readonly List<Transform> poseOwners = new List<Transform>();
        readonly List<Coroutine> poseCoroutines = new List<Coroutine>();
        SpriteRenderer[] particles;
        Vector3[] particleFrom, particleControl;
        float[] particleAge, particleLife;
        SpriteRenderer impactSprite, hitFlash;
        bool running;
        Material additive;

        public static void Play(EchoTarget target, Vector3 dir, List<EchoPet> participants, bool simplified = false) => PlayLinkage(target, dir, participants, simplified);
        public static void PlayLinkage(EchoTarget target, Vector3 dir, List<EchoPet> participants, bool simplified = false)
        {
            if (!target || target.Hp <= 0 || (active && active.running)) return;
            var host = new GameObject("Echo Resonance Cue");
            active = host.AddComponent<EchoResonanceCue>(); active.running = true;
            active.StartCoroutine(active.Perform(target, dir, participants));
        }

        IEnumerator Perform(EchoTarget target, Vector3 dir, List<EchoPet> participants)
        {
            foreach (var pet in participants ?? new List<EchoPet>()) if (pet && !pets.Contains(pet)) pets.Add(pet);
            if (pets.Count == 0)
                foreach (var pet in FindObjectsByType<EchoPet>(FindObjectsSortMode.None))
                    if (pet && Vector3.Distance(pet.transform.position, target.transform.position) <= 12f) pets.Add(pet);
            Debug.Log($"[RES] participants={pets.Count}");
            if (pets.Count == 0) { Cleanup(); yield break; }
            Color cyan = new Color(0.55f, 0.9f, 1f, 1f);
            additive = EchoFx.Glow ? new Material(EchoFx.Glow) : new Material(Shader.Find("Sprites/Default"));
            particles = new SpriteRenderer[MaxParticles]; particleFrom = new Vector3[MaxParticles]; particleControl = new Vector3[MaxParticles]; particleAge = new float[MaxParticles]; particleLife = new float[MaxParticles];
            for (int i = 0; i < pets.Count; i++)
            {
                var pet = pets[i]; starts.Add(pet.transform.position); originalScales.Add(pet.transform.localScale);
                var petSprite = pet.vis ? pet.vis.GetComponent<SpriteRenderer>() : null; originalFlips.Add(petSprite && petSprite.flipX);
                anchors.Add(pet.transform.position + Vector3.up * 0.8f);
                var source = pet.vis ? pet.vis.GetComponent<SpriteRenderer>() : null;
                var outline = MakeSprite("Resonance Outline", source ? source.sprite : EchoFx.Disc, anchors[i], 79, Color.white);
                outline.material = additive; outline.transform.localScale = (source ? source.transform.lossyScale : Vector3.one) * 1.08f; outlines.Add(outline);
                var halo = MakeSprite("Resonance Halo", EchoFx.Ring, new Vector3(starts[i].x, EchoTerrain.Height(starts[i].x, starts[i].z) + 0.12f, starts[i].z), 30, new Color(cyan.r, cyan.g, cyan.b, 0));
                halo.transform.rotation = Quaternion.Euler(90, 0, 0);   // lie flat on the ground: an upright ring is half buried in the terrain
                halos.Add(halo);
                var rune = MakeSprite("Resonance Head Rune", EchoFx.Ring, anchors[i] + Vector3.up * 0.75f, 80, new Color(cyan.r, cyan.g, cyan.b, 0)); rune.transform.localScale = Vector3.one * 0.42f; runes.Add(rune);
                if (source) { outline.flipX = source.flipX; outline.sortingLayerID = source.sortingLayerID; }
                var pose = pet.StartCoroutine(PetPose(pet, target.transform.position)); poseOwners.Add(pet.transform); poseCoroutines.Add(pose);
            }
            for (int i = 0; i < MaxParticles; i++)
            {
                particles[i] = MakeSprite("Resonance Flow Particle", EchoFx.Disc, Vector3.zero, 66, new Color(cyan.r, cyan.g, cyan.b, 0));
                particles[i].transform.localScale = Vector3.one * 0.09f;
            }
            Phase("Charge"); float elapsed = 0;
            while (elapsed < ChargeSeconds)
            {
                if (!target || target.Hp <= 0) { Cleanup(); yield break; }   // the target went down mid-charge (fire, a pet hit): drop the cue
                elapsed += Time.unscaledDeltaTime; float t = Mathf.Clamp01(elapsed / ChargeSeconds);
                for (int i = 0; i < pets.Count; i++)
                {
                    halos[i].color = new Color(cyan.r, cyan.g, cyan.b, 0.55f * t); halos[i].transform.localScale = Vector3.one * (1.4f + Mathf.Sin(Time.unscaledTime * 11f) * 0.12f);
                    runes[i].color = new Color(cyan.r, cyan.g, cyan.b, t); runes[i].transform.localScale = Vector3.one * (0.42f + Mathf.Sin(Time.unscaledTime * 17f) * 0.06f);
                    outlines[i].color = new Color(1, 1, 1, Mathf.Clamp01(1f - elapsed / 0.25f));
                }
                if (!IsPaused()) SpawnInwardParticle(cyan);
                UpdateParticles(true);
                yield return null;
            }
            Phase("Synchronize");
            int edgeCount = pets.Count > 1 ? pets.Count - 1 : 0;
            for (int i = 0; i < edgeCount; i++)
            {
                var go = new GameObject("Resonance Beam"); owned.Add(go); var line = go.AddComponent<LineRenderer>(); beams.Add(line);
                line.useWorldSpace = true; line.positionCount = 2; line.sharedMaterial = EchoFx.Glow; line.textureMode = LineTextureMode.Tile;
                line.numCapVertices = 2; line.sortingOrder = 65; line.SetPosition(0, anchors[i]); line.SetPosition(1, anchors[i + 1]);
            }
            elapsed = 0; float particleClock = 0;
            while (elapsed < SyncSeconds)
            {
                if (!target || target.Hp <= 0) { Cleanup(); yield break; }
                float dt = Time.unscaledDeltaTime; elapsed += dt; particleClock += dt;
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 18f);
                for (int i = 0; i < beams.Count; i++)
                {
                    var line = beams[i]; line.startWidth = line.endWidth = Mathf.Lerp(0.025f, 0.095f, pulse);
                    Color c = new Color(cyan.r, cyan.g, cyan.b, Mathf.Lerp(0.45f, 1f, pulse)); line.startColor = line.endColor = c;
                    line.sharedMaterial.mainTextureOffset = new Vector2(-Time.unscaledTime * 2.8f, 0);
                    while (particleClock >= 1f / 6f) { particleClock -= 1f / 6f; SpawnBeamParticle(i, cyan); }
                }
                UpdateParticles(false); yield return null;
            }
            Phase("Release"); Vector3 hit = target.transform.position + Vector3.up * 0.9f;
            elapsed = 0;
            while (elapsed < CollapseSeconds)
            {
                if (!target || target.Hp <= 0) { Cleanup(); yield break; }
                elapsed += Time.unscaledDeltaTime; float t = Mathf.Clamp01(elapsed / CollapseSeconds);
                for (int i = 0; i < beams.Count; i++)
                {
                    int a = i, b = i + 1; beams[i].SetPosition(0, Vector3.Lerp(anchors[a], hit, t)); beams[i].SetPosition(1, Vector3.Lerp(anchors[b], hit, t));
                    beams[i].startWidth = beams[i].endWidth = Mathf.Lerp(0.08f, 0, t);
                }
                for (int i = 0; i < pets.Count; i++) { runes[i].transform.position = Vector3.Lerp(anchors[i] + Vector3.up * 0.75f, hit, t); halos[i].color = new Color(cyan.r, cyan.g, cyan.b, 0.55f * (1 - t)); }
                yield return null;
            }
            EchoFeel.Resonance(hit, dir, target.visual ? target.visual : target.transform);
            EchoLightFlash.ResonanceBurst(hit); EchoImpulse.Shake(hit, 0.35f); EchoCamera.Punch(0.06f, 0.02f);
            impactSprite = MakeSprite("Resonance Critical Impact", Resources.Load<Sprite>("Vfx/CriticalImpact"), hit, 81, cyan);
            if (!impactSprite.sprite) { impactSprite.sprite = EchoFx.Disc; }
            impactSprite.transform.localScale = Vector3.one * 1.5f;
            hitFlash = MakeSprite("Resonance Local Flash", EchoFx.Disc, hit, 82, Color.white); hitFlash.transform.localScale = Vector3.one * 0.2f;
            elapsed = 0;
            while (elapsed < 0.12f)
            {
                elapsed += Time.unscaledDeltaTime; float t = Mathf.Clamp01(elapsed / 0.12f);
                hitFlash.color = new Color(0.65f, 0.9f, 1f, 1f - t); hitFlash.transform.localScale = Vector3.one * Mathf.Lerp(0.2f, 1.6f, t); yield return null;
            }
            Phase("Afterglow"); elapsed = 0;
            while (elapsed < AfterglowSeconds)
            {
                elapsed += Time.unscaledDeltaTime; float alpha = 1f - Mathf.Clamp01(elapsed / AfterglowSeconds);
                for (int i = 0; i < runes.Count; i++) { runes[i].color = new Color(cyan.r, cyan.g, cyan.b, alpha); halos[i].color = new Color(cyan.r, cyan.g, cyan.b, alpha * 0.5f); }
                for (int i = 0; i < beams.Count; i++) { Color c = new Color(cyan.r, cyan.g, cyan.b, alpha); beams[i].startColor = beams[i].endColor = c; }
                UpdateParticles(false); yield return null;
            }
            Cleanup();
        }

        IEnumerator PetPose(EchoPet pet, Vector3 target)
        {
            Transform tr = pet.transform; Vector3 original = tr.localScale, from = tr.position;
            var sr = pet.vis ? pet.vis.GetComponent<SpriteRenderer>() : null; bool oldFlip = sr && sr.flipX;
            Vector3 delta = target - from; delta.y = 0; if (sr && Mathf.Abs(delta.x) > 0.01f) sr.flipX = delta.x < 0;
            const float duration = 0.38f; float elapsed = 0;
            while (elapsed < duration && pet)
            {
                elapsed += Time.unscaledDeltaTime; float t = Mathf.Clamp01(elapsed / duration);
                tr.position = from + delta.normalized * (0.25f * Mathf.Sin(Mathf.PI * t)) + Vector3.up * (0.25f * Mathf.Sin(Mathf.PI * t));
                float punch = Mathf.Sin(Mathf.PI * t); tr.localScale = Vector3.Scale(original, new Vector3(1f + punch * 0.16f, 1f - punch * 0.12f, 1f + punch * 0.16f)); yield return null;
            }
            if (pet) { tr.position = from; tr.localScale = original; if (sr) sr.flipX = oldFlip; }
        }

        void SpawnInwardParticle(Color c)
        {
            for (int i = 0; i < MaxParticles; i++) if (particleAge[i] >= particleLife[i])
            {
                int petIndex = Random.Range(0, pets.Count); Vector3 end = anchors[petIndex]; Vector2 r = Random.insideUnitCircle * 1.6f;
                particleFrom[i] = end + new Vector3(r.x, Random.Range(0.2f, 1.4f), r.y); particleControl[i] = (particleFrom[i] + end) * 0.5f + Vector3.up * Random.Range(0.4f, 1.1f);
                particleLife[i] = Random.Range(0.3f, 0.55f); particleAge[i] = 0; particles[i].color = c; particles[i].gameObject.SetActive(true); return;
            }
        }
        void SpawnBeamParticle(int edge, Color c)
        {
            for (int i = 0; i < MaxParticles; i++) if (particleAge[i] >= particleLife[i]) { particleFrom[i] = anchors[edge]; particleControl[i] = anchors[edge + 1]; particleAge[i] = 0; particleLife[i] = 0.45f; particles[i].color = c; particles[i].gameObject.SetActive(true); return; }
        }
        void UpdateParticles(bool curve)
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < MaxParticles; i++) if (particleAge[i] < particleLife[i])
            {
                particleAge[i] += dt; float t = Mathf.Clamp01(particleAge[i] / particleLife[i]);
                Vector3 p;
                if (curve) { float u = 1 - t; p = u * u * particleFrom[i] + 2 * u * t * particleControl[i] + t * t * Vector3.Lerp(particleFrom[i], anchors[0], 0.5f); }
                else p = Vector3.Lerp(particleFrom[i], particleControl[i], t);
                particles[i].transform.position = p; var col = particles[i].color; col.a = 1 - t; particles[i].color = col;
                if (t >= 1) particles[i].gameObject.SetActive(false);
            }
        }
        SpriteRenderer MakeSprite(string label, Sprite sprite, Vector3 pos, int order, Color color)
        {
            var go = new GameObject(label); owned.Add(go); go.transform.position = pos;
            var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = sprite; sr.sharedMaterial = EchoFx.Glow; sr.sortingOrder = order; sr.color = color; return sr;
        }
        static bool IsPaused() => Time.timeScale == 0;
        static void Phase(string name) => Debug.Log($"[RES] phase={name} time={Time.unscaledTime:F3}");
        void OnDisable() => Cleanup();
        void OnDestroy() => Cleanup();
        void Cleanup()
        {
            if (!running && owned.Count == 0) return;
            for (int i = 0; i < poseOwners.Count; i++) if (poseOwners[i] && poseCoroutines[i] != null) poseOwners[i].GetComponent<EchoPet>()?.StopCoroutine(poseCoroutines[i]);
            for (int i = 0; i < pets.Count; i++) if (pets[i] && i < starts.Count)
            {
                pets[i].transform.position = starts[i]; pets[i].transform.localScale = originalScales[i];
                var sr = pets[i].vis ? pets[i].vis.GetComponent<SpriteRenderer>() : null; if (sr) sr.flipX = originalFlips[i];
            }
            foreach (var go in owned) if (go) Destroy(go);
            owned.Clear(); outlines.Clear(); halos.Clear(); runes.Clear(); beams.Clear(); pets.Clear(); starts.Clear(); anchors.Clear(); originalScales.Clear(); originalFlips.Clear(); poseOwners.Clear(); poseCoroutines.Clear();
            if (additive) Destroy(additive); additive = null; running = false;
            if (active == this) active = null;
            if (gameObject) Destroy(gameObject);
        }
    }
}
