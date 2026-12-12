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
            new Quest { title = "第一幕·清晨的自家小院", steps = new[] {
                new Step { text = "推开院门，与门外晒草药的母亲梅莉娅说话", flag = "talk_mother", target = "npc_mother" },
                new Step { text = "按住鼠标左键蓄力（可配合右键压缩），在院外试放无吟唱水球术", flag = "first_magic", target = "npc_mother" },
                new Step { text = "用水球术帮母亲浇灌自家院外菜圃的 3 处花苗", flag = "garden_watered", target = "home_flower", counter = "garden_water", need = 3 },
                new Step { text = "和院子旁修篱笆的父亲雷纳德打声招呼", flag = "talk_father", target = "npc_father" },
            } },
            new Quest { title = "第二幕·瑟琳老师的元素课", startsAfter = "talk_father", steps = new[] {
                new Step { text = "顺着小路前往雾灯村中心广场，拜访魔法老师瑟琳（可按 Tab 打开地图与背包）", flag = "talk_teacher", target = "npc_teacher" },
                new Step { text = "按 E 调查广场中央的雾灯水泉", flag = "inspect_fountain", target = "fountain" },
                new Step { text = "回到瑟琳老师身旁，请教火与风的魔力变化", flag = "learn_fire", target = "npc_teacher" },
                new Step { text = "按 1~4（或点击底部法术栏）切换元素，在河畔草甸击中训练木桩", flag = "magic_hit", target = "@42,-3" },
            } },
            new Quest { title = "第三幕·第一只回响伙伴", startsAfter = "magic_hit", steps = new[] {
                new Step { text = "在河畔桥头找挚友卢卡，领取共鸣捕捉符并学习捕捉伙伴", flag = "talk_luka", target = "npc_nomi" },
                new Step { text = "用魔法先手或接近草甸野怪进入回合制战斗，削弱/破盾后用【道具→共鸣捕捉符】收服伙伴", flag = "first_capture", target = "@34,-46" },
                new Step { text = "按 T（或点击左上角角色卡）打开队伍面板查看伙伴，并在大世界按 Q 让它协助共鸣", flag = "open_party", target = "npc_nomi" },
            } },
            new Quest { title = "第四幕·回响草与药师工坊", startsAfter = "open_party", steps = new[] {
                new Step { text = "过石桥，在河畔草甸采集发光的回响草", flag = "herbs_done", target = "herb", counter = "herb", need = 3 },
                new Step { text = "回村找广场集市旁的药师伊蕾娜，用回响草兑换捕捉符或治疗药水", flag = "talk_apothecary", target = "shop_irena" },
            } },
            new Quest { title = "第五幕·雾中的浅层异象", startsAfter = "talk_apothecary", steps = new[] {
                new Step { text = "带着刚收服的伙伴，驱散或收服河畔草甸东侧躁动的浅层雾影", flag = "shades_done", target = "@62,-8", counter = "shade", need = 2 },
                new Step { text = "回雾灯村中心广场向瑟琳老师汇报今日的修行", flag = "prologue_complete", target = "npc_teacher" },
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
        public class Entry { public string need, not, fire; public string[] lines; }
        static Entry E(string need, string not, string fire, params string[] lines) => new Entry { need = need, not = not, fire = fire, lines = lines };

        static readonly Dictionary<string, Entry[]> Talk = new()
        {
            ["fountain"] = new[] {
                E("inspect_fountain", null, null, "雾灯水泉的水面静静的，偶尔荡开一圈不是风吹出来的涟漪。"),
                E(null, null, "inspect_fountain", "雾灯水泉。泉水从石盆里溢出来，带着一点淡淡的青光。", "村里人说，雾大的早晨，泉水会映出谷里还没发生的事。",
                  "——西边风车那头，好像有什么在闪。"),
            },
            ["windmill"] = new[] {
                E("inspect_windmill", null, null, "风车慢慢转着，叶片上挂着几缕晨雾。"),
                E(null, null, "inspect_windmill", "雾灯谷的老风车。木叶片吱呀作响，转得比风还慢。", "磨坊门口的麦秆上，粘着几片发青光的草叶。",
                  "像是从河对岸的草甸飘过来的。"),
            },
            ["npc_mother"] = new[] {
                E("learn_heal", null, null, "梅莉娅|{player}，治愈和浇水一样，心要静。在外面受了伤别硬撑，记得按 4 或喝药水。"),
                E("talk_father", null, null, "梅莉娅|去中心广场找瑟琳老师吧，记得早点回来吃晚饭，我晒了安神草茶。"),
                E("garden_watered", null, null, "梅莉娅|花苗喝饱水，精神多啦。院旁修篱笆的是你爸爸雷纳德，去跟他说一声你要去村里上课吧。"),
                E("first_magic", null, null, "梅莉娅|不错嘛，魔力凝聚得很稳！去顺便帮妈妈浇灌院子旁的那 3 处花苗吧，用刚学会的水球术泼湿它们就好。"),
                E("talk_mother", null, null, "梅莉娅|对着院外空地按住鼠标左键注入魔力，想要射得更远更准还可以同时按住右键压缩，松开就放出去啦。"),
                E(null, null, "talk_mother", "梅莉娅|早安，{player}！昨晚你在被窝里说不念咒也能让水珠绕着指尖转？真是像极了无吟唱的微光流。", "梅莉娅|别站在门槛上了，院外阳光正好，用你的方式试放一次小水球给妈妈看看吧。"),
            },
            ["npc_father"] = new[] {
                E("talk_teacher", null, null, "雷纳德|{player}，瑟琳老师那儿上得怎么样？过阵子我再教你练练基本剑步。"),
                E("talk_father", null, null, "雷纳德|顺着门前土路一直向东北走，穿过农田就能进雾灯村中心广场，瑟琳老师在水泉旁等你。"),
                E("garden_watered", null, "talk_father", "雷纳德|哈哈，刚才那几朵花开得可真精神！你妈说你根本不用念吟唱词就能调动魔力，我年轻时同队的法师可做不到。"),
                E(null, null, null, "雷纳德|早，{player}。你妈在院门口晒草药等你呢，先帮她把花浇了再去广场吧。"),
            },
            ["npc_teacher"] = new[] {
                E("prologue_complete", null, null, "瑟琳|甜点时间！对了，有空也多和艾薇娜、卢卡去周围逛逛，但天黑前要回家哦。"),
                E("shades_done", null, "prologue_complete", "瑟琳|干得漂亮，{player}！你不仅能凭直觉驾驭无吟唱魔力，还学会了与回响生物并肩作战。", "瑟琳|顺着北边高处看过去，旧观测塔夜里偶尔会有微弱的古灯回响——但那是接下来的课程了。今天先放学吧！"),
                E("talk_apothecary", null, null, "瑟琳|河畔草甸东侧有几团受微弱回响躁动的浅层雾影。先用大世界魔法偷袭触发破盾先手，再和你的伙伴一起配合属性弱点驱散或收服它们吧。"),
                E("open_party", null, null, "瑟琳|回响草在河畔草甸正发着微光，采 3 株回去找村里集市旁的药师伊蕾娜，能换不少有用的捕捉符和伤药。"),
                E("magic_hit", null, null, "瑟琳|木桩的回响反馈记录完啦。卢卡在东边石桥头等着你，他说要教你认识能成为伙伴的野外生灵呢。"),
                E("learn_fire", null, null, "瑟琳|按 1/2/3/4（或直接鼠标点底部图标）能切换水、火、风、治愈。去东边河畔草甸的训练木桩试一试身手，湿木桩遇火还会冒出蒸汽共鸣哦。"),
                E("inspect_fountain", null, "learn_fire", "瑟琳|水泉的涟漪确实带着微弱的时间回响……好啦，既然你水魔法这么稳，今天干脆也教你火球与风刃的魔力流转规则！", "瑟琳|现在你可以自由切换水(1)、火(2)、风(3)、治愈(4)了。去河畔草甸找根训练木桩试试手感，再去找桥头的卢卡吧！"),
                E("talk_teacher", null, null, "瑟琳|去调查一下广场中间的雾灯水泉，按 E 靠近感受一下水波里的微光，再回来找我。"),
                E("talk_father", null, "talk_teacher", "瑟琳|哇，你就是梅莉娅和雷纳德家的 {player} 吧！我是蓝发魔族的瑟琳，别看我这样，我已经一百二十岁咯，最喜欢甜食了。", "瑟琳|刚才你在家门前释放水魔法时，我隔着广场都能感觉到没有吟唱结构的魔力共鸣……真羡慕这种天赋呀。", "瑟琳|好！从今天起我正式教你魔法。第一步先去按 E 观察广场中央的『雾灯水泉』，体会日常水波里的回响。"),
                E(null, null, null, "瑟琳|（正在偷吃一块麦香糖）……嗯？{player} 来啦？先去帮你父母照看一下院子再过来上课吧。"),
            },
            ["npc_nomi"] = new[] {
                E("first_capture", null, null, "卢卡|{player}，把刚才收服的伙伴喊出来并肩作战吧！按 T（或者点左上角头像框）就能打开队伍界面切换出战哦！"),
                E("talk_luka", null, null, "卢卡|试着用魔法偷袭打中草甸上的野怪进入战斗！在战斗里削弱它或者打破它的蓝盾（Break）再甩『共鸣捕捉符』，准能抓到！"),
                E("magic_hit", null, "talk_luka", "卢卡|{player}！你刚才那发魔法也太帅了！你看草甸上那些圆滚滚的苔绒团、晶鸣鸟和星痕狐了吗？", "卢卡|这是我从伊蕾娜姐姐那里攒来的 3 枚『共鸣捕捉符』和 2 瓶『治疗药水』，全借给你！快去抓一只属于自己的伙伴吧！"),
                E(null, null, null, "卢卡|喂！{player}，等你上完瑟琳老师的魔法课，来东边石桥头找我，我带你去草甸抓好玩的生物！"),
            },
            ["npc_luoya"] = new[] {
                E("talk_teacher", null, null, "艾薇娜|{player}，我也想像你和瑟琳老师那样不用一直背长长的吟唱咒文……等会儿课间我们一起在水泉边练习好吗？"),
                E(null, null, null, "艾薇娜|早呀，{player}。我刚从妈妈的面包房带了刚烤好的麦香面包过来，水泉的青光今天真亮呢。"),
            },
            ["well"] = new[] { E(null, null, null, "石砌水井。往下看，深处有一点微弱的青光。") },
            ["chapel"] = new[] { E(null, null, null, "村里的小礼拜堂。门楣上刻着一盏灯，灯下写着：『雾散之前，灯不熄』。") },
            ["bridge"] = new[] { E(null, null, null, "低拱石桥。桥下的河水很清，能看见水草在水里慢慢摆。") },
            ["sign"] = new[] { E(null, null, null, "路牌：西 · 风车农田　东 · 河畔草甸　北 · 旧观测塔　西南 · {player}家") },
            ["home_flower"] = new[] {
                E("garden_watered", null, null, "这几株雾灯花苗已经吸饱了水，叶片上凝着晶莹的露珠。"),
                E(null, null, null, "母亲梅莉娅种下的花苗还有些干渴。对准这里按住鼠标左键蓄力释放水球术浇灌它们吧！"),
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
                new Item { id = "sword", name = "父亲的练习短剑", kind = "装备", count = 1, tint = new Color(0.62f, 0.66f, 0.78f), desc = "父亲雷纳德用旧铁磨短的练习短剑，剑锷缠着防滑皮绳。" },
                new Item { id = "cloak", name = "苔绿旅行斗篷", kind = "装备", count = 1, tint = new Color(0.32f, 0.54f, 0.36f), desc = "母亲梅莉娅改小的苔绿色斗篷，轻便挡风，带着晒干草药的气息。" },
            };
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
            // first match wins; order above is most specific first inside each band
            foreach (var zn in Zones)
                if (x >= zn.x0 && x <= zn.x1 && z >= zn.z0 && z <= zn.z1) { if (zn.flag != null) Fire(zn.flag); return zn.name; }
            return null;
        }
    }
}
