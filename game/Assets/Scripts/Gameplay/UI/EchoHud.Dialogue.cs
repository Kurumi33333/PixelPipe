using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Dialogue branch choices, character pixel portraits inside the parchment bubble, and HUD shortcut bindings.</summary>
    public partial class EchoHud
    {
        VisualElement bubblePortraitBox;
        Image bubblePortraitImg;
        VisualElement choicesWrap;
        readonly List<VisualElement> choiceBtns = new();
        readonly List<Label> choiceLabs = new();
        readonly List<EchoVec.Gfx> choiceGfx = new();
        int choiceSel;
        bool inReply;

        static readonly Dictionary<string, string> SpeakerAlias = new()
        {
            ["梅莉娅"] = "melia",
            ["雷纳德"] = "renard",
            ["卢卡"] = "luka",
            ["艾薇娜"] = "aivina",
            ["主角"] = "protagonist",
        };

        void BindDialogueExtras()
        {
            var rowR = hud?.Q("hint-row-r");
            if (rowR != null)
            {
                TrackHover(rowR);
                rowR.RegisterCallback<ClickEvent>(_ =>
                {
                    if (!talking && !EchoBattle.Active) EchoRunePanel.TogglePanel();
                });
            }
            if (!portrait && player)
            {
                var sr = player.GetComponentInChildren<SpriteRenderer>();
                if (sr && sr.sprite)
                {
                    portrait = sr.sprite;
                    SetHead(hud?.Q<Image>("card-head"), portrait);
                }
            }
        }

        void BuildDialogueExtras()
        {
            if (bubbleWrap == null) return;
            bubblePortraitBox = new VisualElement { name = "dlg-bubble-portrait", pickingMode = PickingMode.Ignore };
            bubblePortraitBox.style.position = Position.Absolute;
            bubblePortraitBox.style.backgroundColor = new Color(0.18f, 0.14f, 0.11f, 0.92f);
            bubblePortraitBox.style.borderLeftWidth = bubblePortraitBox.style.borderRightWidth = 2f;
            bubblePortraitBox.style.borderTopWidth = bubblePortraitBox.style.borderBottomWidth = 2f;
            bubblePortraitBox.style.borderLeftColor = bubblePortraitBox.style.borderRightColor =
            bubblePortraitBox.style.borderTopColor = bubblePortraitBox.style.borderBottomColor = new Color(0.141f, 0.114f, 0.094f, 0.95f);
            bubblePortraitBox.style.overflow = Overflow.Hidden;
            bubbleWrap.Add(bubblePortraitBox);

            bubblePortraitImg = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
            bubblePortraitImg.style.width = Length.Percent(100f);
            bubblePortraitImg.style.height = Length.Percent(100f);
            bubblePortraitBox.Add(bubblePortraitImg);

            choicesWrap = new VisualElement { name = "dlg-choices", pickingMode = PickingMode.Ignore };
            choicesWrap.style.position = Position.Absolute;
            bubbleWrap.Add(choicesWrap);
            Show(bubblePortraitBox, false);
            Show(choicesWrap, false);
        }

        void ResetDialogueExtras()
        {
            choiceSel = 0;
            inReply = false;
            Show(choicesWrap, false);
            Show(bubblePortraitBox, false);
        }

        bool HasPendingChoices => !inReply && entry != null && entry.choices != null && entry.choices.Length > 0 && !typing && li >= lines.Length - 1;

        bool UpdateDialogueChoices()
        {
            if (!HasPendingChoices) return false;
            int n = entry.choices.Length;
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow))
            {
                choiceSel = (choiceSel + n - 1) % n;
                EchoSfx.PlayUiHover();
            }
            else if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))
            {
                choiceSel = (choiceSel + 1) % n;
                EchoSfx.PlayUiHover();
            }
            else if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space))
            {
                PickDialogueChoice(choiceSel);
            }
            return true;
        }

        void PickDialogueChoice(int idx)
        {
            if (entry == null || entry.choices == null || idx < 0 || idx >= entry.choices.Length) return;
            var ch = entry.choices[idx];
            EchoSfx.PlayUiActive(0.45f, 1.06f);
            if (!string.IsNullOrEmpty(ch.fire))
            {
                if (ch.fire == "rest_campfire") EchoRoom01Director.RestAtCampfire();
                else EchoStory.Fire(ch.fire);
            }
            if (ch.reply != null && ch.reply.Length > 0)
            {
                inReply = true;
                lines = ch.reply;
                li = 0;
                typed = 0f;
                typing = true;
                Show(choicesWrap, false);
                return;
            }
            FinishDialogue();
        }

        void FinishDialogue()
        {
            var who = talking;
            talking = null;
            EchoPlayer.Locked = false;
            if (who) who.Hold(false, player.position);
            if (entry != null && !string.IsNullOrEmpty(entry.fire)) EchoStory.Fire(entry.fire);
            entry = null;
            ResetDialogueExtras();
            EchoSfx.PlayUiClose(0.32f);
        }

        Sprite ResolveSpeakerSprite(string who)
        {
            if (string.IsNullOrEmpty(who)) return null;
            if (who == EchoStory.PlayerName || who == "主角")
            {
                if (portrait) return portrait;
                var psr = player ? player.GetComponentInChildren<SpriteRenderer>() : null;
                return psr ? psr.sprite : null;
            }
            if (talking)
            {
                var sr = talking.GetComponentInChildren<SpriteRenderer>();
                if (sr && sr.sprite && talking.title == who) return sr.sprite;
            }
            if (SpeakerAlias.TryGetValue(who, out string goName))
            {
                var go = GameObject.Find(goName);
                var sr = go ? go.GetComponentInChildren<SpriteRenderer>() : null;
                if (sr && sr.sprite) return sr.sprite;
            }
            return null;
        }

        void DrawDialogueExtras(float bx, float by, float bw, float bh, bool hasHeader)
        {
            if (bubblePortraitBox != null)
            {
                string who = dlgWho != null ? dlgWho.text : "";
                var sp = hasHeader ? ResolveSpeakerSprite(who) : null;
                bool showPort = sp != null;
                Show(bubblePortraitBox, showPort);
                if (showPort)
                {
                    bubblePortraitBox.style.left = bx - 74f;
                    bubblePortraitBox.style.top = by + 6f;
                    bubblePortraitBox.style.width = 64f;
                    bubblePortraitBox.style.height = 64f;
                    SetHead(bubblePortraitImg, sp);
                }
            }

            if (choicesWrap == null) return;
            bool showChoices = HasPendingChoices;
            Show(choicesWrap, showChoices);
            if (!showChoices) return;

            var choices = entry.choices;
            float cw = Mathf.Clamp(bw - 24f, 280f, 480f);
            float cx = bx + (bw - cw) * 0.5f;
            float cy = by + bh + 12f;
            const float rowH = 38f;
            const float gap = 6f;
            choicesWrap.style.left = cx;
            choicesWrap.style.top = cy;
            choicesWrap.style.width = cw;
            choicesWrap.style.height = choices.Length * (rowH + gap);

            while (choiceBtns.Count < choices.Length)
            {
                int k = choiceBtns.Count;
                var row = new VisualElement { pickingMode = PickingMode.Position };
                row.style.position = Position.Absolute;
                row.style.left = 0f;
                row.style.width = cw;
                row.style.height = rowH;
                var gfx = new EchoVec.Gfx();
                row.Add(gfx);
                var lab = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                lab.style.position = Position.Absolute;
                lab.style.left = 14f;
                lab.style.top = 0f;
                lab.style.right = 14f;
                lab.style.height = rowH;
                lab.style.fontSize = 18;
                lab.style.unityTextAlign = TextAnchor.MiddleLeft;
                EchoVec.FontOn(lab);
                row.Add(lab);
                row.RegisterCallback<PointerEnterEvent>(_ => { if (choiceSel != k) { choiceSel = k; EchoSfx.PlayUiHover(); } });
                row.RegisterCallback<ClickEvent>(_ => PickDialogueChoice(k));
                choicesWrap.Add(row);
                choiceBtns.Add(row);
                choiceLabs.Add(lab);
                choiceGfx.Add(gfx);
            }

            for (int i = 0; i < choiceBtns.Count; i++)
            {
                bool active = i < choices.Length;
                Show(choiceBtns[i], active);
                if (!active) continue;
                bool selOn = i == choiceSel;
                choiceBtns[i].style.top = i * (rowH + gap);
                choiceBtns[i].style.width = cw;
                choiceLabs[i].text = (selOn ? "▸ " : "  ") + choices[i].label;
                choiceLabs[i].style.color = selOn ? new Color(1f, 0.92f, 0.56f, 1f) : new Color(0.141f, 0.114f, 0.094f, 1f);
                var g = choiceGfx[i];
                g.At(0f, 0f, cw, rowH);
                bool on = selOn;
                float cw0 = cw;
                g.draw = (p, w, h) =>
                {
                    var fill = on ? new Color(0.14f, 0.12f, 0.10f, 0.95f) : new Color(0.875f, 0.843f, 0.776f, 0.97f);
                    var rim = on ? new Color(1f, 0.82f, 0.42f, 0.95f) : new Color(0.141f, 0.114f, 0.094f, 0.92f);
                    EchoVec.Poly(p, EchoVec.Cham(0f, 0f, cw0, rowH, 6f, 6f, 6f, 6f), fill, rim, on ? 2.0f : 1.5f);
                };
                g.MarkDirtyRepaint();
            }
        }
    }
}
