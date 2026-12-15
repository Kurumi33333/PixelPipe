using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    [Serializable]
    public sealed class GridRoomLandscape
    {
        // Each point stores world X, Z and positive half-width in metres.
        public Vector3[] trail;
        public Vector3[] branch;
        public int junction;
        // Signed arc from junction, X radius, Z radius and strength.
        public Vector4[] openings;
        public Vector3[] clearings;
        public Rect apron;
        public Rect plantingBounds;
        public int candidates;

        internal bool IsClearing(float x, float z)
        {
            var point = new Vector2(x, z);
            if (apron.Contains(point)) return true;
            if (clearings != null)
                foreach (var area in clearings)
                    if (Vector2.Distance(point, new Vector2(area.x, area.y)) < area.z) return true;
            return false;
        }

        internal static GridRoomLandscape Home()
        {
            var fork = new Vector3(-1.55f, 10.65f, 1.72f);
            return new GridRoomLandscape
            {
                trail = new[]
                {
                    new Vector3(-10.2f, -2f, 1.25f),
                    new Vector3(-10f,  .8f, 1.32f),
                    new Vector3(-7.4f, 2.7f, 1.45f),
                    new Vector3(-2.4f, 4.1f, 1.63f),
                    new Vector3(-.6f,  6.3f, 1.55f),
                    new Vector3(-1.35f, 8.8f, 1.40f),
                    fork,
                    new Vector3(1.4f, 12.45f, 1.32f),
                    new Vector3(4.1f, 12.35f, 1.14f),
                    new Vector3(7.6f, 10.08f, 1.21f),
                    new Vector3(10.4f, 10.35f, 1.32f),
                    new Vector3(12f, 12.6f, 1.52f),
                    new Vector3(12f, 15.2f, 1.45f),
                    new Vector3(10.1f, 18.1f, 1.31f),
                    new Vector3(6.2f, 19.8f, 1.20f),
                    new Vector3(1.2f, 21.5f, 1.18f),
                    new Vector3(-1.6f, 25.6f, 1.10f),
                    new Vector3(-2f, 32f, 1.18f),
                    new Vector3(-2f, 38f, 1.18f)
                },
                junction = 6,
                branch = new[]
                {
                    new Vector3(-12.5f, 10.6f, 1.14f),
                    new Vector3(-9f, 10.2f, 1.10f),
                    new Vector3(-6.5f, 9.25f, 1.02f),
                    new Vector3(-4.1f, 8.68f, .95f),
                    new Vector3(fork.x, fork.y, 1.05f)
                },
                openings = new Vector4[]
                {
                    new(-5.2f, 2.25f, 1.20f, .88f), new(.55f, 2.65f, 1.55f, 1.12f),
                    new(10.2f, 1.96f, 1.21f, .92f), new(17.3f, 2.05f, 2.55f, 1.2f),
                    new(24.6f, 2.62f, 1.45f, .95f), new(32f, 2.1f, 1.42f, 1.02f)
                },
                clearings = new Vector3[] { new(-4.2f, 10.6f, 1.85f), new(-1f, 11.4f, 1.25f) },
                apron = Rect.MinMaxRect(-26, 9, -8.2f, 17.5f),
                plantingBounds = Rect.MinMaxRect(-16, 2.2f, 17.5f, 35.2f),
                candidates = 1350
            };
        }
    }

    public partial class GridRoomPlan
    {
        public GridRoomLandscape landscape;
        internal bool IsHome => roomId == EchoBoot.FirstZone;
        [NonSerialized] GridRoomLandscape defaults;
        // JsonUtility materializes a missing nested object as an empty instance.
        internal GridRoomLandscape Layout => IsHome && !(landscape?.trail?.Length > 0)
            ? defaults ??= GridRoomLandscape.Home()
            : landscape ??= new GridRoomLandscape();

        [NonSerialized] GridRoomMeshBuilder.Routes routes;
        internal GridRoomMeshBuilder.Routes Roads => routes ??= new GridRoomMeshBuilder.Routes(Layout);
        internal void RefreshRoutes()
        {
            BakedPath("plan.json");
            structures ??= new List<GridRoomStructureSpec>();
            props ??= new List<GridRoomPropSpec>();
            if (width < 1 || depth < 1 || levelRows?.Count != depth || surfaceRows?.Count != depth ||
                levelRows.Exists(row => row?.Length != width) || surfaceRows.Exists(row => row?.Length != width))
                throw new ArgumentException("Grid rows must match the declared room dimensions.");
            if (Layout.openings != null && Array.Exists(Layout.openings, g => g.y <= 0 || g.z <= 0 || g.w < 0))
                throw new ArgumentException("Canopy openings require positive radii and nonnegative strength.");
            routes = new GridRoomMeshBuilder.Routes(Layout);
        }

        internal string BakedPath(string suffix)
        {
            if (string.IsNullOrWhiteSpace(roomId) || !System.Text.RegularExpressions.Regex.IsMatch(
                roomId, @"^[A-Za-z0-9][A-Za-z0-9_-]*$"))
                throw new ArgumentException("Invalid GridRoom id: " + roomId);
            return $"Assets/Valley/Pcg/Rooms/Grid_{roomId}.{suffix}";
        }

        internal string Output(string homePath) => IsHome ? homePath :
            BakedPath(System.IO.Path.GetFileName(homePath).Replace("Room01_", ""));
        internal string FieldPath(string suffix) => IsHome
            ? System.IO.Path.ChangeExtension(Room01PlanPath, suffix) : BakedPath(suffix);
    }
}
