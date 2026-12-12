using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Command line growth and party identity check, enabled with -lvtest.</summary>
    public partial class EchoShots
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartLevelTestFromArgs()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-lvtest") < 0) return;
            var host = new GameObject("EchoLevelTest");
            DontDestroyOnLoad(host);
            host.AddComponent<EchoLevelTestRunner>();
        }
    }

    sealed class EchoLevelTestRunner : MonoBehaviour
    {
        IEnumerator Start()
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1f);
            var state = EchoStory.State;
            state.Team.Clear();
            state.DeployedId = -1;
            EchoTeam.Recall();
            var first = EchoTeam.Add("雾影_小");
            int firstIndex = state.Team.Count - 1;
            bool deployed = EchoTeam.Deploy(firstIndex);
            Report("deploy", deployed && EchoTeam.DeployedPet, $"ok={deployed} resource=Resources/Pets/{first.species}");
            if (!deployed || !EchoTeam.DeployedPet)
            {
                Debug.Log("[LVTEST] SUMMARY FAIL");
                Application.Quit();
                yield break;
            }

            bool killedBoth = true;
            for (int kill = 0; kill < 2; kill++)
            {
                EchoTarget target = null;
                foreach (var candidate in EchoTarget.All)
                    if (candidate && candidate.Hp > 0 && EchoCapture.IsCapturable(candidate)) { target = candidate; break; }
                if (!target) { killedBoth = false; break; }
                target.Hit(target.Hp + 1, Vector3.forward);
                yield return new WaitForSeconds(0.55f);
            }
            bool leveled = first.level == 2 && first.exp == 4;
            bool statsApplied = first.curHp == EchoGrowth.MaxHp(2) && EchoGrowth.Atk(first.level) == 10;
            Report("twoWildKillsLevel2", killedBoth && leveled, $"kills={killedBoth} level={first.level} exp={first.exp} expectedLevel=2 expectedExp=4");
            Report("levelStats", statsApplied, $"curHp={first.curHp}/{EchoGrowth.MaxHp(2)} atk={EchoGrowth.Atk(first.level)} expectedAtk=10");

            var reloaded = new GameState();
            reloaded.FromJson(state.ToJson());
            var savedFirst = reloaded.Team.Count > firstIndex ? reloaded.Team[firstIndex] : null;
            bool persisted = savedFirst != null && savedFirst.id == first.id && savedFirst.level == first.level && savedFirst.exp == first.exp;
            Report("saveReloadLevel", persisted, $"level={(savedFirst != null ? savedFirst.level : -1)} exp={(savedFirst != null ? savedFirst.exp : -1)}");

            var second = EchoTeam.Add(first.species);
            int secondIndex = state.Team.Count - 1;
            second.curHp = 23;
            EchoGrowth.Grant(second, 5);
            bool distinct = first.id != second.id;
            bool separated = second.exp == 5 && first.exp == 4 && second.curHp == 23 && first.curHp == EchoGrowth.MaxHp(2);
            Report("sameSpeciesDistinctState", distinct && separated, $"id1={first.id} id2={second.id} xp1={first.exp} xp2={second.exp} hp1={first.curHp} hp2={second.curHp}");

            bool switched = EchoTeam.Deploy(secondIndex);
            yield return null;
            int livePets = FindObjectsByType<EchoPet>(FindObjectsSortMode.None).Length;
            bool switchOk = switched && EchoTeam.DeployedId == secondIndex && EchoTeam.DeployedPet && EchoTeam.DeployedPet.species == second.species && livePets == 1;
            Report("deploymentSwitchNoDuplicates", switchOk, $"deployedId={EchoTeam.DeployedId} expected={secondIndex} livePets={livePets}");
            bool all = deployed && killedBoth && leveled && statsApplied && persisted && distinct && separated && switchOk;
            Debug.Log($"[LVTEST] SUMMARY {(all ? "PASS" : "FAIL")}");
            Application.Quit();
        }

        static void Report(string item, bool pass, string value) => Debug.Log($"[LVTEST] RESULT {(pass ? "PASS" : "FAIL")} item={item} value={value}");
    }
}
