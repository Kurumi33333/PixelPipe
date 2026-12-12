using UnityEngine;

namespace EchoDemo
{
    /// <summary>The valley's game clock: 60 real minutes = one day (handbook §207). `-hour H` starts at a given hour, `-clockspeed N` multiplies the rate (capture/test runs).</summary>
    public static class EchoClock
    {
        public static float Speed = 1f;
        static float offset = 8f, last;
        static float acc;

        public static float Hour
        {
            get
            {
                if (!Application.isPlaying) return offset % 24f;
                Tick();
                return (offset + acc / 150f) % 24f; // 24 h / 3600 s = 1 h per 150 s
            }
        }

        static void Tick()
        {
            float n = Time.time;
            acc += (n - last) * Speed;
            last = n;
        }

        public static void Reset(float hour, float speed)
        {
            offset = hour;
            Speed = speed;
            acc = 0f;
            last = Time.time;
        }
    }
}
