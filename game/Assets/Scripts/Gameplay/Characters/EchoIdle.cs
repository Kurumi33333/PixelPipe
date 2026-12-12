using UnityEngine;

namespace EchoDemo
{
    public class EchoIdle : MonoBehaviour
    {
        public string state = "idle_s";
        void Start() { var a = GetComponent<Animator>(); if (a) a.Play(state, 0, Random.value); }
    }
}
