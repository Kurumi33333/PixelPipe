using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Build fix (handbook §568): a standalone build starts in the Boot scene, the valley (player, terrain) arrives seconds later, so
    /// everything that was attached "after scene load" by looking for the player found nothing and the whole combat system (EchoCast,
    /// EchoFreeMagic) was missing in the exe. This waits for the player and attaches them, and re-seats the two town NPCs on the terrain.</summary>
    public sealed class EchoAttach : MonoBehaviour
    {
        public static void Boot()
        {
            if (FindFirstObjectByType<EchoAttach>()) return;
            new GameObject("EchoAttach").AddComponent<EchoAttach>();
        }

        IEnumerator Start()
        {
            EchoPlayer p = null;
            while (!(p = FindFirstObjectByType<EchoPlayer>()) || !EchoTerrain.Active) yield return new WaitForSeconds(0.25f);
            yield return null;
            if (!p.GetComponent<EchoCast>()) p.gameObject.AddComponent<EchoCast>();
            if (!p.GetComponent<EchoFreeMagic>()) p.gameObject.AddComponent<EchoFreeMagic>();
            foreach (var n in new[] { "米娅", "商人" })
            {
                var g = GameObject.Find(n); if (!g) continue;
                var q = g.transform.position; q.y = EchoTerrain.Height(q.x, q.z); g.transform.position = q;
            }
            Debug.Log("[Attach] combat components attached to the player");
            Destroy(gameObject);
        }
    }
}
