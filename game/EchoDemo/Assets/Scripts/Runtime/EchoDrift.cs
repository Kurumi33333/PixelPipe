using UnityEngine;

namespace EchoDemo
{
    /// <summary>Slow sideways drift for far clouds, wrapping around at ±wrap on x.</summary>
    public class EchoDrift : MonoBehaviour
    {
        public float speed = 1f, wrap = 280f;
        void Update()
        {
            var p = transform.position; p.x += speed * Time.deltaTime;
            if (p.x > wrap) p.x -= 2 * wrap;
            transform.position = p;
        }
    }
}
