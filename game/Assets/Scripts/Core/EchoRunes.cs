using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Noita-style sword enchantment runes stored in GameState (Items["rune_<id>"] &amp; Flags["eq_rune_<id>"]).</summary>
    public static class EchoRunes
    {
        public const int MaxSlots = 2;

        public readonly struct RuneDef
        {
            public readonly string id, name, tag, desc;
            public readonly Color tint;
            public RuneDef(string id, string name, string tag, string desc, Color tint)
            { this.id = id; this.name = name; this.tag = tag; this.desc = desc; this.tint = tint; }
        }

        public static readonly RuneDef[] All =
        {
            new RuneDef(
                "water_spread",
                "水润扩散石",
                "水连锁",
                "附魔剑击命中「潮湿」目标时，触发水润扩散：追加水属性追击并额外削减 1 点护盾。",
                new Color(0.45f, 0.85f, 1f)),
            new RuneDef(
                "heavy_break",
                "破势重击石",
                "破盾",
                "双手剑与重斩命中弱点或破盾目标时伤害 +30%，击破护盾额外回复 1 点 BP。",
                new Color(1f, 0.82f, 0.38f)),
            new RuneDef(
                "ember_spark",
                "余烬火花石",
                "火追击",
                "附魔剑击挥斩后溅射余烬火花，追加一次火属性小伤害并可探测火弱点。",
                new Color(1f, 0.56f, 0.34f)),
        };

        public static bool Has(string id)
        {
            var s = EchoStory.State;
            return s != null && !string.IsNullOrEmpty(id) && s.Items.TryGetValue("rune_" + id, out int c) && c > 0;
        }

        public static bool IsEquipped(string id)
        {
            return Has(id) && EchoStory.Has("eq_rune_" + id);
        }

        public static List<RuneDef> Owned()
        {
            var list = new List<RuneDef>();
            foreach (var r in All) if (Has(r.id)) list.Add(r);
            return list;
        }

        public static List<RuneDef> Equipped()
        {
            var list = new List<RuneDef>();
            foreach (var r in All) if (IsEquipped(r.id)) list.Add(r);
            return list;
        }

        public static bool Grant(string id, bool autoEquipIfFree = false)
        {
            var s = EchoStory.State;
            if (s == null || string.IsNullOrEmpty(id)) return false;
            bool first = !Has(id);
            s.Items["rune_" + id] = 1;
            if (autoEquipIfFree && Equipped().Count < MaxSlots && !IsEquipped(id))
                ToggleEquip(id, silent: true);
            return first;
        }

        public static bool ToggleEquip(string id, bool silent = false)
        {
            var s = EchoStory.State;
            if (s == null || !Has(id)) return false;
            string flag = "eq_rune_" + id;
            if (s.Flags.Contains(flag))
            {
                s.Flags.Remove(flag);
                return true;
            }
            if (Equipped().Count >= MaxSlots) return false;
            s.Flags.Add(flag);
            s.Fire("equip_first_rune");
            if (!silent) EchoSfx.Play("chip", 0.55f, 1.25f);
            return true;
        }

        public static string SynergySummary()
        {
            var eq = Equipped();
            if (eq.Count == 0) return "尚未装配词条石：双手剑仅使用基础物理剑术与弱魔法附魔。";
            var names = new List<string>(eq.Count);
            foreach (var r in eq) names.Add($"[{r.name} · {r.tag}]");
            return "当前联动：" + string.Join(" + ", names);
        }
    }
}
