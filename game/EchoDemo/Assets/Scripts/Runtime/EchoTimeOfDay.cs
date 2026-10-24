using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Day / dusk lighting for the 3D-scenery scene. Dusk: low orange sun, dim violet ambient, glowing windows,
    /// door lights on, brighter lamp pools and a dusk grade volume. Start with `-tod dusk`; T fades between the two over ~4 s.</summary>
    public class EchoTimeOfDay : MonoBehaviour
    {
        public Light sun; public Volume duskVolume; public Material[] glow;
        public Color duskGlow = new Color(1.6f, 0.95f, 0.42f);   // window and doorway glow (house interiors)
        struct Saved { public Quaternion rot; public Color col, amb; public float inten; }
        Saved day; readonly List<(Light l, float i)> lamps = new(); readonly List<Light> doors = new();
        float blend; bool target;                               // blend 0 = day, 1 = dusk
        public bool Dusk => target;
        public float Blend => blend;

        void Awake()
        {
            day = new Saved { rot = sun.transform.rotation, col = sun.color, inten = sun.intensity, amb = RenderSettings.ambientLight };
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.name == "light") lamps.Add((l, l.intensity));
                else if (l.name == "door_light") doors.Add(l);
            }
            var a = System.Environment.GetCommandLineArgs(); int k = System.Array.IndexOf(a, "-tod");
            Set(k >= 0 && k + 1 < a.Length && a[k + 1] == "dusk", true);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.T)) Set(!target);
            float goal = target ? 1f : 0f;
            if (!Mathf.Approximately(blend, goal)) { blend = Mathf.MoveTowards(blend, goal, Time.deltaTime / 4f); Apply(); }
        }

        public void Set(bool dusk, bool instant = false)
        {
            target = dusk;
            if (instant) { blend = dusk ? 1f : 0f; Apply(); }
        }

        void Apply()
        {
            float t = Mathf.SmoothStep(0, 1, blend);
            sun.transform.rotation = Quaternion.Slerp(day.rot, Quaternion.Euler(14, 62, 0), t);
            sun.color = Color.Lerp(day.col, new Color(1f, 0.64f, 0.38f), t);
            sun.intensity = Mathf.Lerp(day.inten, 1.35f, t);
            RenderSettings.ambientLight = Color.Lerp(day.amb, new Color(0.3f, 0.25f, 0.42f), t);   // violet evening sky fill
            DynamicGI.UpdateEnvironment();   // the shaders read ambient from the SH probe: refresh it
            foreach (var (l, i) in lamps) l.intensity = i * Mathf.Lerp(1f, 1.8f, t);
            foreach (var d in doors) d.enabled = t > 0.45f;
            foreach (var m in glow) if (m) m.SetColor("_Emission", Color.Lerp(Color.black, duskGlow, Mathf.Clamp01((t - 0.3f) / 0.7f)));
            if (duskVolume) duskVolume.weight = t;
        }
    }
}
