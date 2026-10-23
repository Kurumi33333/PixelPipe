using UnityEngine;

namespace EchoDemo
{
    public class EchoSway : MonoBehaviour
    {
        float phase, baseX;
        void Start() { phase = Random.value * 6.28f; baseX = transform.localScale.x; }
        void Update() { var s = transform.localScale; s.x = baseX * (1 + 0.012f * Mathf.Sin(Time.time * 1.4f + phase)); transform.localScale = s; }
    }
}
