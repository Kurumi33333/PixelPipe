using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Greatsword-first turn-based combat: weak early magic applies weapon enchantments &amp; buffs,
    /// Noita runes trigger elemental chains/break bonuses, and first battle shows concise tutorial hints.</summary>
    public sealed partial class EchoBattle
    {
        int heroEnchantElem;
        int heroEnchantTurns;
        int heroAtkBuffTurns;
        readonly Dictionary<Foe, int> foeWetTurns = new();

        static Skill[] BuildHeroSkills() => new[]
        {
            new Skill("双手重斩", Phys, 4, 28),
            new Skill("微光·水附魔", Water, 4, 0),
            new Skill("微风·迅步", Wind, 4, 0),
            new Skill("微弱水弹", Water, 6, 9),
        };

        void ResetBattleBuffs()
        {
            heroEnchantElem = 0;
            heroEnchantTurns = 0;
            heroAtkBuffTurns = 0;
            foeWetTurns.Clear();
        }

        static bool IsSelfBuffSkill(Skill sk) => sk != null && (sk.name == "微光·水附魔" || sk.name == "微风·迅步");
        static bool IsMeleeSwordSkill(Skill sk) => sk == null || sk.name == "双手重斩";

        static void StatsOverride(EchoMob.Kind k, out int weak, out int shield)
        {
            switch (k)
            {
                case EchoMob.Kind.Slime: weak = (1 << Phys) | (1 << Water); shield = 2; break;
                case EchoMob.Kind.Bat: weak = (1 << Phys) | (1 << Wind); shield = 2; break;
                case EchoMob.Kind.Snake: weak = (1 << Water) | (1 << Wind); shield = 3; break;
                case EchoMob.Kind.Beetle: weak = (1 << Wind) | (1 << Water); shield = 4; break;
                case EchoMob.Kind.Ghost: weak = (1 << Fire) | (1 << Wind); shield = 2; break;
                case EchoMob.Kind.Mushroom: weak = (1 << Fire) | (1 << Phys); shield = 3; break;
                default: weak = (1 << Phys) | (1 << Fire); shield = 2; break;
            }
        }

        void TickMemberTurnStart(Member m)
        {
            if (m == null || !m.hero) return;
            if (heroEnchantTurns > 0 && --heroEnchantTurns == 0) heroEnchantElem = 0;
            if (heroAtkBuffTurns > 0) heroAtkBuffTurns--;
        }

        void TickFoeTurnEnd(Foe f)
        {
            if (f != null && foeWetTurns.TryGetValue(f, out int w) && w > 0)
            {
                if (w <= 1) foeWetTurns.Remove(f);
                else foeWetTurns[f] = w - 1;
            }
        }

        void ApplyWet(Foe f, int turns)
        {
            if (f == null || !f.Alive) return;
            int prev = foeWetTurns.TryGetValue(f, out int w) ? w : 0;
            foeWetTurns[f] = Mathf.Max(prev, turns);
        }

        int HeroDamageScale(Member m, Skill sk)
        {
            int raw = sk != null ? sk.power : (m != null ? m.atk : 16);
            if (m != null && m.hero && IsMeleeSwordSkill(sk) && heroAtkBuffTurns > 0)
                raw = Mathf.RoundToInt(raw * 1.35f);
            return raw;
        }

        IEnumerator ExecuteSelfBuff(Member m, Skill sk)
        {
            m.Mana -= sk.cost;
            Pose(m, "cast_", m.tr.position + R);
            Cam(m, 0.10f);
            var anchor = new GameObject("EnchantAnchor");
            anchor.transform.position = m.tr.position + Vector3.up * 1.0f;
            var charge = EchoBattleVfx.AttachChargeVisual(anchor.transform, sk.elem, isCastElement: false, scale: 1.05f);
            EchoSfx.Play("chip", 0.45f, 1.25f);
            yield return new WaitForSeconds(0.26f);
            EchoBattleVfx.ReleaseProjectileVisual(charge);
            Destroy(anchor);

            if (sk.name == "微光·水附魔")
            {
                heroEnchantElem = Water;
                heroEnchantTurns = 3;
                EchoBattleVfx.PlayImpact(m.tr.position + Vector3.up * 0.9f, R, Water, false, false, 0);
                EchoDamageNumber.Show(m.tr.position + Vector3.up * 2.1f, "剑刃水附魔 · 3回合", EchoDamageNumber.Style.Info, ElemCol[Water]);
            }
            else
            {
                heroEnchantElem = Wind;
                heroEnchantTurns = 2;
                heroAtkBuffTurns = 2;
                EchoBattleVfx.PlayImpact(m.tr.position + Vector3.up * 0.9f, R, Wind, false, false, 0);
                EchoDamageNumber.Show(m.tr.position + Vector3.up * 2.1f, "斗志+35% · 风附魔", EchoDamageNumber.Style.Info, ElemCol[Wind]);
            }
            EchoSfx.Play("revive", 0.55f, 1.18f);
            yield return new WaitForSeconds(0.32f);
            if (m.hero && foes.Count > 0 && foes[0].tr) pl.Aim(foes[0].tr.position, "battle_idle_", 0f);
        }

        IEnumerator ApplyPostHitEffects(Member m, Foe foe, int elem, Skill sk)
        {
            if (m == null || foe == null || !foe.Alive) yield break;
            if (elem == Water) ApplyWet(foe, 2);

            if (m.hero && IsMeleeSwordSkill(sk) && heroEnchantElem > 0)
            {
                int bonusDmg = Mathf.Max(6, Mathf.RoundToInt(m.atk * 0.55f));
                yield return Hurt(m, foe, heroEnchantElem, bonusDmg);
                if (heroEnchantElem == Water && foe.Alive) ApplyWet(foe, 2);

                if (foe.Alive && heroEnchantElem == Water && EchoRunes.IsEquipped("water_spread") && foeWetTurns.ContainsKey(foe))
                {
                    EchoDamageNumber.Show(foe.tr.position + Vector3.up * 2.1f, "词条·水润扩散！", EchoDamageNumber.Style.Combo, new Color(0.45f, 0.92f, 1f));
                    if (foe.shield > 0 && !foe.broken)
                    {
                        foe.shield--;
                        if (foe.shield == 0) { foe.broken = true; foe.recover = false; }
                    }
                    yield return Hurt(m, foe, Water, Mathf.Max(8, Mathf.RoundToInt(m.atk * 0.65f)));
                }
                if (foe.Alive && EchoRunes.IsEquipped("ember_spark"))
                {
                    EchoDamageNumber.Show(foe.tr.position + Vector3.up * 1.9f, "词条·余烬火花", EchoDamageNumber.Style.Combo, ElemCol[Fire]);
                    yield return Hurt(m, foe, Fire, Mathf.Max(5, Mathf.RoundToInt(m.atk * 0.35f)));
                }
            }
        }

        string GetBattleTutorialTip()
        {
            if (EchoStory.Has("first_capture") || cur == null || !cur.hero) return null;
            bool anyBroken = foes.Exists(f => f.Alive && f.broken);
            if (anyBroken)
                return "教学 · 目标已破盾！打开【道具 → 共鸣捕捉符】即可收服它！";
            if (heroEnchantElem == 0 && heroAtkBuffTurns == 0)
                return "教学 · 初期魔法不直接输出，先用【剑技/魔 → 微光·水附魔】给双手剑上 Buff！";
            return "教学 · 剑已附魔！用【攻击 / 双手重斩】（按 Q 可 BP 增幅）打破敌人护盾！";
        }

        void GetHeroActiveBuffLabels(List<(string text, Color col)> outList)
        {
            outList.Clear();
            if (heroEnchantElem > 0 && heroEnchantTurns > 0)
                outList.Add(($"{ElemName[heroEnchantElem]}附魔·{heroEnchantTurns}", ElemCol[heroEnchantElem]));
            if (heroAtkBuffTurns > 0)
                outList.Add(($"斗志+35%·{heroAtkBuffTurns}", new Color(1f, 0.85f, 0.42f)));
        }

        int GetFoeWetTurns(Foe f) => f != null && foeWetTurns.TryGetValue(f, out int w) ? w : 0;
    }
}
