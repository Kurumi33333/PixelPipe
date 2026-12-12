using System.Collections;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace EchoDemo
{
    /// <summary>Root of the dependency graph, lives in the Boot scene and survives every scene change. Shared services are registered here:
    /// GameState (the playthrough), SaveService (JSON slot), SceneService (additive zone loading). `-newgame` ignores an existing save.</summary>
    public class EchoBoot : LifetimeScope
    {
        public const string FirstZone = "Room01_HomeHomestead";

        protected override void Awake() { DontDestroyOnLoad(gameObject); base.Awake(); }

        protected override void Configure(IContainerBuilder b)
        {
            b.Register<GameState>(Lifetime.Singleton);
            b.Register<SaveService>(Lifetime.Singleton);
            b.Register<SceneService>(Lifetime.Singleton);
            b.RegisterBuildCallback(c => EchoStory.Bind(c.Resolve<GameState>()));
        }

        IEnumerator Start()
        {
            var save = Container.Resolve<SaveService>();
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-newgame") < 0 && save.Load()) Debug.Log("[Boot] save loaded " + save.Path_);
            yield return Container.Resolve<SceneService>().LoadZone(FirstZone, this);
        }
    }
}
