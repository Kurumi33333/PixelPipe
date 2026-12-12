using UnityEngine;

namespace EchoDemo
{
    /// <summary>The valley's background sound (handbook §556): four long CC0 field-recording loops (Resources/Ambient) mixed by where the player is and what time it is.
    /// Birds by day, crickets at dusk, a steady breath of wind, and the river only near water. Plain 2D sources, volumes eased so nothing ever jumps.
    /// `-noambient` turns it off.</summary>
    public sealed class EchoAmbientBed : MonoBehaviour
    {
        const float Master = 1f;
        // loudness of each layer at its fullest (the loops are normalised to the same level, so these are the mix)
        const float BirdsVol = 0.55f, NightVol = 0.5f, WindVol = 0.30f, RiverVol = 0.6f;

        sealed class Layer { public AudioSource src; public AudioLowPassFilter lp; public float vol, want; }
        Layer birds, night, wind, river;
        EchoTimeOfDay tod; Transform player; float next, waterNear, indoor, gust;

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoAmbientBed>()) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noambient") >= 0) return;
            new GameObject("AmbientBed").AddComponent<EchoAmbientBed>();
        }

        Layer Make(string clip)
        {
            var c = Resources.Load<AudioClip>("Ambient/" + clip); if (!c) return null;
            var o = new GameObject("amb-" + clip); o.transform.SetParent(transform, false);
            var s = o.AddComponent<AudioSource>(); s.clip = c; s.loop = true; s.spatialBlend = 0f; s.volume = 0f; s.playOnAwake = false; s.priority = 200;
            var lp = o.AddComponent<AudioLowPassFilter>(); lp.cutoffFrequency = 22000f;
            return new Layer { src = s, lp = lp };
        }

        void Start()
        {
            birds = Make("amb_birds"); night = Make("amb_night"); wind = Make("amb_wind"); river = Make("amb_river");
            // start the loops at different points so the long cycles never line up
            foreach (var l in new[] { birds, night, wind, river }) if (l != null) { l.src.time = Random.value * l.src.clip.length; l.src.Play(); }
        }

        void Update()
        {
            if (Time.unscaledTime >= next)
            {
                next = Time.unscaledTime + 0.3f;
                if (!tod) tod = FindFirstObjectByType<EchoTimeOfDay>();
                if (!player) { var p = FindFirstObjectByType<EchoPlayer>(); if (p) player = p.transform; }
                float dusk = tod ? tod.Blend : 0f;
                if (birds != null) birds.want = BirdsVol * (1f - dusk);
                if (night != null) night.want = NightVol * dusk;
                if (wind != null) wind.want = WindVol * gust;
                if (river != null) river.want = RiverVol * (player ? WaterNear(player.position) : 0f);
            }
            // indoors (inside a house, §556): the outside is heard through the walls, quieter and dull; eased over about a second
            indoor = Mathf.MoveTowards(indoor, EchoInterior.Inside ? 1f : 0f, Time.unscaledDeltaTime * 1.2f);
            // the wind breathes: a slow swell between about 55 % and 130 % of its level, never the same twice
            gust = Mathf.Lerp(0.55f, 1.3f, Mathf.PerlinNoise(Time.unscaledTime * 0.045f, 3.7f));
            float muffle = Mathf.Lerp(1f, 0.22f, indoor), cutoff = Mathf.Lerp(22000f, 900f, indoor);
            foreach (var l in new[] { birds, night, wind, river })
            {
                if (l == null) continue;
                l.vol = Mathf.MoveTowards(l.vol, l.want, Time.unscaledDeltaTime * 0.25f);   // a few seconds to fade in or out
                l.src.volume = l.vol * Master * muffle;
                l.lp.cutoffFrequency = cutoff; l.lp.enabled = indoor > 0.001f;
            }
        }

        /// <summary>0..1: how much river is around the player (rings of samples at 5, 10 and 16 m, nearer counts more).</summary>
        float WaterNear(Vector3 p)
        {
            float sum = 0f, total = 0f;
            for (int ring = 0; ring < 3; ring++)
            {
                float r = 5f + ring * 5.5f, w = 1f - ring * 0.3f;
                for (int a = 0; a < 12; a++)
                {
                    float ang = a * Mathf.PI / 6f;
                    float h = EchoTerrain.Height(p.x + Mathf.Cos(ang) * r, p.z + Mathf.Sin(ang) * r);
                    if (h < EchoTerrain.WaterY + 0.1f) sum += w;
                    total += w;
                }
            }
            float near = Mathf.Clamp01(sum / total * 3f);
            waterNear = Mathf.Lerp(waterNear, near, 0.5f);
            return waterNear;
        }
    }
}
