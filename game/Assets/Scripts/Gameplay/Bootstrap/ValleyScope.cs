using VContainer;
using VContainer.Unity;

namespace EchoDemo
{
    /// <summary>Per-zone scope of a GridRoom; its parent is the Boot scope (set by SceneService). Opened on its own in the editor it
    /// has no parent, and the game falls back to EchoStory's default state.</summary>
    public class ValleyScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder b)
        {
            b.RegisterEntryPoint<GameSession>();
            var hud = GetComponentInChildren<EchoHud>(true);
            if (hud) b.RegisterComponent(hud);
        }
    }
}
