using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Press C near a weakened wild EchoTarget to attempt a party capture. The party panel (T) is the page
    /// Assets/UI2/Resources/EchoUi/Party.uxml on the shared skin, mounted through EchoUi into the HUD's panel.</summary>
    public class EchoCapture : MonoBehaviour
    {
        const float Range = 3.5f;
        static bool bootstrapped;
        static EchoCapture instance;
        EchoPlayer player;
        bool attempting;

        public static bool IsOpen => instance && instance.showTeam;
        public static void TogglePanel() { if (instance) { instance.showTeam = !instance.showTeam; instance.Present(true); } }
        public static void ClosePanel() { if (instance && instance.showTeam) { instance.showTeam = false; instance.Present(true); } }

        public static void Bootstrap()
        {
            if (bootstrapped) return;
            bootstrapped = true;
            var host = new GameObject("EchoCapture");
            DontDestroyOnLoad(host);
            instance = host.AddComponent<EchoCapture>();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => TryAutoDeploy("scene-loaded");
        }

        static void TryAutoDeploy(string reason)
        {
            var state = EchoStory.State;
            if (state == null || state.DeployedId < 0 || state.Team == null || state.Team.Count <= state.DeployedId || EchoTeam.DeployedPet != null) return;
            bool ok = EchoTeam.Deploy(state.DeployedId);
            UnityEngine.Debug.Log($"[TEAM] auto-deploy trigger={reason} id={state.DeployedId} ok={ok}");
        }

        bool showTeam;
        VisualElement view, party, rows, closeBtn;
        Label potions, traps, empty;
        string teamSig;

        void Update()
        {
            if (!instance) instance = this;
            if (!player) player = FindFirstObjectByType<EchoPlayer>();
            var state = EchoStory.State;
            if (player && state != null && state.DeployedId >= 0 && state.Team != null && state.Team.Count > state.DeployedId && EchoTeam.DeployedPet == null)
                TryAutoDeploy("player-ready");
            if (EchoBattle.Active) { if (showTeam) ClosePanel(); return; }
            if (Input.GetKeyDown(KeyCode.H) && !EchoHud.InDialogue) { UsePotionFromUi(); }
            if (!EchoHud.InDialogue && Input.GetKeyDown(KeyCode.T)) { showTeam = !showTeam; Present(true); }
            if (showTeam && (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))) { ClosePanel(); return; }
            if (showTeam && state != null)
            {
                for (int k = 0; k < 7 && k < EchoTeam.Records.Count; k++)
                    if (Input.GetKeyDown(KeyCode.Alpha1 + k))
                        DeployAt(k);
                Draw();   // the potion count and the "出战" mark stay current while the panel is up
            }
            if (attempting || !player || EchoPlayer.Locked || EchoHud.MenuOpen || EchoHud.InDialogue || !Input.GetKeyDown(KeyCode.C)) return;

            EchoTarget nearest = null;
            float best = Range;
            foreach (var target in EchoTarget.All)
            {
                if (!IsCapturable(target) || target.Hp <= 0 || target.maxHp <= 0) continue;
                float distance = Vector3.Distance(player.transform.position, target.transform.position);
                if (distance < best) { best = distance; nearest = target; }
            }
            if (!nearest) return;
            float ratio = Mathf.Clamp01((float)nearest.Hp / nearest.maxHp);
            if (ratio > 0.35f) return;
            float chance = 0.35f + 0.5f * (1f - ratio);
            attempting = true;
            StartCoroutine(Resolve(nearest, chance));
        }

        void DeployAt(int k)
        {
            bool ok2 = EchoTeam.Deploy(k);
            if (ok2) EchoSfx.PlayUiActive(0.48f, 1.05f);
            else EchoSfx.Play("error", 0.55f);
            if (ok2 && k >= 0 && k < EchoTeam.Records.Count)
            {
                EchoHud.Toast("切换出战伙伴：" + EchoTeam.Records[k].species);
                EchoStory.Fire("open_party");
                teamSig = null;
                Draw();
            }
            UnityEngine.Debug.Log($"[TEAM] deploy index={k} ok={ok2} deployed={EchoTeam.DeployedId}");
        }

        void UsePotionFromUi()
        {
            bool okp = Items.TryUse("potion");
            EchoSfx.Play(okp ? "heal" : "error", 0.55f);
            EchoHud.Toast(okp ? "使用治疗药水：已恢复生命" : "无法使用（没有药水或生命已满）");
            teamSig = null;
            if (showTeam) Draw();
            UnityEngine.Debug.Log($"[ITEM] potion ok={okp} left={Items.Count("potion")}");
        }

        /// <summary>Show or hide the party page, mounting it on the first T. Supports both keyboard and mouse.</summary>
        void Present(bool playSfx = false)
        {
            if (view == null)
            {
                view = EchoUi.Mount(this, "EchoUi/Party");
                if (view == null) return;
                party = view.Q("party");
                rows = view.Q("rows");
                empty = view.Q<Label>("empty");
                potions = view.Q<Label>("potions"); traps = view.Q<Label>("traps");
                closeBtn = view.Q("party-close");
                if (party != null) party.pickingMode = PickingMode.Position;
                if (potions != null)
                {
                    potions.pickingMode = PickingMode.Position;
                    potions.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                    potions.RegisterCallback<ClickEvent>(_ => UsePotionFromUi());
                }
                if (closeBtn != null)
                {
                    closeBtn.pickingMode = PickingMode.Position;
                    closeBtn.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                    closeBtn.RegisterCallback<ClickEvent>(_ => ClosePanel());
                }
                EchoUi.Show(party, false);
            }
            if (showTeam) { EchoStory.Fire("open_party"); EchoRunePanel.ClosePanel(); }
            EchoUi.Show(party, showTeam);
            if (showTeam) Draw();
            if (playSfx) EchoSfx.Play(showTeam ? "ui_open" : "ui_close", 0.45f);
        }

        /// <summary>Counters every frame, the rows only when the party actually changed (a signature, so no churn).</summary>
        void Draw()
        {
            if (view == null || rows == null || EchoStory.State == null) return;
            var recs = EchoTeam.Records;
            potions.text = $"治疗药水 x{Items.Count("potion")}（点击治疗）";
            traps.text = $"共鸣捕捉符 x{Items.Count("trap")}";
            EchoUi.Show(empty, recs.Count == 0);
            string sig = $"{Items.Count("potion")}|{Items.Count("trap")}|{EchoTeam.DeployedId}";
            for (int i = 0; i < recs.Count; i++) sig += $"|{recs[i].species} {recs[i].level} {recs[i].exp}";
            if (sig == teamSig) return;
            teamSig = sig;
            rows.Clear();
            for (int i = 0; i < recs.Count; i++)
            {
                int idx = i;
                var row = EchoUi.Box(rows, "party-row ui-btn");
                row.pickingMode = PickingMode.Position;
                row.EnableInClassList("on", i == EchoTeam.DeployedId);   // gold name and the 出战 tag, the skin's selected state
                EchoUi.Text(row, (i + 1).ToString(), "key key-s");
                EchoUi.Text(row, $"{recs[i].species} Lv.{recs[i].level} (经验 {recs[i].exp}/{EchoGrowth.ExpToNext(recs[i].level)})", "party-name");
                EchoUi.Text(row, i == EchoTeam.DeployedId ? "已出战" : "点击出战", "party-tag");
                row.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                row.RegisterCallback<ClickEvent>(_ => DeployAt(idx));
            }
        }

        /// <summary>Only wild shade/monster targets are capturable. Training stumps are always excluded.</summary>
        public static bool IsCapturable(EchoTarget target)
        {
            if (!target) return false;
            string targetName = target.gameObject.name.Replace("(Clone)", "").Trim();
            if (targetName.StartsWith("训练桩")) return false;
            return targetName.Contains("雾影") || targetName.Contains("野怪") || targetName.Contains("苔绒团")
                || targetName.Contains("晶鸣鸟") || targetName.Contains("星痕狐") || targetName.Contains("岩壳龟") || targetName.Contains("孢子花兽");
        }

        /// <summary>Shared success path; also used by the automated capture test.</summary>
        public static bool CaptureNow(EchoTarget target, string species = null)
        {
            if (!IsCapturable(target))
            {
                if (target) Debug.LogWarning($"[CAPTURE] rejected non-wild target={target.name}");
                return false;
            }
            if (!Items.TryConsume("trap"))
            {
                target.Popup("没有捕兽夹！", Color.white);
                return false;
            }
            species = string.IsNullOrEmpty(species) ? target.gameObject.name.Replace("(Clone)", "").Trim() : species;
            EchoTeam.Add(species);
            EchoStory.Fire("captured_" + species);
            target.Popup("捕获成功！", new Color(0.65f, 1f, 0.78f));
            EchoSfx.Play("success", 0.7f);
            UnityEngine.Object.Destroy(target.gameObject);
            return true;
        }

        System.Collections.IEnumerator Resolve(EchoTarget target, float chance)
        {
            float elapsed = 0f;
            while (elapsed < 0.3f)
            {
                if (!target) { attempting = false; yield break; }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            if (!target || !IsCapturable(target) || target.Hp <= 0) { attempting = false; yield break; }
            string species = target.gameObject.name.Replace("(Clone)", "").Trim();
            bool success = Random.value < chance;
            Debug.Log($"[CAPTURE] species={species} chance={chance:0.000} result={(success ? "success" : "failed")}");
            if (success) CaptureNow(target, species);
            else target.Popup("挣脱了", new Color(1f, 0.7f, 0.55f));
            attempting = false;
        }
    }
}
