using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Single deterministic runtime bootstrap orchestrating all Echo.Core, Echo.Feedback, Echo.Rendering,
    /// and Echo.Gameplay subsystems across both direct Valley Play Mode and Boot.unity additive zone loading.</summary>
    public static class EchoSubsystemBootstrap
    {
        static readonly HashSet<int> bootedScenes = new HashSet<int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BeforeSceneLoad()
        {
            awaitingFirstZone = false;
            bootedScenes.Clear();
            EchoWorldState.ResetSessionState();

            // Bind zero-drift cross-layer delegates so Core, Feedback & Rendering never reference Gameplay types.
            EchoWorldState.BattleCheck = () => EchoBattle.Active;
            EchoWorldState.DialogueCheck = () => EchoHud.InDialogue;
            EchoWorldState.MenuCheck = () => EchoHud.MenuOpen;
            EchoWorldState.InteriorCheck = () => EchoInterior.Inside;
            EchoWorldState.RoomCheck = () => EchoCamera.RoomActive;
            EchoWorldState.UiBlockedCheck = () => EchoHud.AnyUiBlockingWorldCast;
            EchoWorldState.ImpulseOffsetProvider = EchoImpulse.Offset;
            EchoWorldState.HeroFinder = () =>
            {
                var p = Object.FindFirstObjectByType<EchoPlayer>();
                return p ? p.transform : null;
            };

            EchoDisplay.Init();
            EchoLightFlash.HookSceneReset();
            EchoAmbience.Bootstrap();

            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        static bool awaitingFirstZone;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AfterSceneLoad()
        {
            string activeName = SceneManager.GetActiveScene().name;
            bool isIsolatedLab = activeName == "FxLab" || activeName == "CineLab";
            if (activeName == "Boot") { awaitingFirstZone = true; return; }
            bool isGridRoom = EchoGridRoomManifest.IsActiveGridRoomOwningLighting()
                           || activeName.StartsWith("Room", System.StringComparison.OrdinalIgnoreCase);

            // 1. Global / persistent services (skip legacy Valley lighting/style overrides when a GridRoom owns scene lighting)
            EchoSfx.Warm();
            EchoFeel.Warm();
            if (!isGridRoom)
            {
                EchoLook.Boot();
                EchoTimeOfDay.EnsureRuntimeInstance();
                EchoDof.Boot();
                EchoLookTune.Boot();
            }
            EchoCanopyCutout.InstallOnMainCamera();

            if (!isIsolatedLab)
            {
                if (!isGridRoom)
                {
                    EchoStyleUnify.Boot();
                    EchoPolyHaven.Install();
                    EchoLanternLights.Boot();
                    EchoLanterns.Install();
                    EchoMotes.Boot();
                }
                EchoWaterSim.Boot();
                EchoBattle.Boot();
                EchoCapture.Bootstrap();
                EchoTitle.Boot();
            }

            // 2. Boot any already-loaded gameplay zone scenes (handles direct Play from Room01)
            for (int i = 0; i < SceneManager.sceneCount; i++)
                BootSceneSubsystems(SceneManager.GetSceneAt(i));
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            BootSceneSubsystems(scene);
            if (awaitingFirstZone && scene.name == EchoBoot.FirstZone)
            {
                awaitingFirstZone = false;
                if (EchoDayNightController.Instance) EchoDayNightController.Instance.ApplyNow();
                AfterSceneLoad();
            }
        }

        static void OnSceneUnloaded(Scene scene)
        {
            bootedScenes.Remove(scene.handle);
        }

        public static void BootSceneSubsystems(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (scene.name == "Boot" || scene.name == "FxLab" || scene.name == "CineLab") return;
            if (!bootedScenes.Add(scene.handle)) return;

            if (SceneManager.GetActiveScene().name == "Boot")
                SceneManager.SetActiveScene(scene);

            // Box-Garden GridRooms own static terrain, lighting & Volume: only boot room-native runtime systems.
            if (EchoGridRoomManifest.IsGridRoomScene(scene) || scene.name.StartsWith("Room", System.StringComparison.OrdinalIgnoreCase))
            {
                EchoHd2dTrees.Boot();
                EchoContactShadow.Boot();
                EchoNearFade.Install();
                EchoAmbientBed.Boot();
                EchoCast.Boot();
                EchoFreeMagic.Bootstrap();
                EchoAttach.Boot();
                EchoLightGlow.EnsureOnAllLocalLightsInScene();
                return;
            }

            EchoTerrain.RefreshActiveTerrain();

            // Phase A — World & Terrain Architecture (instant 0ms skip when EchoValleySceneManifest.isBakedGrandValley == true)
            EchoTerraceScene.Boot();
            EchoRelief.Boot();
            EchoGroundTiles.Boot();
            EchoPaintedGround.Boot();
            EchoGroundProps.Install();
            EchoEasternQuarter.Boot();
            EchoRiverFlow.Boot();
            EchoFountainWater.Boot();
            EchoFluid.Boot();
            EchoTownKit.Boot();
            EchoTownStage.Boot();
            EchoTownMaterials.Boot();
            EchoWaterfalls.Boot();
            EchoBanners.Boot();
            EchoGiants.Boot();
            EchoLandmark.Boot();
            EchoWoodland.Boot();
            EchoGuide.Boot();
            EchoLdtkLayout.Install();
            EchoHd2dArea.Install();
            EchoHd2dTrees.Boot();
            EchoEdgeDressing.Boot();
            EchoTerrainDressing.Boot();
            EchoWaterLife.Boot();

            // Phase B — Atmosphere, Lighting & Surface Polish
            EchoSky.Boot();
            EchoBounce.Boot();
            EchoCloudShadows.Boot();
            EchoShafts.Install();
            EchoLightPool.EnsureRuntimePool();
            EchoContactShadow.Boot();
            EchoNearFade.Install();
            EchoPixelTextures.Install();
            EchoAmbientBed.Boot();

            // Phase C — Gameplay, Characters, Combat & Interaction
            EchoHouseGate.Boot();
            EchoInterior.Boot();
            EchoQuestGiver.Boot();
            EchoShopkeeper.Boot();
            EchoForestEdge.Install();
            EchoRuins.Install();
            EchoMobSpawner.Boot();
            EchoCast.Boot();
            EchoFreeMagic.Bootstrap();
            EchoAttach.Boot();
        }
    }
}
