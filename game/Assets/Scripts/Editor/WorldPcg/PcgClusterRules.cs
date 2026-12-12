using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Anchor-based hierarchical asset clustering rules mapping primary anchors
    /// (buildings, landmarks, roads, riverbanks, trees) to curated secondary prop clusters.</summary>
    public static class PcgClusterRules
    {
        static readonly string[] HousePropKeywords = { "铁箍木桶", "木桶堆", "加固货箱", "木板条箱叠", "带棚柴薪架", "木制长椅", "晾衣架", "麻袋堆" };
        static readonly string[] MarketPropKeywords = { "乡村集市场摊", "夜市摊", "木制手推车", "麻袋堆", "陶罐", "木桶堆" };
        static readonly string[] RoadsidePropKeywords = { "雾灯柱", "暖光街道灯柱", "空白木路牌", "木制长椅" };
        static readonly string[] RiverPropKeywords = { "芦苇与睡莲", "rock_moss_set_01", "rock_moss_set_02", "rock_07", "rock_09", "bush_0", "bush_1" };
        static readonly string[] RuinsPropKeywords = { "共鸣晶簇", "碎石堆", "rock_moss_set_01", "rock_moss_set_02", "bush_0", "bush_2" };
        static readonly string[] TreeGroveKeywords = { "bush_0", "bush_1", "bush_2", "06a_草丛", "06b_草丛", "05_花丛_a", "05_花丛_b", "碎石堆" };

        public delegate bool TryPlaceDelegate(
            PcgAssetEntry entry,
            Vector3 approxPos,
            float yawDeg,
            float scale,
            string layer,
            Transform parent,
            bool ignoreMasks);

        public static int SpawnAnchorCluster(
            string profile,
            Vector3 anchorPos,
            float anchorYawDeg,
            Vector2 anchorHalfExtents,
            PcgAssetCatalog catalog,
            PcgMasks masks,
            PcgSpatialHash spatialHash,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            if (string.IsNullOrEmpty(profile)) return 0;

            return profile switch
            {
                "village_house" => SpawnAroundStructure(HousePropKeywords, 3, 5, anchorPos, anchorYawDeg, anchorHalfExtents, catalog, rng, clusterParent, tryPlace),
                "market_plaza" => SpawnPlazaCluster(anchorPos, masks, catalog, rng, clusterParent, tryPlace),
                "ruins_landmark" => SpawnRing(RuinsPropKeywords, 4, 6, anchorPos, 3.0f, 5.5f, masks, catalog, rng, clusterParent, tryPlace),
                "tree_grove" => SpawnRing(TreeGroveKeywords, 2, 4, anchorPos, 1.4f, 3.0f, masks, catalog, rng, clusterParent, tryPlace),
                _ => 0,
            };
        }

        public static int SpawnRoadsideClusters(
            List<List<PcgPathSample>> roadPaths,
            PcgAssetCatalog catalog,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            int placed = 0;
            var lantern = catalog.FindBestMatch("雾灯柱") ?? catalog.FindBestMatch("暖光街道灯柱");
            var sign = catalog.FindBestMatch("空白木路牌") ?? catalog.FindBestMatch("告示牌");
            var bench = catalog.FindBestMatch("木制长椅");

            for (int p = 0; p < roadPaths.Count; p++)
            {
                var samples = roadPaths[p];
                if (samples.Count < 4) continue;

                float accum = 0f;
                int stepIdx = 0;
                for (int i = 1; i < samples.Count - 1; i++)
                {
                    accum += Vector3.Distance(samples[i].worldPos, samples[i - 1].worldPos);
                    float interval = samples[i].isMain ? 12f : 18f;
                    if (accum < interval) continue;
                    accum = 0f;
                    stepIdx++;

                    Vector3 fwd = samples[i].forward.normalized;
                    Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                    float side = (stepIdx % 2 == 0) ? 1f : -1f;
                    float offset = samples[i].width * 0.5f + 1.25f;
                    Vector3 pos = samples[i].worldPos + right * (side * offset);

                    var entry = (stepIdx % 3 == 0 && bench != null) ? bench
                        : (stepIdx == 1 && sign != null) ? sign
                        : lantern;
                    if (entry == null) continue;

                    float yaw = Mathf.Atan2(-right.x * side, -right.z * side) * Mathf.Rad2Deg;
                    if (tryPlace(entry, pos, yaw, 1f, "cluster", clusterParent, true))
                        placed++;
                }
            }
            return placed;
        }

        public static int SpawnRiverbankClusters(
            List<List<PcgRiverSample>> riverPaths,
            PcgAssetCatalog catalog,
            PcgMasks masks,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            int placed = 0;
            var reed = catalog.FindBestMatch("芦苇与睡莲");
            var dock = catalog.FindBestMatch("木码头");
            var wheel = catalog.FindBestMatch("水车");

            for (int r = 0; r < riverPaths.Count; r++)
            {
                var samples = riverPaths[r];
                if (samples.Count < 6) continue;

                // Place 1 dock and 1 waterwheel along calm downstream sections away from roads
                if (dock != null)
                {
                    int idx = Mathf.Clamp((int)(samples.Count * 0.65f), 2, samples.Count - 3);
                    var s = samples[idx];
                    Vector3 right = new Vector3(s.forward.z, 0f, -s.forward.x).normalized;
                    Vector3 pos = s.worldPos + right * (s.width * 0.5f + 0.6f);
                    if (masks.SampleRoadDist(pos.x, pos.z) > 4f)
                    {
                        float yaw = Mathf.Atan2(-right.x, -right.z) * Mathf.Rad2Deg;
                        if (tryPlace(dock, pos, yaw, 1f, "cluster", clusterParent, true))
                            placed++;
                    }
                }

                if (wheel != null)
                {
                    int idx = Mathf.Clamp((int)(samples.Count * 0.35f), 2, samples.Count - 3);
                    var s = samples[idx];
                    Vector3 right = new Vector3(s.forward.z, 0f, -s.forward.x).normalized;
                    Vector3 pos = s.worldPos - right * (s.width * 0.5f + 0.4f);
                    if (masks.SampleRoadDist(pos.x, pos.z) > 4f)
                    {
                        float yaw = Mathf.Atan2(s.forward.x, s.forward.z) * Mathf.Rad2Deg;
                        if (tryPlace(wheel, pos, yaw, 1f, "cluster", clusterParent, true))
                            placed++;
                    }
                }

                for (int i = 2; i < samples.Count - 2; i += 2)
                {
                    var s = samples[i];
                    Vector3 right = new Vector3(s.forward.z, 0f, -s.forward.x).normalized;
                    float side = (i % 4 == 0) ? 1f : -1f;
                    float dist = s.width * 0.48f + (float)rng.NextDouble() * 1.4f;
                    Vector3 pos = s.worldPos + right * (side * dist);
                    if (masks.SampleRoadDist(pos.x, pos.z) < 3.6f) continue;

                    string kw = RiverPropKeywords[rng.Next(RiverPropKeywords.Length)];
                    var entry = (kw == "芦苇与睡莲" && reed != null) ? reed : catalog.FindBestMatch(kw);
                    if (entry == null) continue;

                    float yaw = (float)rng.NextDouble() * 360f;
                    float scale = Mathf.Lerp(entry.scaleMin, entry.scaleMax, (float)rng.NextDouble());
                    if (tryPlace(entry, pos, yaw, scale, "cluster", clusterParent, true))
                        placed++;
                }
            }
            return placed;
        }

        static int SpawnAroundStructure(
            string[] keywords,
            int minCount,
            int maxCount,
            Vector3 anchorPos,
            float anchorYawDeg,
            Vector2 halfExtents,
            PcgAssetCatalog catalog,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            int target = rng.Next(minCount, maxCount + 1);
            int placed = 0;
            float rad = -anchorYawDeg * Mathf.Deg2Rad;
            Vector3 right = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            Vector3 forward = new Vector3(-Mathf.Sin(rad), 0f, Mathf.Cos(rad));

            for (int attempt = 0; attempt < target * 3 && placed < target; attempt++)
            {
                string kw = keywords[rng.Next(keywords.Length)];
                var entry = catalog.FindBestMatch(kw);
                if (entry == null) continue;

                // Place on side or rear walls (keep front +forward doorway open!)
                int wallSide = rng.Next(3); // 0 = left, 1 = right, 2 = back
                Vector3 localOffset;
                float propYaw = anchorYawDeg;
                if (wallSide == 0)
                {
                    localOffset = -right * (halfExtents.x + 1.0f + (float)rng.NextDouble() * 0.6f)
                                + forward * Mathf.Lerp(-halfExtents.y * 0.7f, halfExtents.y * 0.6f, (float)rng.NextDouble());
                    propYaw = anchorYawDeg - 90f;
                }
                else if (wallSide == 1)
                {
                    localOffset = right * (halfExtents.x + 1.0f + (float)rng.NextDouble() * 0.6f)
                                + forward * Mathf.Lerp(-halfExtents.y * 0.7f, halfExtents.y * 0.6f, (float)rng.NextDouble());
                    propYaw = anchorYawDeg + 90f;
                }
                else
                {
                    localOffset = -forward * (halfExtents.y + 1.0f + (float)rng.NextDouble() * 0.6f)
                                + right * Mathf.Lerp(-halfExtents.x * 0.7f, halfExtents.x * 0.7f, (float)rng.NextDouble());
                    propYaw = anchorYawDeg + 180f;
                }

                Vector3 pos = anchorPos + localOffset;
                float scale = Mathf.Lerp(entry.scaleMin, entry.scaleMax, (float)rng.NextDouble());
                if (tryPlace(entry, pos, propYaw + (float)(rng.NextDouble() * 24.0 - 12.0), scale, "cluster", clusterParent, false))
                    placed++;
            }

            return placed;
        }

        static int SpawnPlazaCluster(
            Vector3 anchorPos,
            PcgMasks masks,
            PcgAssetCatalog catalog,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            int placed = 0;
            // Deliberate quadrant slots around plaza fountain, strictly off road corridors
            (string kw, float angleDeg, float radius)[] slots =
            {
                ("乡村集市场摊", 48f, 6.0f),
                ("木制长椅", 132f, 4.8f),
                ("木制手推车", 225f, 5.6f),
                ("麻袋堆", 242f, 4.7f),
                ("木桶堆", 315f, 5.4f),
                ("陶罐", 328f, 4.6f),
            };

            foreach (var slot in slots)
            {
                var entry = catalog.FindBestMatch(slot.kw);
                if (entry == null) continue;

                float rad = slot.angleDeg * Mathf.Deg2Rad;
                Vector3 pos = anchorPos + new Vector3(Mathf.Cos(rad) * slot.radius, 0f, Mathf.Sin(rad) * slot.radius);
                if (masks != null && masks.SampleRoadDist(pos.x, pos.z) < 2.6f) continue;

                // Face inward toward the central fountain
                Vector3 toCenter = anchorPos - pos;
                float yaw = Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg;
                if (tryPlace(entry, pos, yaw, 1f, "cluster", clusterParent, true))
                    placed++;
            }
            return placed;
        }

        static int SpawnRing(
            string[] keywords,
            int minCount,
            int maxCount,
            Vector3 anchorPos,
            float minR,
            float maxR,
            PcgMasks masks,
            PcgAssetCatalog catalog,
            System.Random rng,
            Transform clusterParent,
            TryPlaceDelegate tryPlace)
        {
            int target = rng.Next(minCount, maxCount + 1);
            int placed = 0;

            for (int attempt = 0; attempt < target * 4 && placed < target; attempt++)
            {
                string kw = keywords[rng.Next(keywords.Length)];
                var entry = catalog.FindBestMatch(kw);
                if (entry == null) continue;

                float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                float r = Mathf.Lerp(minR, maxR, (float)rng.NextDouble());
                Vector3 pos = anchorPos + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                if (masks != null && masks.SampleRoadDist(pos.x, pos.z) < 2.2f) continue;
                float yaw = (float)rng.NextDouble() * 360f;
                float scale = Mathf.Lerp(entry.scaleMin, entry.scaleMax, (float)rng.NextDouble());
                if (tryPlace(entry, pos, yaw, scale, "cluster", clusterParent, false))
                    placed++;
            }
            return placed;
        }
    }
}
