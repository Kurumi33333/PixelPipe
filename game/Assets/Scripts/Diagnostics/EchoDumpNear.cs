using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Scene dump (handbook §257): list renderers near the player so misplaced props can be identified.</summary>
    public partial class EchoShots
    {
        IEnumerator DumpNear(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1.5f);
            var player = FindFirstObjectByType<EchoPlayer>();
            if (!player) { Debug.Log("[DUMP] no player"); Application.Quit(); yield break; }
            Vector3 at = new Vector3(60f, 0f, -20f);
            player.transform.position = at;
            yield return new WaitForSeconds(1.0f);
            int n = 0;
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.enabled) continue;
                float d = Vector3.Distance(r.bounds.center, player.transform.position);
                if (d > 22f) continue;
                if (r is SpriteRenderer) continue;
                Debug.Log($"[DUMP] {r.name} type={r.GetType().Name} pos={r.transform.position} scale={r.transform.lossyScale} rot={r.transform.eulerAngles} dist={d:F1}");
                if (++n > 60) break;
            }
            Debug.Log($"[DUMP] done n={n}");
            Application.Quit();
        }
    }
}
