using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Cross-process pet persistence test (handbook §247). Phase 1 (`-pettest2`): capture, deploy, save.
    /// Phase 2 (`-pettest2v`): fresh process, verify the deployed pet was restored with the same identity.</summary>
    public partial class EchoShots
    {
        IEnumerator Pet2Save(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1.5f);
            EchoTarget target = null;
            foreach (var t in EchoTarget.All) if (t && t.Hp > 0 && EchoCapture.IsCapturable(t)) { target = t; break; }
            if (!target) { Debug.Log("[PET2] FAIL no capturable wild target"); Application.Quit(); yield break; }
            for (int i = 0; i < 40 && target && target.Hp > target.maxHp * 0.2f; i++) { target.Hit(6, Vector3.forward); yield return new WaitForSeconds(0.04f); }
            if (!target || target.Hp <= 0) { Debug.Log("[PET2] FAIL target died"); Application.Quit(); yield break; }
            EchoCapture.CaptureNow(target);
            yield return new WaitForSeconds(0.4f);
            int idx = EchoTeam.Records.Count - 1;
            bool dep = EchoTeam.Deploy(idx);
            yield return new WaitForSeconds(0.5f);
            var rec = EchoTeam.Records[idx];
            new SaveService(EchoStory.State).Save();
            Debug.Log($"[PET2] saved id={rec.id} species={rec.species} lv={rec.level} exp={rec.exp} hp={rec.curHp} idx={idx} deployed={dep} pet={(EchoTeam.DeployedPet ? EchoTeam.DeployedPet.name : "null")}");
            Application.Quit();
        }

        IEnumerator Pet2Verify(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(3.0f);
            var st = EchoStory.State;
            var pet = EchoTeam.DeployedPet;
            string savedLine = "";
            var savePath = Path.Combine(Application.persistentDataPath, "save.json");
            if (File.Exists(savePath)) savedLine = File.ReadAllText(savePath);
            bool has = st != null && st.DeployedId >= 0 && st.Team.Count > st.DeployedId;
            var rec = has ? st.Team[st.DeployedId] : null;
            bool match = pet != null && rec != null && pet.name.Contains(rec.species) && pet.level == rec.level;
            Debug.Log($"[PET2V] deployedId={(st != null ? st.DeployedId : -1)} team={st?.Team.Count ?? 0} pet={(pet ? pet.name : "NULL")} lv={(rec != null ? rec.level : -1)} exp={(rec != null ? rec.exp : -1)} hp={(rec != null ? rec.curHp : -1)} saveHasTeam={savedLine.Contains("\"team\"")}");
            Debug.Log($"[PET2V] RESULT {(match ? "PASS" : "FAIL")}");
            Application.Quit();
        }
    }
}
