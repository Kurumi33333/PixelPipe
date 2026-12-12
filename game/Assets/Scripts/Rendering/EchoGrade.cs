using UnityEngine;

namespace EchoDemo
{
    /// <summary>Legacy colour-grade bootstrapper neutralised so <see cref="EchoLook"/> serves as the single rendering
    /// and post-processing authority without startup clobbering. Public class and entry points remain intact.</summary>
    public static class EchoGrade
    {
        public static void Apply() { }
    }
}
