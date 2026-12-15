using UnityEngine;
using UnityEditor;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class GridRoomBuilder
    {
        // A low horizontal section excludes roofs, overhangs and fence rails.
        // R is occlusion, G is weight times elevation of the supporting floor in metres.
        static void BakeGroundContacts(GridRoomPlan plan, Transform geometry)
        {
            Physics.SyncTransforms();
            var floor = geometry.GetComponentsInChildren<Collider>();
            var field = new ContactField(plan);
            foreach (var group in new[] { "02_Structures", "03_ForegroundFrame", "04_MidPropsAndClusters" })
            {
                var parent = geometry.parent.Find(group);
                if (!parent) continue;
                foreach (var r in parent.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r.enabled || !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                    if (r.name.StartsWith("Swaying2D_") || r.name.StartsWith("RoadDecal_")) continue;
                    var bounds = r.bounds;
                    if (bounds.size.y < .18f || bounds.size.x > 14f) continue;
                    var c = bounds.center;
                    if (!GridRoomTerraceBuilder.TrySampleGeometryGroundY(floor, c.x, c.z, out float y)) continue;
                    if (bounds.min.y > y + .18f || bounds.max.y < y + .08f) continue;
                    field.Section(filter, y, group == "02_Structures");
                }
            }
            foreach (var cliff in geometry.GetComponentsInChildren<EchoTerraceCliff>())
                field.Overhangs(cliff.GetComponent<MeshFilter>(), floor);
            field.Stairs(geometry.Find("GridStageMesh").GetComponent<MeshFilter>());
            var texture = EchoBuilder.SaveOrReplaceAsset(field.Texture(plan.roomId),
                plan.FieldPath("GroundContact.asset"));
            AssetDatabase.SaveAssetIfDirty(texture);
            foreach (var renderer in geometry.GetComponentsInChildren<MeshRenderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var mat = materials[i];
                    if (!mat || !mat.HasProperty("_GroundContact") || mat.GetTexture("_GroundContact") == texture) continue;
                    if (!plan.IsHome && !AssetDatabase.GetAssetPath(mat).StartsWith(plan.BakedPath(""), System.StringComparison.Ordinal))
                    {
                        var path = plan.BakedPath(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(mat)) + ".contact.mat");
                        mat = EchoBuilder.SaveOrReplaceAsset(new Material(mat), path);
                        materials[i] = mat;
                        renderer.sharedMaterials = materials;
                    }
                    mat.SetTexture("_GroundContact", texture);
                    EditorUtility.SetDirty(mat);
                    AssetDatabase.SaveAssetIfDirty(mat);
                }
            }
        }

        sealed class ContactField
        {
            const int Density = 16;
            readonly int width, height;
            readonly Color[] pixels;

            public ContactField(GridRoomPlan plan)
            {
                width = Mathf.RoundToInt(plan.width * GridRoomPlan.CellSize * Density);
                height = Mathf.RoundToInt(plan.depth * GridRoomPlan.CellSize * Density);
                pixels = new Color[width * height];
            }

            public Texture2D Texture(string id)
            {
                var map = new Texture2D(width, height, TextureFormat.RGHalf, false, true)
                {
                    name = id + "_GroundContact", wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                map.SetPixels(pixels);
                map.Apply(false);
                return map;
            }

            public void Section(MeshFilter filter, float y, bool house)
            {
                var mesh = filter.sharedMesh;
                if (!mesh.isReadable)
                    throw new System.InvalidOperationException($"Contact bake needs readable geometry: {filter.name}");
                var transform = filter.transform;
                var verts = mesh.vertices;
                for (int i = 0; i < verts.Length; i++) verts[i] = transform.TransformPoint(verts[i]);
                var indices = mesh.triangles;
                float cut = y + .085f;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = verts[indices[i]];
                    var b = verts[indices[i+1]];
                    var c = verts[indices[i+2]];
                    if ((a.y < cut) == (b.y < cut) && (b.y < cut) == (c.y < cut)) continue;
                    // Move the lone vertex on the opposite side of the cut into a.
                    if ((a.y < cut) == (b.y < cut)) (a,c) = (c,a);
                    else if ((a.y < cut) == (c.y < cut)) (a,b) = (b,a);
                    var p = Vector3.Lerp(a,b,(cut-a.y)/(b.y-a.y));
                    var q = Vector3.Lerp(a,c,(cut-a.y)/(c.y-a.y));
                    Stamp(p, q, y, house ? .68f : .43f, house ? .72f : .78f);
                }
            }

            // Project the underside onto the nearest support, including a lower
            // ledge of the same cliff. The height channel keeps the cap untouched.
            public void Overhangs(MeshFilter filter, Collider[] floor)
            {
                var mesh = filter.sharedMesh;
                var verts = mesh.vertices;
                var indices = mesh.triangles;
                var world = filter.transform.localToWorldMatrix;
                for (int i = 0; i < verts.Length; i++) verts[i] = world.MultiplyPoint3x4(verts[i]);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    Vector3 a = verts[indices[i]], b = verts[indices[i + 1]], c = verts[indices[i + 2]];
                    Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                    if (normal.y > -.52f) continue;
                    var center = (a + b + c) / 3f;
                    var ray = new Ray(center + Vector3.down * .015f, Vector3.down);
                    float gap = 1.25f;
                    Vector3 support = default;
                    foreach (var col in floor)
                    {
                        if (!col.Raycast(ray, out var hit, gap)) continue;
                        gap = hit.distance;
                        support = hit.normal;
                    }
                    if (support.y < .45f) continue;
                    float weight = .76f * -normal.y * (1f - Mathf.SmoothStep(0f, 1f, gap / 1.25f));
                    Stamp(center, center, ray.origin.y - gap, .48f + gap * .24f, weight);
                }
            }

            public void Stairs(MeshFilter filter)
            {
                var mesh = filter.sharedMesh;
                var verts = mesh.vertices;
                var normals = mesh.normals;
                // The front face starts below its supporting tread.
                var indices = mesh.GetTriangles(1);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    if (normals[indices[i]].z > -.99f) continue;
                    for (int j = 0; j < 3; j++)
                    {
                        var a = verts[indices[i+j]];
                        var b = verts[indices[i+(j+1)%3]];
                        var c = verts[indices[i+(j+2)%3]];
                        if (Mathf.Abs(a.y-b.y) > .001f || c.y < a.y + .1f) continue;
                        Stamp(a, b, a.y + GridRoomMeshBuilder.StairEmbed, .31f, .70f);
                    }
                }
            }

            void Stamp(Vector3 p, Vector3 q, float y, float reach, float strength)
            {
                Vector2 Pixel(Vector3 v) => new Vector2(v.x * Density + width * .5f, v.z * Density);
                Vector2 a = Pixel(p), b = Pixel(q), axis = b-a;
                float radius = reach * Density;
                float inv = 1f / Mathf.Max(.00001f, axis.sqrMagnitude);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x,b.x)-radius));
                int z0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y,b.y)-radius));
                int x1 = Mathf.Min(width, Mathf.CeilToInt(Mathf.Max(a.x,b.x)+radius));
                int z1 = Mathf.Min(height, Mathf.CeilToInt(Mathf.Max(a.y,b.y)+radius));
                for (int z = z0; z < z1; z++)
                for (int x = x0; x < x1; x++)
                {
                    Vector2 delta = new Vector2(x+.5f,z+.5f) - a;
                    float t = Mathf.Clamp01(Vector2.Dot(delta,axis) * inv);
                    float f = Mathf.Clamp01(1f - (delta-axis*t).magnitude / radius);
                    float weight = strength * f * f;
                    int k = z*width+x;
                    if (weight > pixels[k].r) pixels[k] = new Color(weight, weight * y, 0);
                }
            }
        }
    }
}
