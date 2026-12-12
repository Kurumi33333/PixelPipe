using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace EchoDemo
{
    /// <summary>Ties the loaded room to the save: puts the player where the save says, autosaves on every story flag, every 30 s and on quit.
    /// Without a parent scope (scene opened alone) the services are absent and the session does nothing.</summary>
    public class GameSession : IStartable, ITickable, System.IDisposable
    {
        readonly GameState state; readonly SaveService save; readonly EchoHud hud; EchoPlayer player; float next;

        [Inject] public GameSession(IObjectResolver r)
        {
            r.TryResolve(out state); r.TryResolve(out save); r.TryResolve(out hud);
        }

        public void Start()
        {
            Debug.Log($"[Session] start state={(state != null)} save={(save != null)} hud={(hud != null)}");
            if (state == null) return;
            foreach (var p in Object.FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None)) if (p.enabled) player = p;
            if (player && state.HasPos && state.PositionScene == player.gameObject.scene.name) player.transform.position = state.PlayerPos;
            if (hud) hud.Clock = state.Clock;
            state.Fired += OnFlag; Application.quitting += FlushOnQuit; next = Time.time + 30f;
        }

        void OnFlag(string _) => Flush(false);
        void FlushOnQuit() => Flush(true);

        void Flush(bool sync)
        {
            if (state == null) return;
            if (player) { state.PositionScene = player.gameObject.scene.name; state.PlayerPos = player.transform.position; state.HasPos = true; }
            if (hud) state.Clock = hud.Clock;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (sync) save.Save(); else save.SaveAsync();
            Debug.Log($"[Session] saved {save.Path_} ({(sync ? "sync" : "async")} {sw.Elapsed.TotalMilliseconds:F1} ms on the main thread)");
        }

        public void Tick() { if (state != null && Time.time > next) { next = Time.time + 30f; Flush(false); } }

        public void Dispose() { if (state != null) { state.Fired -= OnFlag; Application.quitting -= FlushOnQuit; } }
    }
}
