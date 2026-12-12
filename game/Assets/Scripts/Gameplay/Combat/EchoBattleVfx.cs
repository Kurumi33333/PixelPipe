using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>
    /// Bridges <see cref="EchoBattle"/> and <see cref="EchoCastShot"/> to the full 3D HD-2D VFX Preset suite:
    /// 3D elemental projectiles with trails, elemental 3D impacts, standing Boost aura,
    /// motion afterimages, and Shield Break crystal burst.
    /// </summary>
    internal static class EchoBattleVfx
    {
        const int ElemPhys = 0, ElemWater = 1, ElemFire = 2, ElemWind = 3;

        sealed class Runner : MonoBehaviour { }
        static Runner runner;
        static Runner EnsureRunner()
        {
            if (runner) return runner;
            var go = new GameObject("EchoBattleVfxRunner");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            return runner;
        }

        static EchoVfxPreset slashGold, slashFire, castIce, castLightning, boostAura, breakShield;
        static EchoVfxPreset projFire, projWater, projWind;
        static EchoVfxPreset impactFire, impactWater, impactWind;
        static EchoVfxPreset chargeFire, chargeWater, chargeWind, chargeHeal;
        static EchoVfxPreset healGrace, foePoison, foeCurse, foeClaw;
        static bool loaded;

        // Standing boost aura state
        static Transform boostActor;
        static EchoVfxRig boostRig;
        static GameObject boostExtraRoot;
        static EchoFxLight boostLight;
        static int boostActiveLevel;

        static readonly Dictionary<Color32, Material> afterimageMats = new();

        static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            slashGold = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Slash_Gold");
            slashFire = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Slash_Fire");
            castIce = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Cast_Ice");
            castLightning = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Cast_Lightning");
            boostAura = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Boost_Aura");
            breakShield = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Break_Shield");

            projFire = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Proj_Fire");
            projWater = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Proj_Water");
            projWind = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Proj_Wind");

            impactFire = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Impact_Fire");
            impactWater = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Impact_Water");
            impactWind = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Impact_Wind");

            chargeFire = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Charge_Fire");
            chargeWater = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Charge_Water");
            chargeWind = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Charge_Wind");
            chargeHeal = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Charge_Heal");

            healGrace = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Heal_Grace");
            foePoison = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Foe_Poison");
            foeCurse = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Foe_Curse");
            foeClaw = Resources.Load<EchoVfxPreset>("Vfx/Presets/Preset_Foe_Claw");
        }

        public static void PrewarmAll()
        {
            EnsureLoaded();
            PrewarmPreset(slashGold, 3);
            PrewarmPreset(slashFire, 2);
            PrewarmPreset(castIce, 3);
            PrewarmPreset(castLightning, 4);
            PrewarmPreset(boostAura, 4);
            PrewarmPreset(breakShield, 2);
            PrewarmPreset(projFire, 3);
            PrewarmPreset(projWater, 3);
            PrewarmPreset(projWind, 3);
            PrewarmPreset(impactFire, 2);
            PrewarmPreset(impactWater, 2);
            PrewarmPreset(impactWind, 2);
            PrewarmPreset(chargeFire, 2);
            PrewarmPreset(chargeWater, 2);
            PrewarmPreset(chargeWind, 2);
            PrewarmPreset(chargeHeal, 2);
            PrewarmPreset(healGrace, 2);
            PrewarmPreset(foePoison, 2);

            EchoPixelFx.Preload("crit-hit");
            EchoPixelFx.Preload("hit-spark");
            EchoPixelFx.Preload("heal");
            EchoPixelFx.Preload("poison-mist");
            EchoPixelFx.Preload("curse");
            EchoPixelFx.Preload("claw-swipe");
        }

        static void PrewarmPreset(EchoVfxPreset preset, int count)
        {
            if (preset && preset.prefab) EchoVfxPool.EnsurePrewarmed(preset.prefab, count);
        }

        static void ElementColors(int elem, out Color primary, out Color secondary)
        {
            switch (elem)
            {
                case ElemWater:
                    primary = new Color(0.02f, 1.05f, 1.85f, 1f);
                    secondary = new Color(0.0f, 0.35f, 1.35f, 1f);
                    break;
                case ElemFire:
                    primary = new Color(1.75f, 0.32f, 0.01f, 1f);
                    secondary = new Color(1.25f, 0.05f, 0.0f, 1f);
                    break;
                case ElemWind:
                    primary = new Color(0.08f, 1.45f, 0.38f, 1f);
                    secondary = new Color(0.02f, 0.68f, 0.14f, 1f);
                    break;
                default:
                    primary = new Color(1.35f, 0.78f, 0.02f, 1f);
                    secondary = new Color(1.05f, 0.28f, 0.0f, 1f);
                    break;
            }
        }

        public static Color ElementLightColor(int elem)
        {
            switch (elem)
            {
                case ElemWater: return new Color(0.25f, 0.82f, 1f);
                case ElemFire: return new Color(1f, 0.48f, 0.14f);
                case ElemWind: return new Color(0.45f, 1f, 0.58f);
                default: return new Color(1f, 0.86f, 0.42f);
            }
        }

        public static void PlayBoostStep(Vector3 feetPos, int boostLevel)
        {
            EnsureLoaded();
            var preset = boostAura ? boostAura : castLightning;
            if (!preset || !preset.prefab || boostLevel <= 0) return;
            EchoVfxPool.EnsurePrewarmed(preset.prefab, 3);
            var ov = preset.ToOverrides();
            ov.overrideColors = true;
            ov.primaryColor = new Color(1.95f, 1.45f, 0.25f, 1f);
            ov.secondaryColor = new Color(1.25f, 0.55f, 0.08f, 1f);
            ov.scale = 0.52f + 0.12f * boostLevel;
            ov.speed = 2.0f;
            ov.lightIntensity = 8f + 3f * boostLevel;
            ov.lightDuration = 0.42f;
            EchoVfxPool.Play(preset.prefab, feetPos, Quaternion.identity, ov);
        }

        public static void PlayBoostAura(Vector3 feetPos, int boostLevel)
        {
            EnsureLoaded();
            var preset = boostAura ? boostAura : castLightning;
            if (!preset || !preset.prefab || boostLevel <= 0) return;
            EchoVfxPool.EnsurePrewarmed(preset.prefab, 4);
            var ov = preset.ToOverrides();
            ov.overrideColors = true;
            ov.primaryColor = boostLevel >= 3 ? new Color(2.5f, 1.95f, 0.55f, 1f) : new Color(2.15f, 1.55f, 0.28f, 1f);
            ov.secondaryColor = boostLevel >= 3 ? new Color(1.1f, 1.6f, 2.2f, 1f) : new Color(1.35f, 0.65f, 0.1f, 1f);
            ov.scale = 0.78f + 0.16f * boostLevel;
            ov.speed = 1.45f + 0.25f * boostLevel;
            ov.lightIntensity = 14f + 4f * boostLevel;
            ov.lightDuration = 0.85f;
            EchoVfxPool.Play(preset.prefab, feetPos, Quaternion.identity, ov);
            EchoImpulse.Shake(feetPos, 0.14f * boostLevel);
        }

        /// <summary>Maintains a continuous scaling Boost aura under the active party member while boostLevel > 0.</summary>
        public static void SetStandingBoostAura(Transform actor, int boostLevel)
        {
            EnsureLoaded();
            if (!actor || boostLevel <= 0)
            {
                ClearStandingBoostAura();
                return;
            }
            if (boostActor == actor && boostActiveLevel == boostLevel && boostExtraRoot)
                return;

            ClearStandingBoostAura();
            boostActor = actor;
            boostActiveLevel = boostLevel;

            boostExtraRoot = new GameObject("StandingBoostAura");
            boostExtraRoot.transform.SetParent(actor, false);
            boostExtraRoot.transform.localPosition = new Vector3(0f, 0.05f, 0f);

            Color prim = boostLevel >= 3 ? new Color(2.4f, 1.85f, 0.5f, 1f)
                       : boostLevel == 2 ? new Color(2.0f, 1.42f, 0.25f, 1f)
                       : new Color(1.65f, 1.15f, 0.2f, 1f);
            Color sec = boostLevel >= 3 ? new Color(0.95f, 1.45f, 2.1f, 1f)
                      : new Color(1.35f, 0.58f, 0.1f, 1f);

            var auraPreset = boostAura ? boostAura : castLightning;
            if (auraPreset && auraPreset.prefab)
            {
                EchoVfxPool.EnsurePrewarmed(auraPreset.prefab, 4);
                var ov = auraPreset.ToOverrides();
                ov.overrideColors = true;
                ov.primaryColor = prim;
                ov.secondaryColor = sec;
                ov.scale = 0.45f + 0.08f * boostLevel;
                ov.speed = 1.15f + 0.3f * boostLevel;
                ov.overrideLight = true;
                ov.lightIntensity = 0f;
                boostRig = EchoVfxPool.AcquireAttached(auraPreset.prefab, boostExtraRoot.transform, ov);
                if (boostRig) boostRig.persistentLoop = true;
            }

            boostLight = EchoFxLight.Follow(
                actor,
                boostLevel >= 3 ? new Color(1f, 0.90f, 0.45f) : new Color(1f, 0.72f, 0.25f),
                5f + 3.5f * boostLevel,
                4.5f + 1.2f * boostLevel,
                0.15f,
                0.2f);
            if (boostLight) boostLight.Offset = Vector3.up * 0.75f;

            EnsureRunner().StartCoroutine(PulseStandingBoostAura(boostExtraRoot, boostLevel));
        }

        public static void ClearStandingBoostAura()
        {
            if (boostRig)
            {
                boostRig.persistentLoop = false;
                EchoVfxPool.ReleaseAttached(boostRig);
                boostRig = null;
            }
            if (boostLight)
            {
                boostLight.Release();
                boostLight = null;
            }
            if (boostExtraRoot)
            {
                Object.Destroy(boostExtraRoot);
                boostExtraRoot = null;
            }
            boostActor = null;
            boostActiveLevel = 0;
        }

        static IEnumerator PulseStandingBoostAura(GameObject root, int level)
        {
            float speed = 3.2f + 1.8f * level;
            while (root && boostExtraRoot == root)
            {
                if (boostLight)
                {
                    boostLight.Intensity = (5f + 3.5f * level) * (0.85f + 0.22f * Mathf.Sin(Time.unscaledTime * speed * 1.5f));
                }
                yield return null;
            }
        }

        public static void PlayCastPillar(Vector3 feetPos, int elem, int boostLevel = 0)
        {
            EnsureLoaded();
            var basePreset = elem == ElemWater ? castIce : castLightning;
            if (!basePreset || !basePreset.prefab) return;
            EchoVfxPool.EnsurePrewarmed(basePreset.prefab, 4);
            ElementColors(elem, out var prim, out var sec);
            var ov = basePreset.ToOverrides();
            ov.overrideColors = true;
            ov.primaryColor = prim;
            ov.secondaryColor = sec;
            ov.scale = 0.58f + 0.08f * boostLevel;
            ov.speed = 1.85f;
            ov.lightDuration = 0.55f;
            EchoVfxPool.Play(basePreset.prefab, feetPos, Quaternion.identity, ov);
        }

        /// <summary>Attaches a pooled 3D ethereal particle-convergence + arcane sigil charge wind-up rig to a caster hand anchor.</summary>
        public static EchoVfxRig AttachChargeVisual(Transform parent, int elem, bool isCastElement = true, float scale = 1f)
        {
            EnsureLoaded();
            EchoVfxPreset preset;
            if (isCastElement)
                preset = elem == 1 ? chargeFire : elem == 2 ? chargeWind : elem == 3 ? chargeHeal : chargeWater;
            else
                preset = elem == ElemFire ? chargeFire : elem == ElemWind ? chargeWind : chargeWater;

            if (!preset || !preset.prefab || !parent) return null;

            EchoVfxPool.EnsurePrewarmed(preset.prefab, 2);
            var ov = preset.ToOverrides();
            ov.scale = preset.scale * Mathf.Max(0.3f, scale);
            return EchoVfxPool.AcquireAttached(preset.prefab, parent, ov);
        }

        /// <summary>Attaches a pooled spinning 3D elemental orb + TrailRenderer + GPU orbit sparks to a flying projectile.</summary>
        public static EchoVfxRig AttachProjectileVisual(Transform parent, int elem, bool isCastElement, float scale = 1f)
        {
            EnsureLoaded();
            int battleElem = isCastElement ? (elem == 1 ? ElemFire : elem == 2 ? ElemWind : ElemWater) : elem;
            var preset = battleElem == ElemFire ? projFire : battleElem == ElemWind ? projWind : projWater;
            if (!preset || !preset.prefab || !parent) return null;

            EchoVfxPool.EnsurePrewarmed(preset.prefab, 3);
            var ov = preset.ToOverrides();
            ov.scale = preset.scale * Mathf.Max(0.3f, scale);
            return EchoVfxPool.AcquireAttached(preset.prefab, parent, ov);
        }

        public static void ReleaseProjectileVisual(EchoVfxRig rig)
            => EchoVfxPool.ReleaseAttached(rig);

        public static EchoFxLight AttachProjectileLight(Transform bolt, int elem)
            => EchoFxLight.Follow(bolt, ElementLightColor(elem), 12f, 6f, 0.08f, 0.25f);

        public static void PlayImpact(Vector3 at, Vector3 dir, int elem, bool weak, bool justBroke, int boostLvl)
        {
            EnsureLoaded();
            var rot = dir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(dir.normalized) : Quaternion.identity;
            var groundAt = new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z);

            EchoVfxPreset chosen;
            Vector3 spawnPos;
            switch (elem)
            {
                case ElemFire:
                    chosen = impactFire ? impactFire : slashFire;
                    spawnPos = groundAt;
                    break;
                case ElemWater:
                    chosen = impactWater ? impactWater : slashGold;
                    spawnPos = groundAt;
                    break;
                case ElemWind:
                    chosen = impactWind ? impactWind : slashGold;
                    spawnPos = groundAt;
                    break;
                default:
                    chosen = (boostLvl >= 2 && slashFire) ? slashFire : slashGold;
                    spawnPos = at;
                    break;
            }

            float scaleMul = 0.9f + (weak ? 0.16f : 0f) + 0.10f * Mathf.Clamp(boostLvl, 0, 3);
            if (chosen && chosen.prefab)
            {
                EchoVfxPool.EnsurePrewarmed(chosen.prefab, 4);
                var ov = chosen.ToOverrides();
                ov.scale = chosen.scale * scaleMul;
                ov.hdrIntensity = weak ? chosen.hdrIntensity * 1.12f : chosen.hdrIntensity;
                EchoVfxPool.Play(chosen.prefab, spawnPos, elem == ElemPhys ? rot : Quaternion.identity, ov);
            }

            if (justBroke && breakShield && breakShield.prefab)
            {
                EchoVfxPool.EnsurePrewarmed(breakShield.prefab, 3);
                EchoVfxPool.Play(breakShield.prefab, at, rot, breakShield.ToOverrides());
                EchoImpulse.Shake(at, breakShield.cameraImpulse);
            }
            else
            {
                EchoImpulse.Shake(at, weak ? 0.26f : 0.14f);
            }

            if ((boostLvl >= 2 || justBroke) && chosen && chosen.prefab)
                EnsureRunner().StartCoroutine(DelayedSecondaryBurstRoutine(chosen, spawnPos, elem == ElemPhys ? rot : Quaternion.identity, scaleMul * 0.72f, 0.085f));
        }

        static IEnumerator DelayedSecondaryBurstRoutine(EchoVfxPreset preset, Vector3 basePos, Quaternion rot, float scale, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (!preset || !preset.prefab) yield break;
            var ov = preset.ToOverrides();
            ov.scale = preset.scale * scale;
            ov.speed = preset.speed * 1.28f;
            ov.overrideLight = true;
            ov.lightIntensity = preset.lightIntensity * 0.55f;
            EchoVfxPool.Play(preset.prefab, basePos + new Vector3(0f, 0.14f, 0f), rot, ov);
        }

        static Material GetAfterimageMaterial(Color tint)
        {
            Color32 key = new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(tint.r) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(tint.g) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(tint.b) * 255f),
                255);
            if (afterimageMats.TryGetValue(key, out var mat) && mat) return mat;
            var shader = Shader.Find("Echo/PixelSprite");
            if (!shader) return EchoFx.Glow;
            mat = new Material(shader) { name = "BattleAfterimage_" + key.r + "_" + key.g + "_" + key.b };
            mat.SetFloat("_ZT", 8f);
            mat.SetFloat("_Lit", 0f);
            mat.SetFloat("_Emit", 1.6f);
            mat.SetColor("_Tint", new Color(tint.r, tint.g, tint.b, 0.85f));
            afterimageMats[key] = mat;
            return mat;
        }

        /// <summary>Spawns a stylized translucent motion afterimage of a SpriteRenderer that dissolves over duration.</summary>
        public static void SpawnAfterimage(SpriteRenderer src, Color tint, float duration = 0.14f, float scaleMul = 1f)
        {
            if (!src || !src.sprite) return;
            var go = new GameObject("VfxAfterimage");
            go.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
            go.transform.localScale = src.transform.lossyScale * scaleMul;

            Color startCol = new Color(tint.r, tint.g, tint.b, Mathf.Min(tint.a, 0.38f));
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = src.sprite;
            sr.flipX = src.flipX;
            sr.flipY = src.flipY;
            sr.sharedMaterial = GetAfterimageMaterial(tint);
            sr.sortingLayerID = src.sortingLayerID;
            sr.sortingOrder = src.sortingOrder - 1;
            sr.color = startCol;

            EnsureRunner().StartCoroutine(AfterimageRoutine(go, sr, startCol, Mathf.Max(0.05f, duration), go.transform.localScale));
        }

        static IEnumerator AfterimageRoutine(GameObject go, SpriteRenderer sr, Color startCol, float duration, Vector3 startScale)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (!go || !sr) yield break;
                elapsed += Time.deltaTime;
                float k = Mathf.Clamp01(elapsed / duration);
                var c = startCol;
                c.a = startCol.a * (1f - k) * (1f - k);
                sr.color = c;
                go.transform.localScale = startScale * Mathf.Lerp(1f, 1.04f, k);
                yield return null;
            }
            if (go) Object.Destroy(go);
        }

        public static void PlayHeal(Vector3 feetPos)
        {
            EnsureLoaded();
            if (!healGrace || !healGrace.prefab) return;
            EchoVfxPool.EnsurePrewarmed(healGrace.prefab, 2);
            EchoVfxPool.Play(healGrace.prefab, feetPos, Quaternion.identity, healGrace.ToOverrides());
        }

        public static void PlayFoeAttack(Vector3 at, Vector3 dir, string fxKind, bool playPixel = true)
        {
            EnsureLoaded();
            EchoVfxPreset preset = fxKind == "poison-mist" ? foePoison
                                 : fxKind == "curse" ? foeCurse
                                 : foeClaw;
            if (!preset || !preset.prefab) return;
            EchoVfxPool.EnsurePrewarmed(preset.prefab, 2);
            Vector3 spawnPos = (preset == foePoison || preset == foeCurse)
                ? new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z)
                : at;
            var rot = dir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(dir.normalized) : Quaternion.identity;
            EchoVfxPool.Play(preset.prefab, spawnPos, preset == foeClaw ? rot : Quaternion.identity, preset.ToOverrides());
        }

        public static bool PlayOverworldBurst(Vector3 at, Vector3 dir, int castElement, float power)
        {
            EnsureLoaded();
            EchoVfxPreset preset = castElement == 1 ? impactFire : castElement == 2 ? impactWind : impactWater;
            if (!preset || !preset.prefab) return false;
            EchoVfxPool.EnsurePrewarmed(preset.prefab, 3);
            var ov = preset.ToOverrides();
            float clampedPower = Mathf.Clamp01(power);
            ov.scale = Mathf.Lerp(0.55f, 1.32f, clampedPower);
            ov.overrideLight = false; // EchoCastShot.Burst drives its own blast light
            var groundAt = new Vector3(at.x, EchoTerrain.Height(at.x, at.z), at.z);
            EchoVfxPool.Play(preset.prefab, groundAt, Quaternion.identity, ov);
            if (clampedPower > 0.72f)
                EnsureRunner().StartCoroutine(DelayedSecondaryBurstRoutine(preset, groundAt, Quaternion.identity, 0.68f, 0.09f));
            return true;
        }
    }
}
