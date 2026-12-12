using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Automated capture verification (handbook §245): weaken a live target, capture it through the shared success path,
    /// then check the team list and the save file. Runs in the real Valley scene via `-capturetest`.</summary>
    public partial class EchoShots
    {
        IEnumerator CaptureTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1.0f);
            EchoTarget target = null;
            foreach (var t in EchoTarget.All) { if (t && t.name.Contains("雾影")) { target = t; break; } }
            if (!target) foreach (var t in EchoTarget.All) if (t && t.Hp > 0) { target = t; break; }
            if (!target) { Debug.Log("[CAPTEST] FAIL no target"); Application.Quit(); yield break; }

            int before = EchoTeam.Records.Count;
            // weaken through the real damage path until below the capture threshold
            for (int i = 0; i < 40 && target && target.Hp > target.maxHp * 0.2f; i++)
            {
                target.Hit(6, Vector3.forward);
                yield return new WaitForSeconds(0.05f);
            }
            if (!target || target.Hp <= 0) { Debug.Log("[CAPTEST] FAIL target died"); Application.Quit(); yield break; }
            string species = target.gameObject.name.Replace("(Clone)", "").Trim();
            bool ok = EchoCapture.CaptureNow(target);
            yield return new WaitForSeconds(0.4f);

            int after = EchoTeam.Records.Count;
            string savePath = Path.Combine(Application.persistentDataPath, "save.json");
            string json = File.Exists(savePath) ? File.ReadAllText(savePath) : "";
            bool inSave = json.Contains(species);
            bool pass = ok && after == before + 1 && inSave;
            Debug.Log($"[CAPTEST] species={species} before={before} after={after} inSave={inSave} result={(pass ? "PASS" : "FAIL")}");
            Debug.Log($"[CAPTEST] team={string.Join(",", EchoTeam.Records.ConvertAll(r => r.species + ":" + r.level))}");
            Application.Quit();
        }
    }
}
