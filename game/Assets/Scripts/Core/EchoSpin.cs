using UnityEngine;

namespace EchoDemo
{
    /// <summary>Turns slowly about the local z axis (windmill sails).</summary>
    public class EchoSpin : MonoBehaviour
    {
        public float degPerSec = 18f;
        void Update() { transform.Rotate(0, 0, degPerSec * Time.deltaTime, Space.Self); }
    }
}
