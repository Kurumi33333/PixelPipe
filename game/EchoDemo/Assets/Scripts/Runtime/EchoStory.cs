using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Quest state and dialogue content for the town of 风啸镇. Everything is flags: talking, inspecting, collecting and
    /// entering areas fire events (flags); the quest tracker shows the first step whose flag is not set yet, and a dialogue
    /// entry is picked by the flags it needs / must not have. Lines are "speaker|text".</summary>
    public static class EchoStory
    {
        public static readonly HashSet<string> Flags = new();
        public static readonly Dictionary<string, int> Counts = new();
        public static event System.Action<string> Fired;   // every newly set flag (HUD toasts, tracker refresh)

        public class Step { public string text, flag, target; public int need; public string counter; }
        public class Quest { public string title, startsAfter; public Step[] steps; }

        public static readonly Quest[] Quests =
        {
            new Quest { title = "旅途的起点", steps = new[] {
                new Step { text = "与面包师莉娜交谈", flag = "talk_baker", target = "baker" },
                new Step { text = "到运河步道找老农霍克", flag = "talk_farmer", target = "farmer" },
                new Step { text = "在遗迹周围收集回响草", flag = "herbs_done", target = "herb", counter = "herb", need = 3 },
                new Step { text = "回广场向见习法师报告", flag = "quest1_done", target = "mage" },
            } },
            new Quest { title = "祭坛的低语", startsAfter = "quest1_done", steps = new[] {
                new Step { text = "调查遗迹里的回响祭坛", flag = "inspect_altar", target = "altar" },
                new Step { text = "前往风啸城堡", flag = "zone_castle", target = "@0,22" },
            } },
        };

        public static bool Has(string flag) => Flags.Contains(flag);
        public static int Count(string c) => Counts.TryGetValue(c, out var n) ? n : 0;

        public static void Fire(string flag)
        {
            if (string.IsNullOrEmpty(flag) || !Flags.Add(flag)) return;
            Fired?.Invoke(flag);
        }

        public static void Add(string counter, int goal, string flagWhenReached)
        {
            Counts[counter] = Count(counter) + 1;
            if (Counts[counter] >= goal) Fire(flagWhenReached);
        }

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
            ["baker"] = new[] {
                E("talk_baker", null, null, "莉娜|老霍克就在运河边的步道上，顺着广场南边的台阶下去就能看到。", "莉娜|路上小心哦。"),
                E(null, null, "talk_baker", "莉娜|哎呀，是旅人吗？欢迎来到风啸镇！", "莉娜|刚出炉的面包还热着呢……对了，最近镇上有点怪。",
                  "莉娜|遗迹那边夜里总传来像回声一样的声音，运河边的老霍克说他都睡不着了。", "莉娜|你要是有空，去找他聊聊吧？他就在运河步道上。"),
            },
            ["farmer"] = new[] {
                E("quest1_done", null, null, "霍克|腰好些了。多亏你啊，年轻人。"),
                E("herbs_done", null, null, "霍克|三株都摘到了？太好了……", "霍克|拿去给广场上的法师看看吧，他在研究这种怪事。"),
                E("talk_farmer", null, null, "霍克|回响草就在遗迹周围，发着青光的那种，别踩坏了。"),
                E(null, null, "talk_farmer", "霍克|嗯？年轻人，你是新来的？", "霍克|这几天，遗迹边的田埂上一夜之间冒出好多会发光的草，吓人得很。",
                  "霍克|能帮我摘三株回来吗？我腰不行了，走不动那段路。", "霍克|就在遗迹周围，你会看见发着青光的草。"),
            },
            ["child"] = new[] {
                E("quest1_done", null, null, "小豆|法师哥哥说那些草会唱歌！我也想听！"),
                E(null, null, null, "小豆|嘿嘿，我在追那只小鸡！", "小豆|它跑得比我还快！"),
            },
            ["mage"] = new[] {
                E("quest1_done", null, null, "见习法师|祭坛里的回响不会无缘无故变强，一定有什么在唤醒它。"),
                E("herbs_done", null, "quest1_done", "见习法师|这是……回响草！还带着残响，没有错。", "见习法师|源头在遗迹深处的祭坛。你可以去调查一下，注意安全。",
                  "见习法师|作为谢礼，这个送你。（获得「回响护符」）"),
                E(null, null, null, "见习法师|我在记录广场地面的回响波纹……它们每天夜里都在变强。", "见习法师|如果有人能带回遗迹边的回响草样本，我就能确认源头了。"),
            },
            ["knight"] = new[] {
                E("inspect_altar", null, null, "骑士|祭坛有反应？……我会向城堡汇报。", "骑士|你也该去城堡看看，那里的守卫最近增加了一倍。"),
                E(null, null, null, "骑士|我在巡逻。镇子这几天不太平。", "骑士|如果你要去遗迹，别太靠近祭坛。"),
            },
            ["cat"] = new[] {
                E(null, null, null, "猫耳族少女|喵……啊不，我是说，你好。", "猫耳族少女|运河边的鱼被什么东西吓跑了，我已经三天没吃到鲜鱼了。"),
            },
            ["fox"] = new[] {
                E(null, null, null, "狐耳族少女|这里的风带着奇怪的味道。", "狐耳族少女|不是花香，是……很远很远的回声。"),
            },
            ["oni_warrior"] = new[] {
                E("inspect_altar", null, null, "鬼人族战士|你碰过祭坛了？……难怪它醒了。"),
                E(null, null, null, "鬼人族战士|……别靠近祭坛。"),
            },
            ["oni_sorceress"] = new[] {
                E(null, null, null, "鬼人族术士|这一带的回响很浓。", "鬼人族术士|再浓下去，连鬼人族的咒印都会失控。"),
            },
            ["demon_king"] = new[] {
                E("inspect_altar", null, null, "魔王|这回响……很久没有听见了。", "魔王|旅人，你叫醒的东西，比你想的要古老。"),
                E(null, null, null, "魔王|凡人的镇子，倒也安静。", "魔王|不必在意我。我只是路过。"),
            },
            ["smith"] = new[] {
                E("inspect_altar", null, null, "布兰|祭坛醒了？难怪这几天炉火总是自己噼啪响。", "布兰|城堡那边要是缺修缮的铁件，让他们来找我。"),
                E(null, null, null, "布兰|新面孔？我是布兰，镇上唯一的铁匠。", "布兰|最近买铁钉的人变多了，大家都在加固门窗……夜里的回声让人睡不踏实。"),
            },
            ["gran"] = new[] {
                E("quest1_done", null, null, "艾玛奶奶|听说你帮霍克采到了回响草？好孩子。", "艾玛奶奶|我年轻的时候，那些草只在祭坛醒来的年头才会长。"),
                E("herbs_done", null, null, "艾玛奶奶|摘够啦？快去给广场上的法师送去吧。"),
                E(null, null, null, "艾玛奶奶|年轻人，篮子里是刚烤的饼，可惜给你不够分。", "艾玛奶奶|遗迹周围的草夜里会发光，那可不是萤火虫，别乱碰。"),
            },
            // creatures and small scenery (verb 观察 / 调查)
            ["chicken"] = new[] { E(null, null, null, "一只母鸡咕咕叫着啄了啄地面，完全不把你放在眼里。") },
            ["tai_rong_tuan"] = new[] { E(null, null, null, "一团圆滚滚的绒毛，蹭了蹭你的靴子，发出像回声一样的“噜——”。") },
            ["ling_wei_tu"] = new[] { E(null, null, null, "灵尾兔竖起长耳朵听了听远处，尾巴尖闪了一下微光。") },
            ["yan_ke_gui"] = new[] { E(null, null, null, "岩壳龟缩进壳里，背上的青苔里长着几朵小花。") },
            ["qing_jiao_lu"] = new[] { E(null, null, null, "青角鹿抬头望向遗迹的方向，鼻息在空气里凝成白雾。") },
            ["xing_hen_hu"] = new[] { E(null, null, null, "星痕狐的毛里藏着细碎的光点，像把夜空披在了身上。") },
            ["zhi_yi_e"] = new[] { E(null, null, null, "纸翼蛾停在半空，翅膀上写着看不懂的字。") },
            ["fu_hai_ling"] = new[] { E(null, null, null, "一团半透明的浮海灵，在你头顶缓缓漂过。") },
            ["jing_ming_niao"] = new[] { E(null, null, null, "鸣鸟在枝头啼了一声，远处遗迹里竟传来同样的回声。") },
            ["cart"] = new[] { E(null, null, null, "一辆旧板车，车辙里还沾着新鲜的泥。") },
            ["crates"] = new[] { E(null, null, null, "码头边堆着的木箱，上面印着风啸镇的商会标记。") },
            // inspectable scenery
            ["fountain"] = new[] { E(null, null, null, "喷泉的水面映着天空，偶尔荡开一圈不是风吹出来的涟漪。") },
            ["well"] = new[] { E(null, null, null, "古井。往下看，深处有一点微弱的青光。") },
            ["statue"] = new[] { E(null, null, null, "一座骑士雕像，基座上刻着：『守望回响者』。") },
            ["altar"] = new[] {
                E("inspect_altar", null, null, "祭坛静静地立着，那阵回声已经退到了很深的地方。"),
                E(null, null, "inspect_altar", "回响祭坛。靠近时，耳边响起很轻的、像是自己心跳的回声。", "石面上的纹路亮了一瞬，又熄灭了。", "——它在等什么。"),
            },
        };

        public static Entry Pick(string id)
        {
            if (!Talk.TryGetValue(id, out var list)) return null;
            foreach (var e in list)
                if ((e.need == null || Has(e.need)) && (e.not == null || !Has(e.not))) return e;
            return null;
        }


        // ------------------------------------------------------------------ inventory (derived from flags and counters)
        public struct Item { public string name, desc, kind; public int count; public Color tint; }
        public static List<Item> Inventory()
        {
            var l = new List<Item>
            {
                new Item { name = "旅人的短剑", kind = "装备", count = 1, tint = new Color(0.62f, 0.66f, 0.78f), desc = "旅途开始时就带在身边的短剑，剑鞘已经被磨得发亮。" },
                new Item { name = "旅人的披风", kind = "装备", count = 1, tint = new Color(0.78f, 0.25f, 0.22f), desc = "红色的旧披风，在风里猎猎作响。" },
                new Item { name = "干粮", kind = "消耗品", count = 3, tint = new Color(0.82f, 0.62f, 0.34f), desc = "硬邦邦的行军干粮，耐放，味道一般。" },
                new Item { name = "水袋", kind = "消耗品", count = 1, tint = new Color(0.4f, 0.64f, 0.9f), desc = "装满了运河边的清水。" },
            };
            int herbs = Count("herb");
            if (herbs > 0 && !Has("quest1_done"))
                l.Add(new Item { name = "回响草", kind = "任务", count = herbs, tint = new Color(0.45f, 1f, 0.92f), desc = "遗迹周围长出的发光草药。凑近时，叶片里有极轻的回声。" });
            if (Has("quest1_done"))
                l.Add(new Item { name = "回响护符", kind = "任务", count = 1, tint = new Color(0.95f, 0.78f, 0.35f), desc = "见习法师送的护符，里面封着一小段回响草的残响。" });
            return l;
        }

        // ------------------------------------------------------------------ areas
        public struct Zone { public string name; public float x0, x1, z0, z1; public string flag; }
        public static readonly Zone[] Zones =
        {
            new Zone { name = "风啸镇·运河步道", x0 = -80, x1 = 80, z0 = -30, z1 = -11.2f },
            new Zone { name = "回响遗迹", x0 = 16, x1 = 40, z0 = -11.2f, z1 = 7 },
            new Zone { name = "风啸镇·中央广场", x0 = -16, x1 = 16, z0 = -11.2f, z1 = 7.5f },
            new Zone { name = "风啸镇·西街", x0 = -80, x1 = -16, z0 = -11.2f, z1 = 17 },
            new Zone { name = "风啸镇·东街", x0 = 40, x1 = 80, z0 = -11.2f, z1 = 17 },
            new Zone { name = "风啸镇·村落", x0 = -80, x1 = 80, z0 = 7.5f, z1 = 17 },
            new Zone { name = "风啸城堡", x0 = -21.6f, x1 = 21.6f, z0 = 17, z1 = 60, flag = "zone_castle" },
            new Zone { name = "风啸镇·上城区", x0 = -90, x1 = 90, z0 = 17, z1 = 80 },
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
