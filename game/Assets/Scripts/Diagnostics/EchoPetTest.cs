using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Automated pet loop check (handbook §246): capture -> deploy -> fight to a kill -> exp -> save round-trip.
    /// Scripted input only; all state changes go through the real Team/Capture/Growth systems.</summary>
    public partial class EchoShots
    {
        IEnumerator PetTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1.2f);
            int before = EchoTeam.Records.Count;

            // 1) capture: weaken the nearest live target through the real damage path
            EchoTarget t1 = null;
            foreach (var t in EchoTarget.All) if (t && t.Hp > 0) { t1 = t; break; }
            if (!t1) { Debug.Log("[PETTEST] FAIL no target"); Application.Quit(); yield break; }
            for (int i = 0; i < 40 && t1 && t1.Hp > t1.maxHp * 0.2f; i++) { t1.Hit(6, Vector3.forward); yield return new WaitForSeconds(0.04f); }
            if (!t1 || t1.Hp <= 0) { Debug.Log("[PETTEST] FAIL first target died"); Application.Quit(); yield break; }
            EchoCapture.CaptureNow(t1);
            yield return new WaitForSeconds(0.4f);
            Debug.Log($"[PETTEST] captured team={EchoTeam.Records.Count} (before={before})");

            // 2) deploy the new pet
            bool deployed = EchoTeam.Deploy(EchoTeam.Records.Count - 1);
            yield return new WaitForSeconds(0.5f);
            var pet = EchoTeam.DeployedPet;
            Debug.Log($"[PETTEST] deploy ok={deployed} pet={(pet ? pet.name : "null")} pos={(pet ? pet.transform.position.ToString() : "-")}");

            // 3) kill a second target while the pet is out, exp should be granted once
            EchoTarget t2 = null;
            foreach (var t in EchoTarget.All) if (t && t.Hp > 0) { t2 = t; break; }
            int expBefore = EchoTeam.Records[EchoTeam.ActiveIndex].exp;
            if (t2) { for (int i = 0; i < 30 && t2 && t2.Hp > 0; i++) { t2.Hit(12, Vector3.forward); yield return new WaitForSeconds(0.06f); } yield return new WaitForSeconds(0.6f); }
            var rec = EchoTeam.Records[EchoTeam.ActiveIndex];
            Debug.Log($"[PETTEST] after kill lv={rec.level} exp={rec.exp} (was {expBefore}) hp={rec.curHp}");

            // 4) save round trip
            string json = EchoStory.State.ToJson();
            var copy = new GameState(); copy.FromJson(json);
            bool persist = copy.Team.Count == EchoTeam.Records.Count && copy.DeployedId == EchoTeam.DeployedId;
            Debug.Log($"[PETTEST] save team={copy.Team.Count} deployed={copy.DeployedId} persist={persist}");

            bool pass = deployed && pet != null && rec.exp > expBefore && persist;
            Debug.Log($"[PETTEST] RESULT {(pass ? "PASS" : "FAIL")}");
            Application.Quit();
        }
    }
}
