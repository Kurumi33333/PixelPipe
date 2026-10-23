using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo
{
    /// <summary>Day / dusk lighting for the 3D-scenery scene. Dusk: low orange sun, dim violet ambient, glowing windows,
    /// door lights on, brighter lamp pools and a dusk grade volume. Start with `-tod dusk`; T toggles in play.</summary>
    public class EchoTimeOfDay : MonoBehaviour
    {
        public Light sun; public Volume duskVolume; public Material[] glow;
        public Color duskGlow = new Color(1.6f, 0.95f, 0.42f);   // window and doorway glow (house interiors)
        struct Saved { public Quaternion rot; public Color col, amb; public float inten; }
        Saved day; readonly List<(Light l, float i)> lamps = new(); readonly List<Light> doors = new();
        public bool Dusk { get; private set; }

        void Awake()
        {
            day = new Saved { rot = sun.transform.rotation, col = sun.color, inten = sun.intensity, amb = RenderSettings.ambientLight };
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.name == "light") lamps.Add((l, l.intensity));
                else if (l.name == "door_light") doors.Add(l);
            }
            var a = System.Environment.GetCommandLineArgs(); int k = System.Array.IndexOf(a, "-tod");
            Set(k >= 0 && k + 1 < a.Length && a[k + 1] == "dusk");
        }

        void Update() { if (Input.GetKeyDown(KeyCode.T)) Set(!Dusk); }

        public void Set(bool dusk)
        {
            Dusk = dusk;
            sun.transform.rotation = dusk ? Quaternion.Euler(14, 62, 0) : day.rot;
            sun.color = dusk ? new Color(1f, 0.64f, 0.38f) : day.col;
            sun.intensity = dusk ? 1.35f : day.inten;
            RenderSettings.ambientLight = dusk ? new Color(0.3f, 0.25f, 0.42f) : day.amb;   // violet evening sky fill
            DynamicGI.UpdateEnvironment();   // the shaders read ambient from the SH probe: refresh it
            foreach (var (l, i) in lamps) l.intensity = i * (dusk ? 1.8f : 1f);
            foreach (var d in doors) d.enabled = dusk;
            foreach (var m in glow) if (m) m.SetColor("_Emission", dusk ? duskGlow : Color.black);
            if (duskVolume) duskVolume.weight = dusk ? 1f : 0f;
        }
    }
}
