using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Isolates whether a runtime-created SpriteRenderer draws at all (handbook §226). Renders a disc sprite and a
    /// TextMesh side by side in a throwaway scene; writes into local/sprite-test/.</summary>
    public static class SpriteTest
    {
        [MenuItem("Echo/Legacy/Debug/Sprite In Game Scene")]
        public static void InGameScene()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var cam = Camera.main;
            var p = new Vector3(1f, 1.2f, -9f);
            var a = new GameObject("dbg_sprite"); var sa = a.AddComponent<SpriteRenderer>();
            sa.sprite = EchoFx.Disc; sa.sharedMaterial = EchoFx.Glow; sa.color = Color.magenta; sa.sortingOrder = 300;
            a.transform.position = p; a.transform.localScale = Vector3.one * 2f;
            Debug.Log($"[SpriteTest] in scene: cam={cam.name} fov={cam.fieldOfView} ortho={cam.orthographic} spriteAt={p}");

            // point the camera at the marker: same framing as the game's follow camera
            var old = cam.transform.position; var oldRot = cam.transform.rotation;
            cam.transform.position = p + new Vector3(0, 11, -14);
            cam.transform.LookAt(p);
            var rt = new RenderTexture(1280, 720, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(EchoShots.OutputPath("sprite-test", "sprite_game.png"), tex.EncodeToPNG());
            cam.transform.position = old; cam.transform.rotation = oldRot;
            Object.DestroyImmediate(a);
        }

        [MenuItem("Echo/Legacy/Debug/Sprite Test")]
        public static void Run()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("cam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.12f, 0.12f, 0.16f);
            cam.transform.position = new Vector3(0, 0, -6); cam.transform.LookAt(Vector3.zero);
            cam.fieldOfView = 40;

            var s = new GameObject("sprite");
            var sr = s.AddComponent<SpriteRenderer>();
            sr.sprite = EchoFx.Disc; sr.sharedMaterial = EchoFx.Glow; sr.color = new Color(1f, 0.4f, 0.3f, 1f); sr.sortingOrder = 10;
            s.transform.localScale = new Vector3(2f, 2f, 1f);

            var s2 = new GameObject("sprite_default");
            var sr2 = s2.AddComponent<SpriteRenderer>();
            sr2.sprite = EchoFx.Disc; sr2.color = new Color(0.4f, 1f, 0.5f, 1f); sr2.sortingOrder = 11;
            s2.transform.position = new Vector3(2.2f, 0, 0); s2.transform.localScale = new Vector3(2f, 2f, 1f);

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var t = new GameObject("text");
            var tm = t.AddComponent<TextMesh>();
            tm.font = font; tm.text = "TEXT 123"; tm.fontSize = 64; tm.characterSize = 0.1f; tm.color = Color.white;
            t.GetComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Sprites/Default")) { mainTexture = font.material.mainTexture };
            t.transform.position = new Vector3(0, -2.2f, 0);

            var rt = new RenderTexture(800, 600, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(800, 600, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 800, 600), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(EchoShots.OutputPath("sprite-test", "sprite_test.png"), tex.EncodeToPNG());
            Debug.Log($"[SpriteTest] disc={EchoFx.Disc} tex={EchoFx.Disc.texture} mat={EchoFx.Glow} shader={EchoFx.Glow.shader} written");
        }
    }
}
