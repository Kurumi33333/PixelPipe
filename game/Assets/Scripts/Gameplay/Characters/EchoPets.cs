using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Species combat presets and timed player slow effects.</summary>
    public static class EchoPets
    {
        public struct SpeciesStats
        {
            public readonly float attackInterval;
            public readonly int damage;
            public readonly float range;
            public readonly float slowAmount;
            public readonly float slowDuration;

            public SpeciesStats(float interval, int hitDamage, float attackRange = 6f, float slow = 0f, float slowTime = 0f)
            {
                attackInterval = interval;
                damage = hitDamage;
                range = attackRange;
                slowAmount = slow;
                slowDuration = slowTime;
            }
        }

        static readonly Dictionary<string, SpeciesStats> speciesTable = new()
        {
            ["铃尾兔"] = new SpeciesStats(2.6f, 14, 7f),
            ["苔绒团"] = new SpeciesStats(3.2f, 12, 6.5f),
            ["晶鸣鸟"] = new SpeciesStats(2.2f, 16, 8f),
            ["星痕狐"] = new SpeciesStats(2.8f, 18, 7.5f),
            ["岩壳龟"] = new SpeciesStats(4.0f, 15, 6f, 0.25f, 1.0f),
            ["孢子花兽"] = new SpeciesStats(3.8f, 16, 7f),
            ["浅层雾影"] = new SpeciesStats(2.5f, 15, 7.5f),
            ["雾影_小"] = new SpeciesStats(2.2f, 10),
            ["雾影"] = new SpeciesStats(3.5f, 14),
            ["雾影_厚"] = new SpeciesStats(5f, 22, 9f),
            ["苔兽"] = new SpeciesStats(4f, 12, 6f, 0.30f, 1f),
        };

        sealed class SlowState : MonoBehaviour
        {
            EchoPlayer player;
            float originalWalkSpeed;
            float slowUntil;
            float factor = 1f;

            void Awake()
            {
                player = GetComponent<EchoPlayer>();
                originalWalkSpeed = player.walkSpeed;
            }

            void Update()
            {
                if (Time.time >= slowUntil && factor < 1f)
                {
                    player.walkSpeed = originalWalkSpeed;
                    factor = 1f;
                }
            }

            public void Apply(float amount, float duration)
            {
                if (factor >= 1f) originalWalkSpeed = player.walkSpeed;
                factor = Mathf.Min(factor, 1f - Mathf.Clamp01(amount));
                slowUntil = Mathf.Max(slowUntil, Time.time + duration);
                player.walkSpeed = originalWalkSpeed * factor;
            }
        }

        public static SpeciesStats For(string species)
        {
            return speciesTable.TryGetValue(species, out var stats)
                ? stats
                : new SpeciesStats(3.5f, 14);
        }

        public static void ApplyPlayerSlow(EchoPlayer player, float amount, float duration)
        {
            if (!player || amount <= 0f || duration <= 0f) return;
            var state = player.GetComponent<SlowState>();
            if (!state) state = player.gameObject.AddComponent<SlowState>();
            state.Apply(amount, duration);
        }
    }
}
