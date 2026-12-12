using UnityEngine;

namespace EchoDemo
{
    /// <summary>§438: the visible sky is a Poly Haven HDRI (Belfast Sunset, pure sky, CC0, 4k) on Skybox/Panoramic instead of the flat procedural gradient.
    /// The material lives in Resources/Sky so it ships in the player; the scene builder still writes Valley/Sky.mat, this simply replaces it when the
    /// scene loads (and in the editor when a scene opens, via EchoSkyEditor). `-nosky` keeps the builder's sky.</summary>
    public static class EchoSky
    {
        public static void Apply()
        {
            var m = Resources.Load<Material>("Sky/EchoSky");
            if (m) RenderSettings.skybox = m;
        }

        public static void Boot()
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return; if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nosky") >= 0) return;
            Apply();
        }
    }
}
