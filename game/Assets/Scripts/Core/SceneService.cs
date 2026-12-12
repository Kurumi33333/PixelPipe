using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Unity;

namespace EchoDemo
{
    /// <summary>Loads and unloads zone scenes (the valley now, battle or interior scenes later) additively on top of the persistent Boot scene.
    /// The zone's own LifetimeScope gets the Boot scope as its parent, so its components can inject GameState and the other shared services.</summary>
    public class SceneService
    {
        public string Zone { get; private set; }

        public IEnumerator LoadZone(string name, LifetimeScope parent)
        {
            if (Zone == name) yield break;
            if (Zone != null) yield return SceneManager.UnloadSceneAsync(Zone);
            using (LifetimeScope.EnqueueParent(parent)) yield return SceneManager.LoadSceneAsync(name, LoadSceneMode.Additive);   // the parent stays queued until the scene's scope has been built
            SceneManager.SetActiveScene(SceneManager.GetSceneByName(name)); Zone = name;
        }
    }
}
