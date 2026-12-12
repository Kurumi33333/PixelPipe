using UnityEngine;

namespace EchoDemo
{
    /// <summary>Runtime look settings for the HD-2D light pass (task 3 / module S5), kept in one place so the mood can be tuned
    /// without touching behaviour: the warm lamp and window glow that spends the scene's point-light budget (EchoLanterns)
    /// and the daytime geometry light shafts (EchoShafts). Plain statics — nothing here is serialised, nothing
    /// allocates, and a scene that never builds one of those effects simply ignores the block. The two colours are readonly so a
    /// shader/material tint cannot be silently written back into the shared config; the numbers stay writable for live tuning.</summary>
    public static class EchoLightLookSettings
    {
        // ------------------------------------------------------------------ colours
        /// <summary>Warm lamp / window glow (the tone EchoLanterns used before this config existed).</summary>
        public static readonly Color WarmColor = new Color(1f, 0.72f, 0.38f);

        /// <summary>Cool mist-lamp tint retained for the valley's blue landmark beacons.</summary>
        public static readonly Color MistColor = new Color(0.78f, 0.95f, 1f);

        /// <summary>Daytime sun shafts: warm sunlit golden-amber matching the OT2 raking sun.</summary>
        public static readonly Color ShaftColor = new Color(1f, 0.89f, 0.65f);

        // ------------------------------------------------------------------ lamps and windows (EchoLanterns / EchoWindowGlow)
        /// <summary>How many point lights the lamp + window pass may keep alive at once (the scene is capped at 8).</summary>
        public static int MaxLampWindowLights = 8;

        /// <summary>Lamps and windows farther than this from the player are neither lit nor animated.</summary>
        public static float MaxLightDistance = 60f;

        /// <summary>Intensity of a lit street lamp / lantern pool.</summary>
        public static float LampIntensity = 1.8f;

        /// <summary>Range of a lit street lamp / lantern pool, in metres.</summary>
        public static float LampRange = 6f;

        /// <summary>Intensity of a glowing window (cheap self-illumination, not a second point light per window).</summary>
        public static float WindowIntensity = 1.2f;

        /// <summary>Range of the small ground halo a lit window puts down, in metres.</summary>
        public static float WindowRange = 4f;

        /// <summary>No window lights up before this hour.</summary>
        public static float WindowOnMinHour = 18.4f;

        /// <summary>Every window is lit by this hour; each one picks its own moment in between.</summary>
        public static float WindowOnMaxHour = 21.2f;

        /// <summary>No window is allowed to go dark before this hour.</summary>
        public static float WindowOffMinHour = 5.4f;

        /// <summary>Every window is dark by this hour; each one picks its own moment in between.</summary>
        public static float WindowOffMaxHour = 7.2f;

        /// <summary>Seconds-to-hours style ramp a single window fades over when it switches.</summary>
        public static float WindowTransitionHours = 0.55f;

        // ------------------------------------------------------------------ daytime shafts (EchoShafts)
        /// <summary>Peak additive intensity of each beam before its time-of-day and distance fades (subtle gossamer golden veil).</summary>
        public static float ShaftIntensity = 0.18f;

        /// <summary>What a shaft keeps at noon, as a fraction of the morning / afternoon peak (0 = no shafts at noon).</summary>
        public static float ShaftNoonFloor = 0.55f;

        /// <summary>Longest beam in metres, measured from the canopy / eave down along the sun direction.</summary>
        public static float ShaftLength = 15f;

        /// <summary>Width of the widest ribbon in metres; thin eaves scale this down.</summary>
        public static float ShaftWidth = 2.0f;

        /// <summary>The shafts are gone before this hour.</summary>
        public static float ShaftDayStartHour = 6.5f;

        /// <summary>The shafts are gone after this hour.</summary>
        public static float ShaftDayEndHour = 19f;

        /// <summary>Morning peak: strongest shafts of the day.</summary>
        public static float ShaftMorningPeakHour = 9f;

        /// <summary>Afternoon peak: strongest shafts of the day again, the other way round.</summary>
        public static float ShaftAfternoonPeakHour = 16.5f;

        /// <summary>Size of the beam pool: subtle angled golden sun-shafts around active tree canopies and high eaves.</summary>
        public static int MaxShafts = 6;
    }
}
