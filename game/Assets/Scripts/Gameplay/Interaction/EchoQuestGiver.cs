using UnityEngine;

namespace EchoDemo
{
    /// <summary>Mia, the meadow quest giver. Walk close and press E to accept or turn in quests.</summary>
    public class EchoQuestGiver : MonoBehaviour
    {
        static EchoQuestGiver instance;
        EchoPlayer player; float said;

        public static void Boot()
        {
            if (instance || !EchoTerrain.Active) return;
            var pos = new Vector3(-11.5f, 0f, -8.5f);
            pos.y = EchoTerrain.Height(pos.x, pos.z);
            var go = new GameObject("罗伊德");
            go.transform.position = pos;
            var body = EchoLife.Body(null, go.transform);
            var sr = body.GetComponentInChildren<SpriteRenderer>();
            if (sr) sr.color = new Color(1f, 0.88f, 0.68f);
            var playerRef = FindFirstObjectByType<EchoPlayer>();
            var sh = playerRef ? playerRef.transform.Find("shadow") : null;
            if (sh) { var s = Instantiate(sh.gameObject, go.transform); s.name = "shadow"; }
            var it = go.AddComponent<EchoInteractable>();
            it.id = "quest_lloyd"; it.title = "罗伊德（草甸委托）"; it.verb = "委托"; it.radius = 2.4f; it.promptHeight = 2.5f;
            instance = go.AddComponent<EchoQuestGiver>();
        }

        void Update()
        {
            if (!player) player = FindFirstObjectByType<EchoPlayer>();
            if (!player || Time.time < said || EchoHud.InDialogue || EchoHud.MenuOpen || EchoShopkeeper.IsOpen || Vector3.Distance(player.transform.position, transform.position) > 2.4f) return;
            if (!Input.GetKeyDown(KeyCode.E)) return;
            said = Time.time + 0.4f;
            EchoHud.Close();
            if (EchoQuest.Ready)
            {
                EchoQuest.Complete();
                EchoSay.Show(transform, "罗伊德：草甸安静了，这些捕捉符与伤药请收好。", new Color(0.8f, 1f, 0.8f), 2.6f, 3f);
                EchoHud.Toast("支线完成：草甸调查");
            }
            else if (EchoQuest.RareReady)
            {
                EchoQuest.CompleteRare();
                EchoSay.Show(transform, "罗伊德：鸣苔林地深处确实有深层雾影的波动，这 2 枚捕捉符和药水给你防身。", new Color(0.8f, 1f, 0.8f), 2.6f, 3f);
                EchoHud.Toast("支线完成：稀有目击（捕捉符 +2，药水 +1）");
            }
            else
            {
                EchoQuest.Accept();
                EchoSay.Show(transform, "罗伊德：" + EchoQuest.Offer(), Color.white, 2.6f, 3.2f);
            }
            Debug.Log($"[QUEST] interact status={EchoQuest.Status} potion={Items.Count("potion")} trap={Items.Count("trap")} leaf={Items.Count("leaf")}");
        }
    }
}
