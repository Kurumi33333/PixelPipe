using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Brings the valley to life at start: villagers with daily routines, the pet, and enemies.
    /// All use the approved childhood protagonist as placeholder art while retaining their own behaviour.
    /// Test switches: `-hour H` `-clockspeed N` `-lifetest` (scripted combat + resonance + a fast day, logged as [Life]/[Combat]/[Resonance]).</summary>
    public class EchoLife : MonoBehaviour
    {
        public const string CharacterId = "human_adventurer_v2";
        static readonly string[] Args = System.Environment.GetCommandLineArgs();
        static float Arg(string k, float def) { int i = System.Array.IndexOf(Args, k); return i >= 0 && i + 1 < Args.Length && float.TryParse(Args[i + 1], out var v) ? v : def; }
        static bool Has(string k) => System.Array.IndexOf(Args, k) >= 0;

        public GameObject petTpl, shadeTpl, mossTpl;
        [System.Serializable] public class NpcTpl { public string key; public GameObject tpl; }
        public NpcTpl[] npcTpls = new NpcTpl[0];   // role-specific holders sharing the approved character's sprites and controller
        EchoPlayer player; Transform holder, shadow;

        public static GameObject Body(GameObject tpl, Transform root)
        {
            if (!tpl) tpl = FindFirstObjectByType<EchoPlayer>().transform.Find("sprite").gameObject;
            var b = Instantiate(tpl, root);
            b.name = "sprite"; b.SetActive(true); b.transform.localPosition = Vector3.zero;
            return b;
        }

        IEnumerator Start()
        {
            yield return null; yield return null;
            player = FindFirstObjectByType<EchoPlayer>(); if (!player) yield break;
            holder = player.transform.Find("sprite"); shadow = player.transform.Find("shadow");
            if (!player.GetComponent<EchoVitals>()) player.gameObject.AddComponent<EchoVitals>();
            EchoClock.Reset(Arg("-hour", 8f), Arg("-clockspeed", Has("-lifetest") ? 300f : 1f));
            bool walk = Has("-walktest");
            EchoWorld.ClearFlowerBeds();
            SetupHomeStart(walk);
            SpawnNpcs();
            SpawnHomeFlowerBeds();
            HookStoryRewards();
            if (!walk) { SpawnPet(); SpawnShades(); SpawnMoss(); }
            if (Has("-lifetest")) yield return LifeTest();
        }

        void OnDestroy()
        {
            EchoStory.Fired -= OnStoryFlag;
        }

        void HookStoryRewards()
        {
            EchoStory.Fired -= OnStoryFlag;
            EchoStory.Fired += OnStoryFlag;
        }

        void OnStoryFlag(string flag)
        {
            if (flag == "talk_luka")
            {
                Items.Add("trap", 3);
                Items.Add("potion", 2);
                EchoShop.Persist();
                EchoHud.Toast("卢卡赠送：共鸣捕捉符 x3、治疗药水 x2");
            }
            else if (flag == "garden_watered")
            {
                EchoHud.Toast("院旁的花苗都浇好啦！去跟父亲雷纳德打声招呼吧");
            }
            else if (flag == "prologue_complete")
            {
                EchoHud.Banner("序章完结 · 雾灯谷的日常继续");
            }
        }

        Vector3 HomeWorldPoint(Vector3 localOffset, Vector2 fallbackXZ)
        {
            var home = GameObject.Find("House_Home");
            if (home)
            {
                var wp = home.transform.TransformPoint(localOffset);
                wp.y = EchoTerrain.Height(wp.x, wp.z);
                return wp;
            }
            var fb = new Vector3(fallbackXZ.x, 0f, fallbackXZ.y);
            fb.y = EchoTerrain.Height(fb.x, fb.z);
            return fb;
        }

        static void PlacePlayerAtHomeStart(EchoPlayer pl)
        {
            if (!pl) return;
            var home = GameObject.Find("House_Home");
            if (!home) return;
            var porch = home.transform.TransformPoint(new Vector3(0f, 0f, 1.35f));
            porch.y = EchoTerrain.Height(porch.x, porch.z);
            var cc = pl.GetComponent<CharacterController>();
            if (cc) cc.enabled = false;
            pl.transform.position = porch;
            if (cc) cc.enabled = true;
            Physics.SyncTransforms();
            var lookOut = home.transform.TransformPoint(new Vector3(0f, 0f, 6f));
            pl.Face(lookOut);
        }

        void SetupHomeStart(bool walkTest)
        {
            if (walkTest || Has("-lifetest") || Has("-notitle")) return;
            if (EchoStory.State == null || EchoStory.State.HasPos || EchoStory.Has("talk_mother")) return;
            PlacePlayerAtHomeStart(player);
        }

        public static void ResetForNewGame(string chosenName)
        {
            var state = EchoStory.State ?? EchoStory.Bind(new GameState());
            state.ResetForNewGame(chosenName);
            EchoTeam.Recall();
            EchoTeam.LoadFrom(state);
            EchoWorld.ResetFlowerBedsForNewGame();
            EchoClock.Reset(8f, 1f);
            var hud = FindFirstObjectByType<EchoHud>();
            if (hud) hud.Clock = state.Clock;
            var pl = FindFirstObjectByType<EchoPlayer>();
            if (pl)
            {
                PlacePlayerAtHomeStart(pl);
                var pet = EchoPet.Instance;
                if (pet && !EchoTeam.DeployedPet)
                {
                    var petPos = pl.transform.position + new Vector3(-1.5f, 0f, -1f);
                    petPos.y = EchoTerrain.Height(petPos.x, petPos.z);
                    pet.transform.position = petPos;
                }
                var vit = pl.GetComponent<EchoVitals>();
                if (vit) vit.Heal(vit.Max);
            }
            EchoBattle.Mp = EchoBattle.MpMax;
            new SaveService(state).Save();
            Debug.Log($"[Story] new game started: playerName={EchoStory.PlayerName}");
        }

        public static void LoadContinueGame()
        {
            var state = EchoStory.State ?? EchoStory.Bind(new GameState());
            var save = new SaveService(state);
            if (save.Exists) save.Load();
            EchoTeam.LoadFrom(state);
            EchoWorld.SyncFlowerBedsFromStory();
            var hud = FindFirstObjectByType<EchoHud>();
            if (hud) hud.Clock = state.Clock;
            var pl = FindFirstObjectByType<EchoPlayer>();
            if (pl)
            {
                if (state.HasPos)
                {
                    var p = state.PlayerPos;
                    p.y = EchoTerrain.Height(p.x, p.z);
                    var cc = pl.GetComponent<CharacterController>();
                    if (cc) cc.enabled = false;
                    pl.transform.position = p;
                    if (cc) cc.enabled = true;
                    Physics.SyncTransforms();
                }
                else
                {
                    PlacePlayerAtHomeStart(pl);
                }
                var pet = EchoPet.Instance;
                if (pet && !EchoTeam.DeployedPet)
                {
                    var petPos = pl.transform.position + new Vector3(-1.5f, 0f, -1f);
                    petPos.y = EchoTerrain.Height(petPos.x, petPos.z);
                    pet.transform.position = petPos;
                }
            }
            if (state.DeployedId >= 0 && state.DeployedId < EchoTeam.Records.Count)
                EchoTeam.Deploy(state.DeployedId);
            Debug.Log($"[Story] continue game loaded: playerName={EchoStory.PlayerName} flags={state.Flags.Count}");
        }

        void SpawnHomeFlowerBeds()
        {
            Vector3[] offsets =
            {
                new Vector3(2.8f, 0f, 4.6f),
                new Vector3(4.3f, 0f, 4.3f),
                new Vector3(3.6f, 0f, 5.9f),
            };
            Vector2[] fallbacks =
            {
                new Vector2(5.2f, -10.8f),
                new Vector2(6.8f, -10.4f),
                new Vector2(6.0f, -12.0f),
            };
            var tex = Resources.Load<Texture2D>("Icons/herb");
            if (tex) tex.filterMode = FilterMode.Point;
            var sp = tex ? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.08f), tex.width * 0.9f) : EchoFx.Disc;
            Vector3 firstPos = Vector3.zero;
            for (int i = 0; i < offsets.Length; i++)
            {
                var p = HomeWorldPoint(offsets[i], fallbacks[i]);
                var free = EchoNpc.FreeSpot(new Vector2(p.x, p.z));
                p = new Vector3(free.x, EchoTerrain.Height(free.x, free.y), free.y);
                if (i == 0) firstPos = p;

                var root = new GameObject("HomeFlowerBed_" + i);
                root.transform.position = p;

                var soil = new GameObject("soil").AddComponent<SpriteRenderer>();
                soil.transform.SetParent(root.transform, false);
                soil.transform.localPosition = Vector3.up * 0.04f;
                soil.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                soil.transform.localScale = Vector3.one * 1.35f;
                soil.sprite = EchoFx.Disc;
                soil.sharedMaterial = EchoFx.Glow;
                soil.color = new Color(0.24f, 0.16f, 0.10f, 0.72f);
                soil.sortingOrder = 2;

                var bloomObj = new GameObject("bloom");
                bloomObj.transform.SetParent(root.transform, false);
                bloomObj.transform.localPosition = Vector3.up * 0.06f;
                bloomObj.transform.localScale = Vector3.one * 1.1f;
                bloomObj.AddComponent<EchoBillboard>();
                var bloomSr = bloomObj.AddComponent<SpriteRenderer>();
                bloomSr.sprite = sp;
                bloomSr.sharedMaterial = new Material(Shader.Find("Echo/SpriteLit") ?? Shader.Find("Sprites/Default"));
                bloomSr.color = new Color(0.62f, 0.56f, 0.42f, 1f);
                bloomSr.sortingOrder = 18;

                var it = root.AddComponent<EchoInteractable>();
                it.id = "home_flower";
                it.title = "雾灯花苗";
                it.verb = "查看花苗";
                it.radius = 2.0f;
                it.promptHeight = 1.4f;

                EchoWorld.RegisterFlowerBed(root.transform, bloomSr);
            }
            if (firstPos != Vector3.zero) EchoStory.SetAnchorTarget("home_flower", firstPos);
        }

        // ------------------------------------------------------------------ villagers
        static EchoNpc.Slot S(float h, float x, float z, string doing, bool inside, params string[] lines) => new EchoNpc.Slot { hour = h, at = new Vector2(x * EchoTerraceScene.MapScale, z * EchoTerraceScene.MapScale), doing = doing, inside = inside, lines = lines };
        static EchoNpc.Slot W(float h, Vector3 worldPos, string doing, bool inside, params string[] lines) => new EchoNpc.Slot { hour = h, at = new Vector2(worldPos.x, worldPos.z), doing = doing, inside = inside, lines = lines };

        void SpawnNpcs()
        {
            if (!holder) return;
            var motherSpot = HomeWorldPoint(new Vector3(1.6f, 0f, 5.1f), new Vector2(3.8f, -9.2f));
            var fatherSpot = HomeWorldPoint(new Vector3(-2.6f, 0f, 4.7f), new Vector2(-1.5f, -9.6f));
            EchoStory.SetAnchorTarget("npc_mother", motherSpot);
            EchoStory.SetAnchorTarget("npc_father", fatherSpot);

            var teacherSpot = new Vector2(0.5f * EchoTerraceScene.MapScale, 5.2f * EchoTerraceScene.MapScale);
            EchoStory.SetAnchorTarget("npc_teacher", new Vector3(teacherSpot.x, EchoTerrain.Height(teacherSpot.x, teacherSpot.y), teacherSpot.y));

            var lukaSpot = new Vector2(14.5f * EchoTerraceScene.MapScale, -9.2f * EchoTerraceScene.MapScale);
            EchoStory.SetAnchorTarget("npc_nomi", new Vector3(lukaSpot.x, EchoTerrain.Height(lukaSpot.x, lukaSpot.y), lukaSpot.y));
            EchoStory.SetAnchorTarget("npc_luka", new Vector3(lukaSpot.x, EchoTerrain.Height(lukaSpot.x, lukaSpot.y), lukaSpot.y));

            Npc("elder", "村长奥尔温", new Color(0.84f, 0.78f, 0.96f), 0.96f, new[]
            {
                S(0f, -10.8f, 7.2f, "在家休息", true, "村长奥尔温|……（屋里传来均匀的鼾声）"),
                S(6.5f, 3.5f, 3.8f, "清晨在广场巡视", false, "村长奥尔温|早啊，{player}。晨雾还没散干净，走路当心脚下。", "村长奥尔温|每天这个时候我都会绕广场走一圈，看看雾灯柱有没有熄的。"),
                S(11.5f, 0f, 10.2f, "在礼拜堂前整理灯油", false, "村长奥尔温|灯油得在正午前添好。『雾散之前，灯不熄』——这是雾灯谷的老规矩。"),
                S(14.5f, -10f, 15.5f, "在水井边和人闲聊", false, "村长奥尔温|井水今天格外清，底下那点青光也比往常亮些。{player}，去上课了吗？"),
                S(18f, -3.8f, 3.6f, "傍晚在广场看灯点亮", false, "村长奥尔温|等灯一盏盏亮起来，这一天才算过完。快回家吃饭吧，{player}。"),
                S(21f, -10.8f, 7.2f, "回家睡觉", true, "村长奥尔温|……"),
            });
            Npc("smith", "格兰特", new Color(0.72f, 0.62f, 0.54f), 1.08f, new[]
            {
                S(0f, -12.5f, -12.8f, "在公会歇息", true, "格兰特|……"),
                S(6f, -18.5f, -10.8f, "整理冒险者装备", false, "格兰特|哟，{player}，雷纳德家的短剑还顺手吧？", "格兰特|听说东边草甸近来有回响种出没，想抓伙伴的话多带些『共鸣捕捉符』。"),
                S(12f, 6f, -6.5f, "在广场吃午饭", false, "格兰特|吃饭的时候不接委托。"),
                S(13.5f, -18.5f, -10.8f, "下午巡看委托板", false, "格兰特|等你魔法和伙伴再磨炼磨炼，可以来公会看看新委托。"),
                S(18f, 10.8f, 10.8f, "在旅舍喝一杯", false, "格兰特|和老伙计们聊聊过去冒险的日子，真惬意啊。"),
                S(22f, -12.5f, -12.8f, "回家睡觉", true, "格兰特|……"),
            });
            Npc("trader", "玛娅", new Color(0.96f, 0.84f, 0.62f), 0.98f, new[]
            {
                S(0f, -14.8f, -0.3f, "在面包房休息", true, "玛娅|……"),
                S(7f, -13.5f, -1.2f, "清晨在面包房门前招呼", false, "玛娅|早上好呀，{player}！刚出炉的麦香面包给你留了两个。", "玛娅|艾薇娜一早就去广场找瑟琳老师了，你快过去吧。"),
                S(17f, 4.5f, -5.2f, "傍晚在集市聊天", false, "玛娅|今天面包全卖光啦，谢谢大伙儿照顾生意。"),
                S(21.5f, -14.8f, -0.3f, "回面包房休息", true, "玛娅|……"),
            });
            Npc("luoya", "艾薇娜", new Color(1f, 0.78f, 0.86f), 0.84f, new[]
            {
                S(0f, -12.6f, -2.2f, "在家睡觉", true, "艾薇娜|……"),
                S(6.5f, -2.2f, 3.6f, "在水泉边练习水波", false, "艾薇娜|{player}！你看水泉里的涟漪，不用吟唱我还是抓不太准节奏呢。"),
                S(13f, -12.6f, -2.2f, "回面包房帮妈妈看炉子", false, "艾薇娜|我在帮妈妈玛娅看烤箱呢，{player} 要不要拿一块热面包？"),
                S(16f, -2.2f, 3.6f, "回到水泉边练魔法", false, "艾薇娜|课后我们再一起练无吟唱吧，{player}。"),
                S(19.5f, -12.6f, -2.2f, "回家吃晚饭", true, "艾薇娜|……"),
            });
            // 父母驻守 House_Home 自家小院外（若无 House_Home 则落在村南空地）
            Npc("mother", "梅莉娅", new Color(0.98f, 0.88f, 0.92f), 0.98f, new[]
            {
                W(0f, motherSpot, "在自家小院外晒草药", false, "梅莉娅|早安，{player}。先在院外练练手，帮我浇灌那几株雾灯花苗吧。"),
            });
            Npc("father", "雷纳德", new Color(0.76f, 0.84f, 0.96f), 1.05f, new[]
            {
                W(0f, fatherSpot, "在自家院旁修篱笆", false, "雷纳德|站稳下盘，顺着土路去广场找瑟琳老师吧，{player}。"),
            });
            Npc("teacher", "瑟琳", new Color(0.68f, 0.86f, 1.0f), 0.96f, new[]
            {
                S(0f, 0.5f, 5.2f, "在广场水泉旁翻看魔法笔记", false, "瑟琳|哼哼，雾灯水泉今天的波动很特别呢……啊，{player} 来啦！"),
                S(13f, -0.5f, 4.6f, "在水泉边记录频率", false, "瑟琳|不借助固定咒文、直接感应流动魔力——这正是无吟唱的真谛哦。"),
            });
            Npc("nomi", "卢卡", new Color(1f, 0.78f, 0.54f), 0.84f, new[]
            {
                S(0f, 14.5f, -9.2f, "在河畔石桥头张望", false, "卢卡|{player}！草甸上的小家伙们超有精神，快来和我一起捕捉回响伙伴吧！"),
            });
        }

        void Npc(string key, string title, Color tint, float scale, EchoNpc.Slot[] plan)
        {
            for (int k = 0; k < plan.Length; k++) plan[k].at = EchoNpc.FreeSpot(plan[k].at);   // door fronts guessed from the map may sit inside a collider
            var root = new GameObject("npc_" + key); var p0 = plan[0].at; root.transform.position = new Vector3(p0.x, EchoTerrain.Height(p0.x, p0.y), p0.y);
            GameObject real = null; foreach (var n in npcTpls) if (n != null && n.key == key) real = n.tpl;
            var h = Instantiate(real ? real : holder.gameObject, root.transform); h.name = "sprite"; h.SetActive(true); h.transform.localPosition = Vector3.zero;
            if (!real)   // no exported art yet: the adventurer, tinted and scaled
            {
                var sr = h.GetComponent<SpriteRenderer>(); sr.color = tint;
                var kh = h.GetComponent<EchoKeepHeight>(); if (kh) kh.target *= scale;
            }
            var a = h.GetComponent<Animator>();
            if (shadow) { var sh = Instantiate(shadow.gameObject, root.transform); sh.name = "shadow"; }
            var it = root.AddComponent<EchoInteractable>(); it.id = "npc_" + key; it.title = title; it.verb = "交谈"; it.radius = 2.2f; it.promptHeight = 2.6f * scale;
            var npc = root.AddComponent<EchoNpc>(); npc.npcName = key; npc.plan = plan;
            npc.Init(a, it, root.GetComponentsInChildren<Renderer>());
        }

        // ------------------------------------------------------------------ pet
        void SpawnPet()
        {
            var root = new GameObject("铃尾兔"); var p = player.transform.position + new Vector3(-1.5f, 0, -1f); root.transform.position = new Vector3(p.x, EchoTerrain.Height(p.x, p.z), p.z);
            var v = Body(petTpl, root.transform);
            if (shadow) { var sh = Instantiate(shadow.gameObject, root.transform); sh.name = "shadow"; sh.transform.localScale *= 0.55f; }
            var pet = root.AddComponent<EchoPet>(); pet.vis = v.transform; pet.pl = player;
        }

        // ------------------------------------------------------------------ village green critters
        void SpawnMoss()
        {
            if (!mossTpl) return; int k = 0;
            foreach (var a in new[] { new Vector2(-6f, 15f), new Vector2(15f, 3f), new Vector2(-3f, -16f) })
            {
                var c = EchoNpc.FreeSpot(a); var root = new GameObject("苔绒团_" + k); root.transform.position = new Vector3(c.x, EchoTerrain.Height(c.x, c.y), c.y);
                var v = Body(mossTpl, root.transform);
                if (shadow) { var sh = Instantiate(shadow.gameObject, root.transform); sh.name = "shadow"; sh.transform.localScale *= 0.8f; }
                var w = root.AddComponent<EchoWander>(); w.radius = 3f; w.speed = 0.7f;
                var it = root.AddComponent<EchoInteractable>(); it.id = "moss_" + k; it.title = "苔绒团"; it.verb = "观察"; it.radius = 1.8f; it.promptHeight = 1.4f;
                EchoStory.Override["moss_" + k] = new[] { "苔绒团|（它软软地蹭了蹭你的脚边，头顶的小芽抖了抖。）", "苔绒团|（雾灯谷的苔绒团总爱待在灯柱和水泉附近，据说是被青光吸引。）" };
                k++;
            }
        }

        // ------------------------------------------------------------------ enemies
        void SpawnShades()
        {
            // three kinds share one sprite (handbook §225): small and fast, the normal one, and a slow heavy one
            var plan = new[] { (new Vector2(62, -8), 0), (new Vector2(62, -8), 1), (new Vector2(70, -36), 0), (new Vector2(70, -36), 1), (new Vector2(54, 12), 2), (new Vector2(48, -30), 3), (new Vector2(40, -22), 3) };
            foreach (var (a, kind) in plan)
            {
                Vector3 pos = default; bool ok = false;
                for (int tries = 0; tries < 40 && !ok; tries++)
                {
                    var c = a + Random.insideUnitCircle * (3f + tries * 0.4f); pos = new Vector3(c.x, EchoTerrain.Height(c.x, c.y), c.y);
                    ok = EchoTerrain.CanStep(pos + Vector3.right * 0.3f, pos);
                }
                if (ok) Shade(pos, kind);
            }
        }

        void Shade(Vector3 pos, int kind)
        {
            int hp = kind == 0 ? 26 : kind == 1 ? 45 : kind == 2 ? 95 : 70;
            float speed = kind == 0 ? 3.9f : kind == 1 ? 2.7f : kind == 2 ? 1.9f : 2.2f;
            int dmg = kind == 0 ? 6 : kind == 1 ? 9 : kind == 2 ? 15 : 11;
            float scale = kind == 0 ? 1.2f : kind == 1 ? 1.7f : kind == 2 ? 2.4f : 2.0f;
            Color tint = kind == 0 ? new Color(0.86f, 0.74f, 1f) : kind == 1 ? Color.white : kind == 2 ? new Color(0.52f, 0.36f, 0.78f) : new Color(0.55f, 0.85f, 0.5f);
            var root = new GameObject(kind == 0 ? "雾影_小" : kind == 1 ? "雾影" : kind == 2 ? "雾影_厚" : "苔兽"); root.transform.position = pos;
            var v = Body(shadeTpl, root.transform); var sr = v.GetComponent<SpriteRenderer>();
            if (shadeTpl) v.transform.localScale = Vector3.one * (scale / 1.7f);   // exported sprite is authored at the normal size
            sr.color = tint;
            if (shadow) { var sh = Instantiate(shadow.gameObject, root.transform); sh.name = "shadow"; sh.transform.localScale *= 0.7f * (scale / 1.7f); }
            var tg = root.AddComponent<EchoTarget>(); tg.respawn = 25f; tg.Bind(v.transform); tg.Configure(hp, true, 3.0f * (scale / 1.7f) + 0.5f);
            tg.onDown = () => { EchoFx.Burst(root.transform.position + Vector3.up * 0.8f, new Color(0.55f, 0.4f, 0.9f, 0.9f), 24, 2.6f, 0.3f, 0.8f, -0.1f, 1f); EchoStory.Add("shade", 2, "shades_done"); EchoHud.Toast("雾影消散了"); };
            var e = root.AddComponent<EchoEnemy>(); e.speed = speed; e.damage = dmg; e.baseColor = tint; e.Init(tg, sr, player);
            tg.onRespawn = () => { root.transform.position = e.home; };
        }

        // ------------------------------------------------------------------ scripted verification
        IEnumerator LifeTest()
        {
            yield return new WaitForSeconds(1f);
            var sk = player.GetComponent<EchoSkill>(); var mg = player.GetComponent<EchoMagic>(); EchoEnemy foe = null;
            foreach (var e in EchoEnemy.All) { foe = e; break; }
            Debug.Log($"[Life] shades={EchoEnemy.All.Count} npcs={FindObjectsByType<EchoNpc>(FindObjectsSortMode.None).Length}");
            if (foe)
            {
                var fp = foe.transform.position; player.transform.position = fp + new Vector3(-4f, 0, 0); player.transform.position = new Vector3(player.transform.position.x, EchoTerrain.Height(player.transform.position.x, player.transform.position.z), player.transform.position.z);
                yield return new WaitForSeconds(4f);   // it notices, chases, winds up, hits
                Debug.Log($"[Life] after chase: hits taken={EchoVitals.Hits} hp={EchoVitals.Instance.Hp}");
                for (int i = 0; i < 4; i++) { player.Face(foe.transform.position); sk.Cast(); yield return new WaitForSeconds(1.2f); }
                EchoPet.Instance.PounceAt(foe.GetComponent<EchoTarget>()); yield return new WaitForSeconds(1.5f);
            }
            EchoStory.Fire("learn_fire"); EchoStory.Fire("learn_wind"); EchoStory.Fire("learn_heal");   // element lessons (handbook 212) for the test
            // resonance: wet a stump, then the rabbit shocks it
            EchoTarget st = null; foreach (var t in EchoTarget.All) if (t.name.StartsWith("训练桩")) { st = t; break; }
            if (st)
            {
                var sp = st.transform.position; player.transform.position = new Vector3(sp.x - 5f, EchoTerrain.Height(sp.x - 5f, sp.z), sp.z);
                yield return new WaitForSeconds(1.5f);
                mg.aimOverride = () => st.transform.position; mg.CastFor(0.8f); yield return new WaitForSeconds(2.2f);
                Debug.Log("[Life] stump wet=" + st.Wet); EchoPet.Instance.PounceAt(st); yield return new WaitForSeconds(1.5f);
            }
            if (st)   // magic forms: compressed bullet vs mist vs ball on the same stump, then a dodge
            {
                for (int f = 0; f < 3; f++)
                {
                    EchoMagic.Form = f; int h0 = st.Hp; mg.aimOverride = () => st.transform.position; mg.CastFor(1.0f); yield return new WaitForSeconds(2.4f);
                    Debug.Log($"[Life] form {EchoMagic.FormNames[f]}: stump hp {h0}->{st.Hp} wet={st.Wet}");
                }
                // elements: fire on a dry stump (burns), wind through the burning one (blaze), water then fire (steam), heal
                for (int f = 3; f <= 5; f++)
                {
                    EchoMagic.Form = f; int h0 = st.Hp; int v0 = EchoVitals.Instance.Hp; mg.aimOverride = () => st.transform.position; mg.CastFor(1.0f); yield return new WaitForSeconds(2.4f);
                    Debug.Log($"[Life] form {EchoMagic.FormNames[f]}: stump hp {h0}->{st.Hp} burning={st.Burning} player hp {v0}->{EchoVitals.Instance.Hp}");
                }
                yield return new WaitForSeconds(6f);   // let the stump respawn and dry, then fire + wind on it: burn, then blaze
                for (int f = 3; f <= 4; f++) { EchoMagic.Form = f; mg.aimOverride = () => st.transform.position; mg.CastFor(0.8f); yield return new WaitForSeconds(f == 3 ? 1.6f : 2.2f); Debug.Log($"[Life] {EchoMagic.FormNames[f]} on fresh stump: hp {st.Hp} burning={st.Burning} blaze={EchoStory.Has("blaze_chain")}"); }
                EchoMagic.Form = 0; mg.aimOverride = null;
                var p0 = player.transform.position; player.SendMessage("DashTest", SendMessageOptions.DontRequireReceiver); yield return new WaitForSeconds(0.6f);
                Debug.Log($"[Life] dash moved {Vector3.Distance(p0, player.transform.position):F1} m");
            }
            foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None))   // every leg of every routine must be walkable
                for (int k = 0; k < n.plan.Length; k++)
                {
                    var a = n.plan[k].at; var b = n.plan[(k + 1) % n.plan.Length].at;
                    if (!EchoNpc.Reachable(a, b, n.speed, out var end)) Debug.Log($"[Life] ROUTE BLOCKED {n.npcName} leg {k}: {a} -> {b} stalls at {end}");
                }
            Debug.Log("[Life] route audit done");
            // a fast day: every NPC place per game hour
            EchoClock.Reset(0f, 600f); mg.aimOverride = null; int lastH = -1;
            for (float t = 0; t < 14.5f; t += Time.deltaTime)
            {
                int hh = Mathf.FloorToInt(EchoClock.Hour);
                if (hh != lastH && hh % 2 == 0)
                {
                    lastH = hh;
                    foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None)) Debug.Log($"[Life] {hh:00}:00 {n.npcName} at {n.transform.position.x:0.0},{n.transform.position.z:0.0} {(n.Indoors ? "indoors" : "out")} — {n.Doing}");
                }
                yield return null;
            }
            Debug.Log("[Life] done"); Application.Quit();
        }
    }
}
