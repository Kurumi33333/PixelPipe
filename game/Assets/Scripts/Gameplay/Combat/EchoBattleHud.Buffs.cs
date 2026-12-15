using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Battle HUD extensions: first-fight tutorial bar, sword enchantment/buff pills, and wet status chips.</summary>
    public sealed partial class EchoBattle
    {
        Gfx tutBg;
        Label tutLab;
        string tutSig;
        readonly List<(Gfx bg, Label lab, string sig)> buffPills = new();
        readonly List<(string text, Color col)> heroBuffScratch = new();

        static string HeroCmdName(Member cur, int i)
        {
            if (cur != null && cur.hero && i == 1) return "剑技/魔";
            return CmdName[i];
        }

        void HudBuildBuffs()
        {
            if (topLayer == null) return;
            tutBg = new Gfx();
            topLayer.Add(tutBg);
            Show(tutBg, false);
            tutLab = Lab(topLayer, 15, new Color(1f, 0.94f, 0.72f, 1f), TextAnchor.MiddleCenter, 0.8f);
            Show(tutLab, false);
        }

        void EnsureBuffPill(int idx)
        {
            while (buffPills.Count <= idx)
            {
                var bg = new Gfx();
                topLayer.Add(bg);
                var lab = Lab(topLayer, 12, Crm, TextAnchor.MiddleCenter, 0.6f);
                Show(bg, false);
                Show(lab, false);
                buffPills.Add((bg, lab, ""));
            }
        }

        void HudUpdateBuffs(float W, float H, Camera cam, float s)
        {
            if (tutBg == null || tutLab == null) return;
            bool heroMenuOn = (phase == Phase.Menu || phase == Phase.Magic || phase == Phase.Target) && cur != null && cur.hero;
            string tip = heroMenuOn ? GetBattleTutorialTip() : null;
            bool showTut = !string.IsNullOrEmpty(tip);
            Show(tutBg, showTut);
            Show(tutLab, showTut);
            if (showTut)
            {
                float tw = Mathf.Clamp(tip.Length * 18f + 48f, 380f, 680f);
                float tx = (W - tw) * 0.5f, ty = 104f, th = 32f;
                tutBg.At(tx, ty, tw, th);
                if (tutSig != tip)
                {
                    tutSig = tip;
                    float w0 = tw;
                    tutBg.draw = (p, w, h) =>
                    {
                        Poly(p, Cham(0f, 0f, w0, th, 8f, 8f, 8f, 8f), new Color(0.04f, 0.045f, 0.065f, 0.90f), new Color(1f, 0.82f, 0.42f, 0.85f), 1.4f);
                    };
                    tutBg.MarkDirtyRepaint();
                }
                Txt_(tutLab, tip);
                Place(tutLab, tx + 10f, ty, tw - 20f, th);
            }

            int pillIdx = 0;
            if (cam)
            {
                var heroMem = party.Find(m => m != null && m.hero && m.Alive && m.tr);
                if (heroMem != null)
                {
                    GetHeroActiveBuffLabels(heroBuffScratch);
                    if (heroBuffScratch.Count > 0)
                    {
                        var sp = cam.WorldToScreenPoint(heroMem.tr.position + Vector3.up * 2.05f);
                        if (sp.z > 0f)
                        {
                            float cx = sp.x / s, cy = (Screen.height - sp.y) / s - 28f;
                            for (int i = 0; i < heroBuffScratch.Count; i++)
                            {
                                var b = heroBuffScratch[i];
                                DrawBuffPill(pillIdx++, cx - 44f, cy - i * 24f, 88f, 20f, b.text, b.col);
                            }
                        }
                    }
                }

                foreach (var f in foes)
                {
                    if (f == null || !f.Alive || !f.tr) continue;
                    int wet = GetFoeWetTurns(f);
                    if (wet <= 0) continue;
                    if (BodyRect(f, cam, s, out var br))
                    {
                        float px = br.center.x - 36f;
                        float py = Mathf.Min(H - 22f, br.yMax + 50f);
                        DrawBuffPill(pillIdx++, px, py, 72f, 20f, $"潮湿·{wet}", ElemCol[Water]);
                    }
                }
            }

            for (int i = pillIdx; i < buffPills.Count; i++)
            {
                Show(buffPills[i].bg, false);
                Show(buffPills[i].lab, false);
            }
        }

        void DrawBuffPill(int idx, float x, float y, float w, float h, string text, Color accent)
        {
            EnsureBuffPill(idx);
            var item = buffPills[idx];
            Show(item.bg, true);
            Show(item.lab, true);
            item.bg.At(x, y, w, h);
            string sig = $"{w:0}|{h:0}|{ColorUtility.ToHtmlStringRGBA(accent)}";
            if (item.sig != sig)
            {
                item.sig = sig;
                float w0 = w, h0 = h;
                Color rim = accent;
                item.bg.draw = (p, pw, ph) =>
                {
                    Poly(p, Cham(0f, 0f, w0, h0, 4f, 4f, 4f, 4f), new Color(0.05f, 0.06f, 0.09f, 0.92f), rim, 1.3f);
                };
                item.bg.MarkDirtyRepaint();
                buffPills[idx] = item;
            }
            item.lab.style.color = Color.Lerp(Crm, accent, 0.45f);
            Txt_(item.lab, text);
            Place(item.lab, x + 2f, y, w - 4f, h);
        }
    }
}
