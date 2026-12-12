using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>A light prop (barrel, crate) that water shoves away from the splash and that slides to a stop. Moves only where the player could walk.</summary>
    public class EchoPushable : MonoBehaviour
    {
        public static readonly List<EchoPushable> All = new();
        Vector3 vel; Collider col;

        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }
        void Awake() { col = GetComponent<Collider>(); }

        public void Push(Vector3 dir, float power) { vel += dir * power; if (vel.magnitude > 8f) vel = vel.normalized * 8f; }

        void Update()
        {
            if (vel.sqrMagnitude < 0.01f) { vel = Vector3.zero; return; }
            var from = transform.position; var to = from + vel * Time.deltaTime;
            if (col) col.enabled = false;
            bool ok = EchoTerrain.CanStep(from, to);
            if (col) col.enabled = true;
            if (ok) { to.y = EchoTerrain.Height(to.x, to.z) - 0.04f; transform.position = to; transform.Rotate(0, vel.magnitude * 60f * Time.deltaTime, 0, Space.World); }
            else vel *= 0.2f;
            vel = Vector3.MoveTowards(vel, Vector3.zero, 9f * Time.deltaTime);
        }
    }
}
