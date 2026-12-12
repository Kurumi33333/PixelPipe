using System;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Decoupled cross-layer state &amp; event bus bridging Core, Feedback, Rendering, and Gameplay with zero upward dependencies.</summary>
    public static class EchoWorldState
    {
        static bool inBattle;
        static bool inDialogue;
        static bool menuOpen;
        static bool insideInterior;
        static bool roomActive;

        /// <summary>HD-2D battle stage dimming factor (0 = full lit stage, 1 = deep spotlight dim during casting/high boost/break).</summary>
        public static float BattleStageDim;

        public static Func<bool> BattleCheck;
        public static Func<bool> DialogueCheck;
        public static Func<bool> MenuCheck;
        public static Func<bool> InteriorCheck;
        public static Func<bool> RoomCheck;
        public static Func<bool> UiBlockedCheck;
        public static Func<Transform> HeroFinder;

        public static bool InBattle
        {
            get => BattleCheck != null ? BattleCheck() : inBattle;
            set => inBattle = value;
        }

        public static bool InDialogue
        {
            get => DialogueCheck != null ? DialogueCheck() : inDialogue;
            set => inDialogue = value;
        }

        public static bool MenuOpen
        {
            get => MenuCheck != null ? MenuCheck() : menuOpen;
            set => menuOpen = value;
        }

        public static bool InsideInterior
        {
            get => InteriorCheck != null ? InteriorCheck() : insideInterior;
            set => insideInterior = value;
        }

        public static bool RoomActive
        {
            get => RoomCheck != null ? RoomCheck() : roomActive;
            set => roomActive = value;
        }

        public static bool UiBlocked => UiBlockedCheck != null && UiBlockedCheck();

        public static Transform HeroTransform;

        public static Transform ResolveHero()
        {
            if (HeroTransform) return HeroTransform;
            if (HeroFinder != null)
            {
                HeroTransform = HeroFinder();
                if (HeroTransform) return HeroTransform;
            }
            var go = GameObject.Find("human_adventurer_v2");
            if (go) HeroTransform = go.transform;
            return HeroTransform;
        }

        public static event Action<float, float> OnCameraPunchZoomShake;
        public static event Action<Vector3, float> OnCameraPunch;
        public static Func<Vector3, Vector3> ImpulseOffsetProvider;

        public static Vector3 SampleImpulseOffset(Vector3 pos)
            => ImpulseOffsetProvider != null ? ImpulseOffsetProvider(pos) : Vector3.zero;

        public static void RequestCameraPunch(float zoomIn, float shakeAmt)
        {
            OnCameraPunchZoomShake?.Invoke(zoomIn, shakeAmt);
        }

        public static void RequestCameraPunch(Vector3 dir, float amt)
        {
            OnCameraPunch?.Invoke(dir, amt);
        }

        public static event Action OnGroundTilesUpdated;
        public static void NotifyGroundTilesUpdated() => OnGroundTilesUpdated?.Invoke();

        public static event Action<bool> OnDuskChanged;
        public static void NotifyDuskChanged(bool dusk) => OnDuskChanged?.Invoke(dusk);

        public static event Action<bool, bool, bool, bool> OnAmbienceTogglesChanged;
        public static void NotifyAmbienceToggles(bool fireflies, bool dust, bool mist, bool embers)
            => OnAmbienceTogglesChanged?.Invoke(fireflies, dust, mist, embers);

        // Shared 1:1 pet progression formulas (authoritative source for GameState & EchoGrowth)
        public static int MaxHp(int level) => 40 + 8 * Mathf.Clamp(level, 1, 10);
        public static int ExpToNext(int level) => level >= 10 ? int.MaxValue : 20 + 10 * (Mathf.Clamp(level, 1, 10) - 1);
        public static int Atk(int level) => 6 + 2 * Mathf.Clamp(level, 1, 10);

        public static void ResetSessionState()
        {
            inBattle = false;
            inDialogue = false;
            menuOpen = false;
            insideInterior = false;
            roomActive = false;
            BattleStageDim = 0f;
            HeroTransform = null;
        }

        public static void SafeDestroy(UnityEngine.Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public static GameObject CreateTransientGameObject(string name, HideFlags editModeFlags = HideFlags.HideAndDontSave | HideFlags.NotEditable)
        {
            if (!Application.isPlaying)
            {
#if UNITY_EDITOR
                return UnityEditor.EditorUtility.CreateGameObjectWithHideFlags(name, editModeFlags);
#else
                var go = new GameObject(name);
                go.hideFlags = editModeFlags;
                return go;
#endif
            }
            return new GameObject(name);
        }
    }
}
