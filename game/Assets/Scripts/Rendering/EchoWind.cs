using UnityEngine;

namespace EchoDemo
{
    // The original tree gust pair in metres. Publish phase and width once per
    // cookie update so foliage, leaf gaps and mist need no separate clocks.
    public static class EchoWind
    {
        const float Speed = 185f / 32f;
        const float CrossSlope = 0.25f;
        public const float Path = Speed * 7.7f;
        static readonly Vector4 Primary = Pulse(1.20f, 52f / 32f, 1.25f);
        static readonly Vector4 Secondary = Pulse(2.50f, 34f / 32f, 0.72f);
        static readonly int Wind = Shader.PropertyToID("_EchoWind");
        static readonly int First = Shader.PropertyToID("_EchoGustA");
        static readonly int Second = Shader.PropertyToID("_EchoGustB");

        static Vector4 Pulse(float start, float width, float gain) =>
            new Vector4(start * Speed / Path, Path / width, gain, 0);
        public static float Along(float x, float z) => x + CrossSlope * z;

        static float Envelope(float phase, Vector4 pulse, float spread)
        {
            float d = (Mathf.Repeat(phase + pulse.x + .5f, 1f) - .5f) * pulse.y / spread;
            return pulse.z * Mathf.Exp(-d * d);
        }

        public static float Sample(float x, float z, float time, float spread = 1f)
        {
            float phase = (Along(x, z) - time * Speed) / Path;
            return Envelope(phase, Primary, spread) + Envelope(phase, Secondary, spread);
        }

        internal static void Publish(float time)
        {
            Shader.SetGlobalVector(Wind, new Vector4(1f / Path, CrossSlope / Path, Speed / Path, time));
            Shader.SetGlobalVector(First, Primary);
            Shader.SetGlobalVector(Second, Secondary);
        }

        internal static void Clear() => Shader.SetGlobalVector(Wind, Vector4.zero);
    }
}
