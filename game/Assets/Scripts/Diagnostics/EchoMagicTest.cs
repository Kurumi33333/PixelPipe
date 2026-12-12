using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Magic verification (handbook §254): each form fires at a fresh 岩背 from a fixed origin and direction,
    /// expecting base damage only (Wave 8, Orb 14, Bolt 26). No pets, no enemy AI, no lingering state.</summary>
    public partial class EchoShots
    {
        IEnumerator MagicTest(string dir)
        {
            Application.runInBackground = true;
            yield return new WaitForSeconds(1.5f);
            var player = FindFirstObjectByType<EchoPlayer>();
            var magic = player ? player.GetComponent<EchoFreeMagic>() : null;
            if (!magic && player) magic = player.gameObject.AddComponent<EchoFreeMagic>();
            if (!player || !magic) { Debug.Log("[MAGIC] FAIL no player/magic"); Application.Quit(); yield break; }
            foreach (var e in FindObjectsByType<EchoEnemy>(FindObjectsSortMode.None)) e.enabled = false;
            foreach (var pet in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) pet.enabled = false;

            Vector3 origin = new Vector3(50f, 0f, -20f);
            player.transform.position = origin;
            yield return new WaitForSeconds(0.4f);

            int[] expected = { 8, 14, 26 };
            string[] names = { "wave", "orb", "bolt" };
            float[][] inputs = { new[] { 0.2f, 0.2f }, new[] { 0.5f, 0.5f }, new[] { 0.9f, 0.9f } };
            bool all = true;
            for (int i = 0; i < 3; i++)
            {
                var go = EchoWildSpecies.SpawnStoneback(origin + new Vector3(4f, 0f, 0f));
                foreach (var old in FindObjectsByType<EchoFreeWaterShot>(FindObjectsSortMode.None)) Destroy(old.gameObject);
                var target = go ? go.GetComponent<EchoTarget>() : null;
                if (!target) { Debug.Log($"[MAGIC] {names[i]} FAIL no target"); all = false; continue; }
                yield return new WaitForSeconds(0.4f);
                target.SetHp(120);
                float before = target.Hp;
                Vector3 aim = (target.transform.position - origin).normalized;
                string form = magic.TestCast(inputs[i][0], inputs[i][1], aim);
                yield return new WaitForSeconds(1.4f);
                float after = target ? target.Hp : 0f;
                int dealt = Mathf.RoundToInt(before - after);
                bool ok = dealt == expected[i];
                all &= ok;
                Debug.Log($"[MAGIC] form={form} target={target.name} hp {before}->{after} dealt={dealt} expected={expected[i]} {(ok ? "PASS" : "FAIL")}");
                if (go) Object.Destroy(go);
                yield return new WaitForSeconds(0.3f);
            }
            Debug.Log($"[MAGIC] RESULT {(all ? "PASS" : "FAIL")}");
            Application.Quit();
        }
    }
}
