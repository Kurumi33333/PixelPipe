using UnityEngine;

namespace EchoDemo
{
    /// <summary>Runtime director for Room01_HomeHomestead: spawns upper-terrace wild pets,
    /// handles Luka's starter capture kit, vine chest unlock, campfire rest, and rune grants.</summary>
    public sealed class EchoRoom01Director : MonoBehaviour
    {
        public GameObject vineCover;

        void Start()
        {
            EchoTerrain.RefreshActiveTerrain();
            EchoStory.Fired -= OnStoryFired;
            EchoStory.Fired += OnStoryFired;

            if (vineCover) vineCover.SetActive(!EchoStory.Has("open_vine_chest"));

            SpawnTerraceWildPets();
            if (!EchoStory.Has("talk_mother"))
                EchoHud.Banner("清晨 · 自家小院");
        }

        void OnDestroy()
        {
            EchoStory.Fired -= OnStoryFired;
        }

        void SpawnTerraceWildPets()
        {
            // Upper Level-1 meadow terrace (y ~ 1.25m via EchoTerrain.Height)
            if (!EchoStory.Has("first_capture"))
                EchoMob.Spawn(EchoMob.Kind.Slime, "critter-slime", new Vector3(5.0f, 0f, 18.8f), 1.0f);
            EchoMob.Spawn(EchoMob.Kind.Bat, "critter-bat", new Vector3(1.6f, 0f, 22.8f), 1.0f);
            EchoMob.Spawn(EchoMob.Kind.Snake, "critter-snake", new Vector3(-1.2f, 0f, 26.2f), 1.0f);
        }

        void OnStoryFired(string flag)
        {
            if (flag == "talk_father")
            {
                EchoSfx.Play("revive", 0.55f, 1.15f);
                EchoHud.Banner("获得武器 · 雷纳德的双手剑");
            }
            else if (flag == "talk_luka")
            {
                if (!EchoStory.Has("luka_gift"))
                {
                    EchoStory.Fire("luka_gift");
                    Items.Add("trap", 3);
                    Items.Add("potion", 2);
                    EchoSfx.Play("pickup", 0.65f);
                    EchoHud.Toast("卢卡递给你：共鸣捕捉符 ×3、治疗药水 ×2");
                }
            }
            else if (flag == "open_vine_chest")
            {
                if (vineCover)
                {
                    EchoPixelFx.Play("collect-burst", vineCover.transform.position + Vector3.up * 0.3f, 2.8f);
                    EchoFx.Burst(vineCover.transform.position + Vector3.up * 0.4f, new Color(0.45f, 0.95f, 1f, 0.95f), 22, 4.2f, 0.2f, 0.6f, 1.2f, 0.9f);
                    vineCover.SetActive(false);
                }
                EchoRunes.Grant("water_spread", autoEquipIfFree: false);
                EchoSfx.Play("revive", 0.7f, 1.25f);
                EchoHud.Banner("获得附魔词条石 · 水润扩散石（按 R 装配）");
            }
            else if (flag == "equip_first_rune")
            {
                EchoHud.Toast("已装配词条石：附魔水斩可触发「水润扩散」连锁！");
            }
        }

        public static void RestAtCampfire()
        {
            var vit = EchoVitals.Instance;
            if (vit) vit.Heal(vit.Max);
            EchoBattle.Mp = EchoBattle.MpMax;
            EchoSfx.Play("revive", 0.65f, 1.1f);
            var pl = EchoHud.PlayerPos;
            if (pl.HasValue)
                EchoFx.Burst(pl.Value + Vector3.up * 0.8f, new Color(1f, 0.88f, 0.48f, 0.9f), 18, 2.8f, 0.25f, 0.6f, 0.5f, 0.8f);
            EchoHud.Toast("在营火旁小憩片刻，生命与法力已完全恢复");
        }
    }
}
