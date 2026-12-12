using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>Renders the game sprite shader with and without a baked normal map, side by side, from throwaway copies of a
/// walk sheet. Batchmode: -executeMethod EchoNormalTest.Run -testSrc &lt;dir&gt; -testOut &lt;dir&gt;. Never writes into
/// Assets/Echo/Characters; the test folder is deleted afterwards.</summary>
public static class EchoNormalTest
{
    private const string Root = "Assets/_NormalTest";
    private const int W = 112, H = 72;   // pixel-exact: one sprite texel = one render pixel (enlarged outside Unity)

    public static void Run()
    {
        var src = Arg("-testSrc"); var outDir = Arg("-testOut");
        try
        {
            Directory.CreateDirectory(outDir);
            AssetDatabase.DeleteAsset(Root);
            Directory.CreateDirectory(Path.GetFullPath(Root + "/plain"));
            foreach (var f in new[] { "walk_s.png", "walk_s_n.png", "walk_s.pixelpipe.json" })
                File.Copy(Path.Combine(src, f), Path.GetFullPath(Root + "/" + f), true);

            // plain copy: same sheet, manifest without "normal" so the importer bakes no secondary texture
            File.Copy(Path.Combine(src, "walk_s.png"), Path.GetFullPath(Root + "/plain/walk_s.png"), true);
            var json = File.ReadAllText(Path.Combine(src, "walk_s.pixelpipe.json"));
            File.WriteAllText(Path.GetFullPath(Root + "/plain/walk_s.pixelpipe.json"),
                Regex.Replace(json, ",\\s*\"normal\"\\s*:\\s*\"[^\"]*\"", ""));   // the backend appends "normal" last
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var baked = Frame(Root + "/walk_s.png"); var ppu = baked.pixelsPerUnit;
            var cam = new GameObject("cam").AddComponent<Camera>();
            cam.orthographic = true; cam.orthographicSize = H / 2f / ppu;
            var camData = cam.GetUniversalAdditionalCameraData(); camData.renderPostProcessing = false; camData.antialiasing = AntialiasingMode.None;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.45f, 0.48f, 0.47f);
            cam.transform.position = new Vector3(0f, (H / 2f - 4f) / ppu, -10f); // identity rotation looks +z at the z=0 sprites

            var mat = new Material(Shader.Find("Echo/SpriteLit"));
            var srcMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Echo/SpriteMat.mat");
            if (srcMat != null) mat.CopyPropertiesFromMaterial(srcMat);
            mat.SetFloat("_HazeMax", 0f);
            Place("baked", baked, -28f / ppu, mat);
            Place("plain", Frame(Root + "/plain/walk_s.png"), 28f / ppu, mat);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.34f, 0.38f);
            var sunGo = new GameObject("sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.None;
            sun.intensity = 1.2f; sun.color = new Color(1f, 0.95f, 0.88f);

            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { filterMode = FilterMode.Point, antiAliasing = 1 };
            cam.targetTexture = rt;
            var img = new Texture2D(W, H, TextureFormat.RGB24, false);
            void Shot(string name)
            {
                cam.Render();
                RenderTexture.active = rt;
                img.ReadPixels(new Rect(0, 0, W, H), 0, 0); img.Apply(false, false);
                RenderTexture.active = null;
                File.WriteAllBytes(Path.Combine(outDir, name + ".png"), img.EncodeToPNG());
            }

            // light travelling +x comes from screen left; 80 deg pitch is from above, 10 deg is from the camera side
            var names = new[] { "left", "right", "top", "front" };
            var eulers = new[] { new Vector3(20, 60, 0), new Vector3(20, -60, 0), new Vector3(80, 0, 0), new Vector3(10, 0, 0) };
            for (var i = 0; i < names.Length; i++) { sun.transform.rotation = Quaternion.Euler(eulers[i]); Shot("light_" + names[i]); }

            // point light swept across the frame; URP additional lights are left exactly as the project has them
            sunGo.SetActive(false);
            // one lantern per character at the same offset, so both see the same distance and only the normals differ
            var lanterns = new[] { -28f / ppu, 28f / ppu }.Select(cx =>
            {
                var l = new GameObject("lantern").AddComponent<Light>();
                l.type = LightType.Point; l.range = 1.6f; l.intensity = 3f; l.color = new Color(1f, 0.7f, 0.4f);
                return (l, cx);
            }).ToArray();
            foreach (var (tag, dx) in new[] { ("left", -0.7f), ("right", 0.7f) })
            {
                foreach (var (l, cx) in lanterns) l.transform.position = new Vector3(cx + dx, 1.3f, -0.5f);
                Shot("lantern_" + tag);
            }

            AssetDatabase.DeleteAsset(Root);
            Debug.Log("[NormalTest] wrote " + outDir);
            EditorApplication.Exit(0);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
            AssetDatabase.DeleteAsset(Root);
            EditorApplication.Exit(1);
        }
    }

    private static string Arg(string key)
    {
        var a = System.Environment.GetCommandLineArgs();
        var i = System.Array.IndexOf(a, key);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static Sprite Frame(string path) =>
        AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().OrderBy(s => s.name).ElementAtOrDefault(2);

    private static void Place(string name, Sprite sprite, float x, Material mat)
    {
        var go = new GameObject(name);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite; sr.sharedMaterial = mat;
        go.transform.position = new Vector3(x, 0f, 0f);   // pivot at the feet, native scale
    }
}
