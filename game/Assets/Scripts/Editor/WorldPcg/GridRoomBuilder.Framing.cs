using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class GridRoomBuilder
    {
        // Author the depth layers once. Only lateral placement is solved, so the
        // foreground remains in front of the stage at every point on the route.
        static readonly (string species, float x, float z, float scale)[] FrameSeeds =
        {
            ("pine", -14.8f, 3.8f, .98f), ("cedar", -12f, 2.2f, .92f), ("pine", -17.6f, 5.4f, 1.02f),
            ("pine", 13.4f, 2.4f, .94f), ("cedar", 16.2f, 3.8f, 1.02f), ("pine", 19.2f, 5.8f, 1.06f)
        };

        // Short foreground vegetation sits below the walking sightline. Keep it
        // separate from the tall canopy anchors that drive the lighting field.
        static readonly (string species, float x, float z, float scale)[] NearSeeds =
        {
            ("cedar", 4.5f, .35f, -.53f), ("pine", 6.25f, .7f, .46f),
            ("shrub", -6.75f, 5.92f, .76f), ("shrub", 4.05f, 5.3f, -.86f),
            ("shrub", -8.55f, 6.1f, -.9f), ("shrub", 5.85f, 4.45f, 1.15f)
        };

        static void PlaceNearFrame(GridRoomPlan plan, Transform parent, Transform geometry)
        {
            for (int i = 0; i < NearSeeds.Length; i++)
            {
                var (species, x, z, scale) = NearSeeds[i];
                GridRoomMeshBuilder.TrySampleRoom01RoadSpline(new Vector2(x, z), out float offset, out _, out float width);
                if (Mathf.Abs(offset) < width + .5f)
                    throw new InvalidOperationException($"Foreground {species} at ({x}, {z}) enters the path.");
                string name = $"RoomTree_{species}_Near_{i}";
                var anchor = parent.Find(name);
                if (!anchor)
                {
                    anchor = new GameObject(name).transform;
                    anchor.SetParent(parent, false);
                }
                anchor.position = new Vector3(x, SampleRoomGroundY(plan, geometry, x, z), z);
                anchor.localScale = new Vector3(scale, Mathf.Abs(scale), Mathf.Abs(scale));
            }
        }

        static Transform[] FrameTrees(Transform root) => root.Find("03_ForegroundFrame")
            .Cast<Transform>().Where(t => t.name.StartsWith("RoomTree_", StringComparison.Ordinal) &&
                t.name.Contains("_FgBokeh_")).OrderBy(t => int.Parse(t.name.Substring(t.name.LastIndexOf('_') + 1))).ToArray();

        // Projection is in camera space. At the tree's depth, compare its billboard
        // bounds with the ray to the subject, including the projected subject width.
        readonly struct Sightline
        {
            readonly Vector3 eye, subject;
            readonly Quaternion inverse;
            readonly float radius;

            public Sightline(EchoCamera follow, Vector3 feet, float width, float height)
            {
                eye = follow.ClampCameraPositionToRoom(feet + follow.offset, 16f / 9f);
                inverse = Quaternion.Inverse(follow.transform.rotation);
                subject = inverse * (feet + Vector3.up * height - eye);
                radius = width;
            }

            public bool Blocked(Vector3 tree, float halfWidth, float height)
            {
                Vector3 basePoint = inverse * (tree - eye);
                if (basePoint.z <= 0 || basePoint.z >= subject.z) return false;
                float ratio = basePoint.z / subject.z;
                float y = subject.y * ratio - basePoint.y;
                return y >= -.25f && y <= height &&
                    Mathf.Abs(subject.x * ratio - basePoint.x) < halfWidth + radius * ratio;
            }
        }

        static string FitForeground(GridRoomPlan plan, Transform root, EchoCamera follow)
        {
            var geo = root.Find("00_GridGeometry");
            var trees = FrameTrees(root);
            if (trees.Length != FrameSeeds.Length || !geo || !follow)
                throw new InvalidOperationException("Incomplete GridRoom camera, geometry or foreground anchors.");
            var views = new List<Sightline>();
            void Protect(float gx, float gz, float radius, float height)
            {
                Vector3 pos = plan.GridToWorld(gx, gz);
                pos.y = SampleRoomGroundY(plan, geo, pos.x, pos.z);
                views.Add(new Sightline(follow, pos, radius, height));
            }

            for (int z = 0; z < plan.depth; ++z)
            for (int x = 0; x < plan.width; ++x)
            {
                char surface = plan.GetSurface(x, z);
                if (surface is not ('D' or 'S' or 'C' or 'B')) continue;
                Protect(x, z, surface == 'S' ? 1.35f : 1f, .9f);
            }
            foreach (var building in plan.structures)
            {
                if (!building.addDoorLight && building.role != "hero_home" && building.role != "gate") continue;
                // Protect the door and central portion of the facade, leaving its
                // outer edges available for framing.
                Protect(building.gx + (building.gridW - 1) * .5f, building.gz - .65f,
                    building.gridW * GridRoomPlan.CellSize * .39f, 1.55f);
            }
            foreach (var portal in plan.portals)
                Protect(portal.gx + (portal.widthCells - 1) * .5f, portal.gz, portal.widthCells * GridRoomPlan.CellSize * .5f, .9f);

            var solved = new Vector3[trees.Length];
            int blocked = 0, moved = 0;
            foreach (int side in new[] { -1, 1 })
            {
                float previous = 0;
                foreach (int i in Enumerable.Range(0, trees.Length).Where(i => FrameSeeds[i].x * side > 0)
                             .OrderBy(i => Mathf.Abs(FrameSeeds[i].x)))
                {
                    var seed = FrameSeeds[i];
                    if (!trees[i].name.StartsWith("RoomTree_" + seed.species + "_", StringComparison.Ordinal))
                        throw new InvalidOperationException("Foreground anchor mismatch: " + trees[i].name);
                    // Conservative envelopes of the swaying pine and cedar sprites.
                    float width = (seed.species == "cedar" ? 2.55f : 1.95f) * seed.scale;
                    float height = 8.6f * seed.scale;
                    float limit = plan.width * GridRoomPlan.CellSize * .5f - width;
                    bool placed = false;
                    for (int j = 0; ; j++)
                    {
                        float x = Mathf.Abs(seed.x) + j * .25f;
                        if (x > limit) break;
                        var candidate = new Vector3(x * side, SampleRoomGroundY(plan, geo, x * side, seed.z), seed.z);
                        int hits = views.Count(v => v.Blocked(candidate, width, height));
                        if (j == 0) blocked += hits;
                        if (hits != 0 || x - previous < 2.1f) continue;
                        solved[i] = candidate;
                        previous = x;
                        if (j > 0) moved++;
                        placed = true;
                        break;
                    }
                    if (!placed) throw new InvalidOperationException("No clear foreground slot for " + trees[i].name);
                }
            }
            if (plan.roomId == "Room01_HomeHomestead")
                PlaceNearFrame(plan, root.Find("03_ForegroundFrame"), geo);
            for (int i = 0; i < trees.Length; ++i) trees[i].position = solved[i];
            return $"views={views.Count}, overlaps={blocked}->0, moved={moved}/{trees.Length}";
        }

        [MenuItem("Echo/Lighting/GridRoom/Refit Room 01 Foreground")]
        public static void RefitRoom01Foreground()
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != Room01ScenePath)
                throw new InvalidOperationException("Open Room01 in Edit Mode before fitting.");
            var plan = GridRoomPlan.LoadOrCreateRoom01();
            var root = scene.GetRootGameObjects().Single(o => o.name == $"[GridRoom_{plan.roomId}]");
            var follow = root.GetComponentInChildren<EchoCamera>();
            var host = root.GetComponentInChildren<EchoHd2dTrees>();
            var cookie = root.GetComponentInChildren<EchoRoomCloudCookie>();
            Physics.SyncTransforms();
            var report = FitForeground(plan, root.transform, follow);
            BindLightingField(plan, cookie);
            cookie.ForceRender();
            host.RebuildImmediate(isPreview: true);
            host.SyncBillboardNow();
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[GridRoom] " + report);
        }
    }
}