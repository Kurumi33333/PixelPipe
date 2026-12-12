using UnityEngine;

namespace EchoDemo
{
    /// <summary>Hit-stop and the kill slow-down, on the game clock itself so projectiles, particles and movement all hold for
    /// the same instant. Real time drives the release, so stacked calls cannot leave the game frozen.</summary>
    public sealed class EchoCombatTime : MonoBehaviour
    {
        static EchoCombatTime inst;
        float stopUntil, slowUntil, slowScale = 1f;

        static EchoCombatTime I
        {
            get
            {
                if (!inst)
                {
                    var go = new GameObject("EchoCombatTime");
                    DontDestroyOnLoad(go);
                    inst = go.AddComponent<EchoCombatTime>();
                }
                return inst;
            }
        }

        public static void Stop(float seconds)
        {
            if (seconds > 0.004f)
                I.stopUntil = Mathf.Max(I.stopUntil, Time.unscaledTime + Mathf.Min(seconds, 0.26f));
        }

        public static void Slow(float scale, float seconds)
        {
            I.slowScale = scale;
            I.slowUntil = Time.unscaledTime + seconds;
        }

        void Update()
        {
            if (EchoWorldState.MenuOpen) return;
            float now = Time.unscaledTime;
            Time.timeScale = now < stopUntil ? 0.03f : now < slowUntil ? slowScale : 1f;
        }
    }
}
