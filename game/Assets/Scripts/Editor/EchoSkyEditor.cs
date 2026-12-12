using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Gives the editor's Scene/Game view the same HDRI sky as the player (§438) whenever a scene opens or Play ends.</summary>
    [InitializeOnLoad]
    public static class EchoSkyEditor
    {
        static EchoSkyEditor()
        {
            EditorSceneManager.sceneOpened += (s, m) => EchoSky.Apply();
            EditorApplication.playModeStateChanged += st => { if (st == PlayModeStateChange.EnteredEditMode) EchoSky.Apply(); };
            EditorApplication.delayCall += EchoSky.Apply;
        }
    }
}
