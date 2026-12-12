using System;
using System.Collections.Generic;
using System.IO;
using LDtkUnity;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Loads LDtk's Props layer as simple 3D placeholders near the active camera.</summary>
    public static class EchoLdtkLayout
    {
        const string ParentName = "EchoLdtkLayout";
        const string FileName = "echo_village.ldtk";
        const float SpawnRadius = 60f;

        static readonly Dictionary<string, Material> Materials = new();

        public static void Install()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-noldtk") >= 0) return;
            if (GameObject.Find(ParentName)) return;

            string path = Path.Combine(Application.streamingAssetsPath, FileName);
            if (!File.Exists(path))
            {
                Debug.LogWarning($"[LDtk] Layout file not found: {path}");
                return;
            }

            LdtkJson project;
            try
            {
                project = LdtkJson.FromJson(File.ReadAllBytes(path));
            }
            catch (Exception exception)
            {
                Debug.LogError($"[LDtk] Could not parse {FileName}: {exception.Message}");
                return;
            }

            if (project == null || project.Levels == null)
            {
                Debug.LogError($"[LDtk] {FileName} contains no levels.");
                return;
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!lit)
            {
                Debug.LogError("[LDtk] Universal Render Pipeline/Lit shader was not found.");
                return;
            }

            Camera camera = Camera.main;
            Vector2 focus = camera
                ? new Vector2(camera.transform.position.x, camera.transform.position.z)
                : Vector2.zero;
            Transform parent = new GameObject(ParentName).transform;
            int spawned = 0;
            int rockOrdinal = 0;

            foreach (Level level in project.Levels)
            {
                if (level == null || level.LayerInstances == null) continue;

                foreach (LayerInstance layer in level.LayerInstances)
                {
                    if (layer == null || layer.Identifier != "Props" || layer.Type != "Entities" || layer.EntityInstances == null)
                        continue;

                    float pixelsPerMeter = layer.GridSize > 0 ? layer.GridSize : 16f;
                    float mapCenterX = level.PxWid / (2f * pixelsPerMeter);
                    float mapCenterY = level.PxHei / (2f * pixelsPerMeter);

                    foreach (EntityInstance entity in layer.EntityInstances)
                    {
                        if (entity == null || string.IsNullOrEmpty(entity.Identifier)) continue;
                        int entityRockOrdinal = entity.Identifier == "Rock" ? rockOrdinal++ : -1;

                        int pixelX = entity.Px != null && entity.Px.Length > 0
                            ? entity.Px[0]
                            : (entity.Grid != null && entity.Grid.Length > 0 ? entity.Grid[0] * layer.GridSize + layer.GridSize / 2 : 0);
                        int pixelY = entity.Px != null && entity.Px.Length > 1
                            ? entity.Px[1]
                            : (entity.Grid != null && entity.Grid.Length > 1 ? entity.Grid[1] * layer.GridSize + layer.GridSize / 2 : 0);

                        uint positionHash = PositionHash(pixelX, pixelY);

                        float x = ((pixelX + layer.PxTotalOffsetX) / pixelsPerMeter - mapCenterX) * EchoTerraceScene.MapScale;
                        float z = (mapCenterY - (pixelY + layer.PxTotalOffsetY) / pixelsPerMeter) * EchoTerraceScene.MapScale;
                        if (EchoTerraceScene.ShouldClearGrass(x, z)) continue;
                        Vector2 flatPosition = new(x, z);
                        if ((flatPosition - focus).sqrMagnitude > (SpawnRadius * EchoTerraceScene.MapScale) * (SpawnRadius * EchoTerraceScene.MapScale)) continue;

                        Color entityColor = EntityColor(entity.SmartColor, entity.Identifier);
                        float groundY = EchoTerrain.Height(x, z);
                        if (Physics.CheckSphere(new Vector3(x, groundY + 0.65f, z), 0.7f, ~(1 << EchoTerrain.WalkLayer), QueryTriggerInteraction.Ignore)) continue;
                        GameObject prop = new(entity.Identifier);
                        prop.transform.SetParent(parent, false);
                        prop.transform.position = new Vector3(x, groundY, z);

                        string resourcePath = ResourcePathFor(entity.Identifier, entityRockOrdinal, positionHash);
                        if (resourcePath != null)
                        {
                            prop.transform.rotation = Quaternion.Euler(0f,
                                entity.Identifier == "Tree" ? RotationFromPosition(positionHash) : RotationFromIid(entity.Iid),
                                0f);
                            GameObject prefab = Resources.Load<GameObject>(resourcePath);
                            if (prefab)
                            {
                                GameObject instance = UnityEngine.Object.Instantiate(prefab, prop.transform, false);
                                instance.name = entity.Identifier + "Model";
                                instance.transform.localPosition = Vector3.zero;
                                instance.transform.localRotation = Quaternion.identity;
                                instance.transform.localScale = Vector3.one;
                                ConfigureModel(instance, prop.layer);
                                AlignModelToGround(instance.transform, groundY);
                            }
                            else
                            {
                                BuildPlaceholder(prop.transform, entity.Identifier, entityColor, lit);
                            }
                        }
                        else
                        {
                            BuildPlaceholder(prop.transform, entity.Identifier, entityColor, lit);
                        }

                        spawned++;
                    }
                }
            }

            if (spawned == 0)
            {
                UnityEngine.Object.Destroy(parent.gameObject);
                Debug.LogWarning("[LDtk] No Props entities were within the camera spawn radius.");
                return;
            }

            Debug.Log($"[LDtk] Spawned {spawned} Props from {FileName}.");
        }

        static Color EntityColor(string htmlColor, string identifier)
        {
            if (!string.IsNullOrEmpty(htmlColor) && ColorUtility.TryParseHtmlString(htmlColor, out Color parsed))
                return parsed;

            return identifier switch
            {
                "Tree" => new Color(0.31f, 0.61f, 0.35f),
                "Lamp" => new Color(0.95f, 0.79f, 0.43f),
                "Crate" => new Color(0.73f, 0.51f, 0.32f),
                "Wagon" => new Color(0.49f, 0.31f, 0.17f),
                "Fence" => new Color(0.46f, 0.29f, 0.16f),
                "Rock" => new Color(0.48f, 0.50f, 0.47f),
                "Bush" => new Color(0.29f, 0.53f, 0.31f),
                "Mushroom" => new Color(0.76f, 0.29f, 0.20f),
                "Barrel" => new Color(0.61f, 0.36f, 0.27f),
                _ => Color.white,
            };
        }

        static void BuildPlaceholder(Transform parent, string identifier, Color entityColor, Shader lit)
        {
            switch (identifier)
            {
                case "Tree":
                    AddPart(parent, "Trunk", PrimitiveType.Cylinder, new Vector3(0f, 0.82f, 0f),
                        new Vector3(0.34f, 0.82f, 0.34f), MaterialFor(lit, "TreeBark", new Color(0.34f, 0.20f, 0.11f)));
                    AddPart(parent, "Crown", PrimitiveType.Sphere, new Vector3(0f, 1.95f, 0f),
                        new Vector3(1.35f, 1.25f, 1.35f), MaterialFor(lit, "TreeCrown", entityColor));
                    break;

                case "Lamp":
                    AddPart(parent, "Post", PrimitiveType.Cylinder, new Vector3(0f, 1f, 0f),
                        new Vector3(0.13f, 1f, 0.13f), MaterialFor(lit, "LampPost", new Color(0.24f, 0.23f, 0.20f)));
                    AddPart(parent, "Glow", PrimitiveType.Sphere, new Vector3(0f, 2.12f, 0f),
                        Vector3.one * 0.42f, MaterialFor(lit, "LampGlow", entityColor, true));
                    break;

                case "Crate":
                    AddPart(parent, "Crate", PrimitiveType.Cube, new Vector3(0f, 0.45f, 0f),
                        new Vector3(0.9f, 0.9f, 0.9f), MaterialFor(lit, "Crate", entityColor));
                    break;

                case "Wagon":
                    Material wagonWood = MaterialFor(lit, "Wagon", entityColor);
                    Material wagonWheel = MaterialFor(lit, "WagonWheel", new Color(0.24f, 0.16f, 0.10f));
                    AddPart(parent, "WagonBed", PrimitiveType.Cube, new Vector3(0f, 0.72f, 0f),
                        new Vector3(1.28f, 0.52f, 0.82f), wagonWood);
                    AddPart(parent, "WagonPlatform", PrimitiveType.Cube, new Vector3(0f, 0.48f, 0f),
                        new Vector3(1.42f, 0.14f, 0.94f), wagonWood);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        for (int axle = -1; axle <= 1; axle += 2)
                        {
                            AddPart(parent, $"WagonWheel{side}_{axle}", PrimitiveType.Cylinder,
                                new Vector3(axle * 0.48f, 0.42f, side * 0.52f),
                                new Vector3(0.42f, 0.18f, 0.42f), wagonWheel,
                                new Vector3(0f, 0f, 90f));
                        }
                    }
                    AddPart(parent, "WagonHandleLeft", PrimitiveType.Cube, new Vector3(0.95f, 0.39f, -0.25f),
                        new Vector3(0.72f, 0.10f, 0.10f), wagonWood);
                    AddPart(parent, "WagonHandleRight", PrimitiveType.Cube, new Vector3(0.95f, 0.39f, 0.25f),
                        new Vector3(0.72f, 0.10f, 0.10f), wagonWood);
                    break;

                case "Fence":
                    Material fenceWood = MaterialFor(lit, "Fence", entityColor);
                    AddPart(parent, "FencePostLeft", PrimitiveType.Cube, new Vector3(-0.58f, 0.55f, 0f),
                        new Vector3(0.14f, 1.10f, 0.14f), fenceWood);
                    AddPart(parent, "FencePostRight", PrimitiveType.Cube, new Vector3(0.58f, 0.55f, 0f),
                        new Vector3(0.14f, 1.10f, 0.14f), fenceWood);
                    AddPart(parent, "FenceRailLower", PrimitiveType.Cube, new Vector3(0f, 0.38f, 0f),
                        new Vector3(1.24f, 0.14f, 0.12f), fenceWood);
                    AddPart(parent, "FenceRailUpper", PrimitiveType.Cube, new Vector3(0f, 0.82f, 0f),
                        new Vector3(1.24f, 0.14f, 0.12f), fenceWood);
                    break;

                case "Rock":
                    AddPart(parent, "RockMain", PrimitiveType.Sphere, new Vector3(0f, 0.43f, 0f),
                        new Vector3(0.96f, 0.86f, 0.88f), MaterialFor(lit, "Rock", entityColor));
                    AddPart(parent, "RockSmall", PrimitiveType.Sphere, new Vector3(0.39f, 0.18f, 0.20f),
                        new Vector3(0.42f, 0.36f, 0.40f), MaterialFor(lit, "RockSmall", entityColor * 0.88f));
                    break;

                case "Bush":
                    Material bush = MaterialFor(lit, "Bush", entityColor);
                    AddPart(parent, "BushMain", PrimitiveType.Sphere, new Vector3(0f, 0.43f, 0f),
                        new Vector3(1.18f, 0.86f, 1.04f), bush);
                    AddPart(parent, "BushLeft", PrimitiveType.Sphere, new Vector3(-0.34f, 0.28f, 0.08f),
                        new Vector3(0.64f, 0.56f, 0.68f), bush);
                    AddPart(parent, "BushRight", PrimitiveType.Sphere, new Vector3(0.36f, 0.28f, -0.06f),
                        new Vector3(0.66f, 0.56f, 0.70f), bush);
                    break;

                case "Mushroom":
                    AddPart(parent, "MushroomStem", PrimitiveType.Cylinder, new Vector3(0f, 0.24f, 0f),
                        new Vector3(0.20f, 0.24f, 0.20f), MaterialFor(lit, "MushroomStem", new Color(0.86f, 0.79f, 0.62f)));
                    AddPart(parent, "MushroomCap", PrimitiveType.Sphere, new Vector3(0f, 0.52f, 0f),
                        new Vector3(0.64f, 0.34f, 0.64f), MaterialFor(lit, "MushroomCap", entityColor));
                    break;

                case "Barrel":
                    AddPart(parent, "Barrel", PrimitiveType.Cylinder, new Vector3(0f, 0.48f, 0f),
                        new Vector3(0.72f, 0.48f, 0.72f), MaterialFor(lit, "Barrel", entityColor));
                    break;
            }
        }

        // Barrel and Lamp use the project's low-poly props; the remaining missing assets keep a safe geometric fallback.
        static string ResourcePathFor(string identifier, int rockOrdinal, uint positionHash)
        {
            return identifier switch
            {
                "Tree" => (positionHash & 1u) == 0u
                    ? "Quaternius/Nature/CommonTree_1"
                    : "Quaternius/Nature/Pine_1",
                "Crate" => "Quaternius/Village/Prop_Crate",
                "Wagon" => "Quaternius/Village/Prop_Wagon",
                "Fence" => "Quaternius/Village/Prop_WoodenFence_Single",
                "Rock" => $"Quaternius/Nature/Rock_Medium_{rockOrdinal % 3 + 1}",
                "Bush" => "Quaternius/Nature/Bush_Common",
                "Mushroom" => "Quaternius/Nature/Mushroom_Common",
                "Barrel" => "PixelPipeProps/Barrel",
                "Lamp" => "PixelPipeProps/Lamp",
                _ => null,
            };
        }

        static float RotationFromIid(string iid)
        {
            return StableHash(iid) % 36000u / 100f;
        }

        static float RotationFromPosition(uint positionHash)
        {
            return positionHash % 36000u / 100f;
        }

        /// <summary>Stable per-placement hash from the entity's LDtk pixel position.</summary>
        static uint PositionHash(int pixelX, int pixelY)
        {
            unchecked
            {
                uint hash = (uint)pixelX * 73856093u ^ (uint)pixelY * 19349663u;
                hash ^= hash >> 13;
                hash *= 2654435761u;
                hash ^= hash >> 16;
                return hash;
            }
        }

        static uint StableHash(string value)
        {
            unchecked
            {
                uint hash = 2166136261u;
                if (value == null) return hash;

                for (int i = 0; i < value.Length; i++)
                {
                    hash ^= value[i];
                    hash *= 16777619u;
                }

                return hash;
            }
        }

        static void ConfigureModel(GameObject instance, int layer)
        {
            Transform[] transforms = instance.GetComponentsInChildren<Transform>(true);
            foreach (Transform child in transforms)
                child.gameObject.layer = layer;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in renderers)
            {
                if (renderer) renderer.receiveShadows = true;
            }
        }

        static void AlignModelToGround(Transform model, float groundY)
        {
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            float lowestY = float.PositiveInfinity;
            foreach (Renderer renderer in renderers)
            {
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                float bottom = renderer.bounds.min.y;
                if (!float.IsNaN(bottom) && !float.IsInfinity(bottom) && bottom < lowestY)
                    lowestY = bottom;
            }

            if (!float.IsInfinity(lowestY))
                model.position += Vector3.up * (groundY - lowestY);
        }

        static void AddPart(Transform parent, string name, PrimitiveType primitive, Vector3 localPosition,
            Vector3 localScale, Material material, Vector3? localEulerAngles = null)
        {
            GameObject part = GameObject.CreatePrimitive(primitive);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = localScale;
            if (localEulerAngles.HasValue)
                part.transform.localEulerAngles = localEulerAngles.Value;
            part.layer = parent.gameObject.layer;

            Renderer renderer = part.GetComponent<Renderer>();
            if (renderer) renderer.sharedMaterial = material;
            Collider collider = part.GetComponent<Collider>();
            if (collider) UnityEngine.Object.Destroy(collider);
        }

        static Material MaterialFor(Shader shader, string key, Color color, bool emission = false)
        {
            string cacheKey = $"{key}_{ColorUtility.ToHtmlStringRGBA(color)}_{emission}";
            if (Materials.TryGetValue(cacheKey, out Material material)) return material;

            material = new Material(shader) { name = $"Echo LDtk {key}" };
            material.SetColor("_BaseColor", color);
            if (emission)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 2.5f);
            }

            Materials.Add(cacheKey, material);
            return material;
        }
    }
}
