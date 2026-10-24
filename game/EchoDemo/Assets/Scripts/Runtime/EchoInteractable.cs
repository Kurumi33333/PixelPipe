using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Anything the player can talk to, inspect or pick up. The HUD shows an "E" prompt over the nearest one in reach;
    /// the content comes from EchoStory.Talk by id. `pickup` ones are collected by walking into them.</summary>
    public class EchoInteractable : MonoBehaviour
    {
        public string id, title, verb = "交谈";
        public float radius = 2.2f, promptHeight = 2.6f;
        public string pickupCounter, pickupFlag, pickupName; public int pickupGoal = 1;
        public bool Pickup => !string.IsNullOrEmpty(pickupCounter);

        public static readonly List<EchoInteractable> All = new();
        void OnEnable() { All.Add(this); }
        void OnDisable() { All.Remove(this); }

        public Vector3 PromptPoint => transform.position + Vector3.up * promptHeight;

        public static EchoInteractable Find(string id) { foreach (var i in All) if (i.id == id && i.isActiveAndEnabled) return i; return null; }

        /// <summary>The nearest interactable within reach of `p` (flat distance), pickups excluded.</summary>
        public static EchoInteractable Nearest(Vector3 p)
        {
            EchoInteractable best = null; float bd = float.MaxValue;
            foreach (var i in All)
            {
                if (i.Pickup) continue;
                var d = i.transform.position - p; d.y = 0; float m = d.magnitude;
                if (m < i.radius && m < bd) { bd = m; best = i; }
            }
            return best;
        }

        // NPC state while a conversation runs: stand still and face the player
        public void Hold(bool on, Vector3 towards)
        {
            var s = GetComponent<EchoStroll>(); if (s) { s.hold = on; if (on) s.Face(towards); }
            var w = GetComponent<EchoWander>(); if (w) w.hold = on;
        }

        void Update()
        {
            if (!Pickup) return;
            var pl = EchoHud.PlayerPos; if (pl == null) return;
            var d = transform.position - pl.Value; d.y = 0;
            if (d.magnitude > 1.1f) return;
            EchoStory.Add(pickupCounter, pickupGoal, pickupFlag);
            EchoHud.Toast($"获得  {pickupName}（{Mathf.Min(EchoStory.Count(pickupCounter), pickupGoal)}/{pickupGoal}）");
            gameObject.SetActive(false);
        }
    }
}
