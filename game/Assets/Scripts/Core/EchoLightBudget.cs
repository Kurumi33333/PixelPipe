using System;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>
    /// Main-thread gate for short-lived Echo point-light flashes.
    /// Call Request once before starting a flash and Release exactly once when that
    /// accepted flash ends or its pool slot is replaced. This class does not create
    /// lights and is intentionally not wired into EchoLightFlash.
    /// </summary>
    public static class EchoLightBudget
    {
        /// <summary>Priority constants accepted by Request: normal hit &lt; crit &lt; resonance.</summary>
        public const int PriorityNormalHit = 0;
        public const int PriorityCrit = 1;
        public const int PriorityResonance = 2;

        /// <summary>
        /// Maximum simultaneously accepted flashes. Default balanced preset is 8;
        /// configure to 4 (low), 8 (balanced), or 12 (high) during startup.
        /// </summary>
        public static int MaxConcurrent = 8;

        /// <summary>Rolling-window length in seconds.</summary>
        public const double LuminanceWindowSeconds = 0.5;

        // Relative luminance units per accepted request; capacity 16 per 0.5 s.
        // Resonance is deliberately cheaper so important feedback survives saturation.
        private const int WindowLuminanceCapacity = 16;
        private const int NormalCost = 4;
        private const int CritCost = 2;
        private const int ResonanceCost = 1;

        private static readonly object Sync = new object();
        private static int activeCount;
        private static int windowSpent;
        private static double windowStartedAt = double.NaN;

        /// <summary>
        /// Reserves one active slot and the priority's relative luminance units.
        /// Returns false for invalid priorities, concurrency saturation, or exhausted
        /// 0.5 s luminance budget. No allocations occur during normal calls.
        /// Thread-safe for callers, though Unity light operations must remain on main thread.
        /// </summary>
        public static bool Request(int priority)
        {
            int cost;
            switch (priority)
            {
                case PriorityNormalHit: cost = NormalCost; break;
                case PriorityCrit: cost = CritCost; break;
                case PriorityResonance: cost = ResonanceCost; break;
                default: return false;
            }

            lock (Sync)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (double.IsNaN(windowStartedAt) || now - windowStartedAt >= LuminanceWindowSeconds)
                {
                    windowStartedAt = now;
                    windowSpent = 0;
                }

                int limit = Mathf.Max(0, MaxConcurrent);
                if (activeCount >= limit || windowSpent + cost > WindowLuminanceCapacity)
                    return false;

                activeCount++;
                windowSpent += cost;
                return true;
            }
        }

        /// <summary>
        /// Releases one previously accepted active slot. Calls when count is already
        /// zero are harmless. Window luminance units are not refunded; this limits
        /// repeated bursts within the same half-second interval.
        /// </summary>
        public static void Release()
        {
            lock (Sync)
            {
                if (activeCount > 0)
                    activeCount--;
            }
        }
    }
}
