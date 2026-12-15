using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Quest state and dialogue content for 雾灯谷 (Mistlamp Valley). Everything is flags: talking, inspecting, collecting and
    /// entering areas fire events (flags); the quest tracker shows the first step whose flag is not set yet, and a dialogue
    /// entry is picked by the flags it needs / must not have. Lines are "speaker|text".</summary>
    public static class EchoStory
    {
        /// <summary>The mutable playthrough (flags, counters). Content below stays static data; state lives in GameState and is bound by the DI root.</summary>
        public static GameState State { get; private set; } = Bind(new GameState());
        public static event System.Action<string> Fired;   // every newly set flag (HUD toasts, tracker refresh)
        static GameState bound;
        public static GameState Bind(GameState s) { if (bound != null) bound.Fired -= Relay; bound = s; s.Fired += Relay; State = s; return s; }
        static void Relay(string f) => Fired?.Invoke(f);

        public static readonly string[] PresetNames = { "鲁迪", "艾尔", "诺亚", "希尔" };
        public static string PlayerName
        {
            get => State != null && !string.IsNullOrWhiteSpace(State.PlayerName) ? State.PlayerName : "鲁迪";
            set { if (State != null && !string.IsNullOrWhiteSpace(value)) State.PlayerName = value.Trim(); }
        }
        public static string Format(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string name = PlayerName;
            return text.Replace("{player}", name);
        }

        static readonly Dictionary<string, Vector3> anchorTargets = new();
        public static void SetAnchorTarget(string key, Vector3 pos) { if (!string.IsNullOrEmpty(key)) anchorTargets[key] = pos; }
        public static bool TryGetAnchorTarget(string key, out Vector3 pos) => anchorTargets.TryGetValue(key, out pos);

        public class Step { public string text, flag, target; public int need; public string counter; }
        public class Quest { public string title, startsAfter; public Step[] steps; }

        public static readonly Quest[] Quests =
        {
            new Quest { title = "第一幕·晨间小院与双手剑", steps = new[] {
                new Step { text = "推开家门，与院前的母亲梅莉娅打声招呼", flag = "talk_mother", target = "npc_mother" },
                new Step { text = "找营火旁的父亲雷纳德领取双手剑，学习体术与剑术", flag = "talk_father", target = "npc_father" },
                new Step { text = "去东侧石阶口找挚友卢卡，听他说上边林子里的新奇宠物", flag = "talk_luka", target = "npc_luka" },
            } },
            new Quest { title = "第二幕·上坡捉宠与附魔词条", startsAfter = "talk_luka", steps = new[] {
                new Step { text = "上东侧石阶与新奇宠物战斗：弱魔法附魔 → 双手剑重斩破盾 → 捕捉符收服", flag = "first_capture", target = "@5,18.8" },
                new Step { text = "带着刚收服的伙伴，去上层草坡西角调查被枯藤封住的宝箱", flag = "open_vine_chest", target = "vine_chest" },
                new Step { text = "按 R 打开「剑术与词条」，装上第一颗词条石后再与雷纳德聊聊", flag = "equip_first_rune", target = "npc_father" },
            } },
        };

        public static bool Has(string flag) => State.Has(flag);
        public static int Count(string c) => State.Count(c);
        public static void Fire(string flag) => State.Fire(flag);
        public static void Add(string counter, int goal, string flagWhenReached) => State.Add(counter, goal, flagWhenReached);

        /// <summary>The quest on show: the first started quest that still has an open step.</summary>
        public static (Quest quest, Step step, int index)? Current()
        {
            foreach (var q in Quests)
            {
                if (q.startsAfter != null && !Has(q.startsAfter)) continue;
                for (int i = 0; i < q.steps.Length; i++)
                    if (!Has(q.steps[i].flag)) return (q, q.steps[i], i);
            }
            return null;
        }

        // ------------------------------------------------------------------ dialogue
        public class Choice { public string label, fire; public string[] reply; }
        public class Entry { public string need, not, fire; public string[] lines; public Choice[] choices; }
        static Entry E(string need, string not, string fire, params string[] lines) => new Entry { need = need, not = not, fire = fire, lines = lines };
        static Entry EC(string need, string not, string fire, Choice[] choices, params string[] lines) => new Entry { need = need, not = not, fire = fire, lines = lines, choices = choices };
        static Choice C(string label, string fire, params string[] reply) => new Choice { label = label, fire = fire, reply = reply };

        static readonly Dictionary<string, Entry[]> Talk = new()
        {
            ["npc_mother"] = new[] {
                EC("talk_mother", null, null,
                    new[] {
                        C("休息一下（恢复全部生命与法力）", "rest_campfire", "梅莉娅|来，喝口热草茶喘口气，身子暖起来再继续吧。"),
                        C("我这就去忙了", null, "梅莉娅|好孩子，去吧。剑术和魔法都急不得，记得量力而行。"),
                    },
                    "梅莉娅|{player}，在院子里练累了随时回来歇歇脚，妈妈一直在门口呢。"),
                EC(null, null, "talk_mother",
                    new[] {
                        C("嗯！我先去找爸爸拿剑", null, "梅莉娅|他就在营火那边等你呢，手里一直擦着那把旧双手剑。"),
                        C("我魔法好像还是用不太好…", null, "梅莉娅|别灰心呀，你爸爸年轻时也不是一上来就会大魔法的，先拿剑护身再慢慢体悟。"),
                    },
                    "梅莉娅|早安，{player}！昨晚看你对着水盆练习微光附魔，总算稳住一点啦。",
                    "梅莉娅|今天你爸爸说要把那把双手剑正式交给你，去营火旁找雷纳德吧。"),
            },
            ["npc_father"] = new[] {
                E("equip_first_rune", null, null,
                    "雷纳德|哈！把水润扩散石嵌进剑术里之后，附魔斩打在潮湿魔物身上是不是立刻连锁炸开了？",
                    "雷纳德|等你以后学会更多魔法和词条，双手剑能配出的花样还会翻好几倍。去北边林口或南边村路看看吧！"),
                EC("talk_father", null, null,
                    new[] {
                        C("再听一遍怎么配合附魔与破盾", null, "雷纳德|先用「微光·水附魔」或「微风·迅步」给剑挂上 Buff，再看准敌人的弱点用「双手重斩」和 BP 增幅破盾，破盾瞬间伤害直接翻脸！"),
                        C("为什么我初期魔法直接打人很刮痧？", null, "雷纳德|因为你魔力还没修出成形的大术式啊。与其硬砸小水弹，不如拿魔力附在双手剑上——体术和重剑才是你现在最硬的本钱。"),
                    },
                    "雷纳德|{player}，双手剑握稳了吗？东边石阶口的卢卡一直朝你挥手呢，快过去看看吧。"),
                EC(null, null, "talk_father",
                    new[] {
                        C("双手接过这把双手剑", null, "雷纳德|好！记住：初期别指望靠弱魔法直接砸死怪，拿魔法给双手剑附魔、给自己挂 Buff，砍下去才见真章！"),
                        C("爸爸，那我的魔法该怎么用？", null, "雷纳德|拿它给剑刃「水附魔」或用「微风迅步」提伤害！等上了东边草坡实战一回你就懂了。"),
                    },
                    "雷纳德|来得正好，{player}。这把陪了我半辈子的双手剑，今天正式交给你了。",
                    "雷纳德|你现在的魔法底子还太浅，直接念咒放法术打不痛魔物——先把体术和双手剑练扎实，魔法留着给剑上 Buff！"),
            },
            ["npc_aivina"] = new[] {
                EC(null, null, null,
                    new[] {
                        C("凑近井口往下看看", null, "艾薇娜|你看！水底那一点青光好像在跟着你的呼吸微微闪……可井壁太滑了，现在根本下不去。"),
                        C("先把这事记在心里", null, "艾薇娜|嗯，等我们以后变得更强、弄明白回响是怎么回事，一定要下来看看井底到底有什么！"),
                    },
                    "艾薇娜|早呀，{player}。我总觉得院子左边这口古石井昨晚不太一样……",
                    "艾薇娜|井水深处一直亮着一点微弱的青光，好像在回应远处的什么东西。"),
            },
            ["npc_luka"] = new[] {
                E("first_capture", null, null,
                    "卢卡|太帅了吧 {player}！居然真的把林间新奇伙伴收服了！按 T 就能看伙伴，上层草坡西边好像还有个被枯藤缠住的宝箱，带伙伴去试试！"),
                EC("talk_luka", null, null,
                    new[] {
                        C("再教我一遍怎么抓最稳", null, "卢卡|爬上石阶就是草坡！碰上怪先用剑附魔、再用双手重斩打破它的蓝盾（Break），血量压低或破盾后在【道具】里丢『共鸣捕捉符』！"),
                        C("我现在就上坡去", null, "卢卡|加油！记得先给剑挂上 Buff 再砍重斩，手感超爽的！"),
                    },
                    "卢卡|捕捉符和药水都塞你包里了，快上东边石阶去抓那几只新奇宠物吧！"),
                EC(null, null, "talk_luka",
                    new[] {
                        C("走！现在就上坡去抓", null, "卢卡|这才对嘛！这 3 张『共鸣捕捉符』和 2 瓶『治疗药水』先借你，进战斗先上附魔Buff、再重斩破盾丢符就行！"),
                        C("上边是什么没见过的宠物？", null, "卢卡|圆滚滚会弹跳的苔绒团，还有泛着星光的晶鸣鸟和星痕狐！以前小院后坡从没出现过呢！"),
                    },
                    "卢卡|{player}！快看你拿上双手剑了！正好，上边林子里今天来了几只从没见过的新奇宠物！",
                    "卢卡|它们平时可难得在后坡出现，快带剑跟我一起上去抓几只当伙伴吧！"),
            },
            ["well_home"] = new[] {
                E(null, null, null,
                    "古老的石砌水井。往深处望去，漆黑水底隐约泛着一点幽幽的青光，可井壁湿滑深不见底，眼下无法下去。"),
            },
            ["campfire_home"] = new[] {
                EC(null, null, null,
                    new[] {
                        C("在营火旁小憩片刻（恢复全部生命与法力）", "rest_campfire", "温暖的柴火噼啪作响，疲惫很快消散了。"),
                        C("继续探索", null),
                    },
                    "院子中央温暖的营火，雷纳德常在这里擦拭武器。"),
            },
            ["vine_chest"] = new[] {
                E("open_vine_chest", null, null,
                    "箱盖敞开着，缠绕其上的枯藤已经化作点点青灰散去，里面空空如也。"),
                EC("first_capture", null, null,
                    new[] {
                        C("让随行伙伴释放共鸣，解开枯藤", "open_vine_chest", "你的伙伴发出一声清鸣，青色微光顺着枯藤漫开——荆棘应声碎裂，露出了箱中的「水润扩散石」！"),
                        C("先看看不动它", null),
                    },
                    "被干枯荆棘死死缠住的木箱。你身后的伙伴似乎对箱上的回响气息产生了共鸣！"),
                E(null, null, null,
                    "被坚硬干枯的回响荆棘缠住的宝箱，双手剑怎么劈也砍不开。也许等从卢卡那儿抓到能共鸣的林间伙伴再来试试。"),
            },
            ["portal_north"] = new[] {
                E(null, null, null,
                    "北侧林地路标：前方通往『雾灯林地与旧观测塔』（后续正式区域）。当前 Room 01 新手试玩目标已为你准备就绪。"),
            },
            ["portal_south"] = new[] {
                E(null, null, null,
                    "南侧官道路标：前方通往『雾灯村中心广场』（后续正式区域）。"),
            },
        };

        public static readonly Dictionary<string, string[]> Override = new();   // villager lines for what they are doing right now (EchoNpc)

        static readonly HashSet<string> Scripted = new() { "npc_mother", "npc_father", "npc_teacher", "npc_nomi", "npc_luoya" };   // prologue talkers: story entries first, daily-routine lines after
        public static Entry Pick(string id)
        {
            if (Scripted.Contains(id) && Talk.TryGetValue(id, out var sl)) foreach (var e in sl) if ((e.need == null || Has(e.need)) && (e.not == null || !Has(e.not))) return e;
            if (Override.TryGetValue(id, out var ov)) return new Entry { lines = ov };
            if (!Talk.TryGetValue(id, out var list)) return null;
            foreach (var e in list)
                if ((e.need == null || Has(e.need)) && (e.not == null || !Has(e.not))) return e;
            return null;
        }


        // ------------------------------------------------------------------ inventory (derived from State.Items and flags)
        public struct Item { public string id, name, desc, kind; public int count; public Color tint; public bool usable; }
        static int ItemCount(string id, int fallback = 0) => State != null && State.Items.TryGetValue(id, out var v) ? Mathf.Max(0, v) : fallback;
        public static List<Item> Inventory()
        {
            var l = new List<Item>
            {
                Has("talk_father")
                    ? new Item { id = "sword", name = "雷纳德的双手剑", kind = "双手剑", count = 1, tint = new Color(0.76f, 0.78f, 0.88f), desc = "父亲雷纳德传授的双手大剑。前期体术剑斩破盾有力，可搭配微弱魔法附魔。" }
                    : new Item { id = "sword", name = "木制练习剑", kind = "装备", count = 1, tint = new Color(0.62f, 0.54f, 0.44f), desc = "院子里用来练习体术步法的木剑，去找父亲雷纳德领取真剑吧。" },
                new Item { id = "cloak", name = "苔绿旅行斗篷", kind = "装备", count = 1, tint = new Color(0.32f, 0.54f, 0.36f), desc = "母亲梅莉娅改小的苔绿色斗篷，轻便挡风，带着晒干草药的气息。" },
            };
            foreach (var r in EchoRunes.Owned())
                l.Add(new Item { id = "rune_" + r.id, name = r.name, kind = "词条石", count = 1, tint = r.tint, desc = r.desc + "（按 R 打开剑术与词条面板装配）" });
            int traps = ItemCount("trap");
            if (traps > 0)
                l.Add(new Item { id = "trap", name = "共鸣捕捉符", kind = "捕捉道具", count = traps, tint = new Color(0.46f, 0.92f, 0.85f), desc = "刻有古灯回响纹路的符纸。在战斗中削弱或破盾野生生灵后投出，可与其建立共鸣并收入队伍。" });
            int potions = ItemCount("potion");
            if (potions > 0)
                l.Add(new Item { id = "potion", name = "治疗药水", kind = "消耗品", count = potions, usable = true, tint = new Color(0.95f, 0.45f, 0.42f), desc = "药师伊蕾娜调配的草本伤药。点击使用可恢复 50 点生命。" });
            int bread = ItemCount("bread", 2);
            if (bread > 0)
                l.Add(new Item { id = "bread", name = "玛娅的麦香面包", kind = "消耗品", count = bread, usable = true, tint = new Color(0.88f, 0.68f, 0.38f), desc = "面包房玛娅阿姨刚烤好的软麦面包。点击使用可恢复 25 点生命。" });
            int water = ItemCount("water", 1);
            if (water > 0)
                l.Add(new Item { id = "water", name = "雾灯泉水袋", kind = "消耗品", count = water, usable = true, tint = new Color(0.4f, 0.64f, 0.9f), desc = "装满了雾灯水泉清水的皮水袋。点击饮用可恢复 15 点生命。" });
            int herbs = Count("herb") + ItemCount("leaf");
            if (herbs > 0)
                l.Add(new Item { id = "herb", name = "回响草", kind = "材料", count = herbs, tint = new Color(0.45f, 1f, 0.92f), desc = "河畔草甸上长出的发光草。可在药师伊蕾娜处兑换捕捉符与治疗药水。" });
            return l;
        }

        // ------------------------------------------------------------------ areas
        public struct Zone { public string name; public float x0, x1, z0, z1; public string flag; }
        public static readonly Zone[] Zones =
        {
            new Zone { name = "自家小院", x0 = -188, x1 = -142, z0 = -152, z1 = -110 },
            new Zone { name = "雾灯村·中心广场", x0 = -12, x1 = 12, z0 = -12, z1 = 12 },
            new Zone { name = "雾灯村", x0 = -30, x1 = 16, z0 = -22, z1 = 30 },
            new Zone { name = "风车农田", x0 = -75, x1 = -24, z0 = -70, z1 = -10 },
            new Zone { name = "河畔草甸", x0 = 26, x1 = 80, z0 = -50, z1 = 25 },
            new Zone { name = "雾灯河", x0 = 14, x1 = 26, z0 = -60, z1 = 60 },
            new Zone { name = "旧观测塔", x0 = -40, x1 = 20, z0 = 55, z1 = 120, flag = "zone_tower" },
            new Zone { name = "南部溪谷", x0 = -40, x1 = 60, z0 = -120, z1 = -60 },
            new Zone { name = "鸣苔林地", x0 = -140, x1 = -30, z0 = -10, z1 = 70 },
            new Zone { name = "雾灯谷", x0 = -220, x1 = 220, z0 = -220, z1 = 220 },
        };

        public static string ZoneAt(float x, float z)
        {
            if (!EchoTerrain.Active) return z >= 15.5f ? "林间阶梯草坡" : "自家小院";
            // first match wins; order above is most specific first inside each band
            foreach (var zn in Zones)
                if (x >= zn.x0 && x <= zn.x1 && z >= zn.z0 && z <= zn.z1) { if (zn.flag != null) Fire(zn.flag); return zn.name; }
            return null;
        }
    }
}
