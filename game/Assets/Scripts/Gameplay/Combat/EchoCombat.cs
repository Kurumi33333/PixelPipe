using UnityEngine;

namespace EchoDemo
{
    /// <summary>The player's crit and combo rules (handbook §517), one place for every damage source the player owns.
    ///   crit chance  12 % base, +4 % per combo step (at most +20 %), +10 % against a wet or burning target
    ///   crit damage  x1.8, shown with the CRIT number and the tier-2 feel, and stuns the target for 0.8 s
    ///   combo        every landed player hit within 2.5 s of the last one adds a step; being hit breaks it
    ///   finisher     the third punch of a chain always crits (EchoSkill)</summary>
    public static class EchoCombat
    {
        public const float BaseCrit = 0.12f, ComboCrit = 0.04f, MaxComboCrit = 0.20f, WeakCrit = 0.10f, CritMult = 1.8f, ComboWindow = 2.5f, StunSeconds = 0.8f;
        public static int Combo { get; private set; }
        public static int Crits, Landed;   // session counters (test logging)
        public static System.Func<float> rng;   // test hook: a fixed roll instead of Random.value
        static float comboUntil;

        public static float Chance(EchoTarget t)
        {
            if (Time.time > comboUntil) Combo = 0;
            float c = BaseCrit + Mathf.Min(MaxComboCrit, Combo * ComboCrit);
            if (t && (t.Wet || t.Burning)) c += WeakCrit;
            return c;
        }

        /// <summary>Roll one player hit: returns the damage to deal and whether it crit. `force` makes it a sure crit (finisher).</summary>
        public static int Roll(int baseDamage, EchoTarget t, out bool crit, bool force = false)
        {
            crit = force || (rng != null ? rng() : Random.value) < Chance(t);
            return crit ? Mathf.RoundToInt(baseDamage * CritMult) : baseDamage;
        }

        /// <summary>A player hit landed: grow the combo and announce it from the third step on.</summary>
        public static void Land(Vector3 at, bool crit)
        {
            if (Time.time > comboUntil) Combo = 0;
            Combo++; comboUntil = Time.time + ComboWindow; Landed++; if (crit) Crits++;
            if (Combo >= 3) EchoDamageNumber.Show(at + Vector3.up * 0.75f, Combo + " 连击", EchoDamageNumber.Style.Combo);
        }

        /// <summary>The player was hit: the combo is gone.</summary>
        public static void Break() { Combo = 0; comboUntil = 0; }
    }
}
