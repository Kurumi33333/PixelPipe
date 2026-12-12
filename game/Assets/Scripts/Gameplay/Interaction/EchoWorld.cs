using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>What water magic does to the world (handbook §206): one splash fans out to targets (wet + damage), fires (extinguish),
    /// light props (push) and the farm's soil (watered patches, which count for the quest).</summary>
    public static class EchoWorld
    {
        public static readonly Rect Farm = new Rect(-68, -64, 46, 40);   // same rectangle as ValleyMap.Farm
        static readonly HashSet<Vector2Int> watered = new();

        sealed class FlowerBed
        {
            public Transform root;
            public SpriteRenderer bloom;
            public bool watered;
        }
        static readonly List<FlowerBed> flowerBeds = new();

        public static void ClearFlowerBeds() => flowerBeds.Clear();

        public static void ResetFlowerBedsForNewGame()
        {
            watered.Clear();
            for (int i = flowerBeds.Count - 1; i >= 0; i--)
            {
                var bed = flowerBeds[i];
                if (!bed.root) { flowerBeds.RemoveAt(i); continue; }
                bed.watered = false;
                if (bed.bloom)
                {
                    bed.bloom.color = new Color(0.62f, 0.56f, 0.42f, 1f);
                    bed.bloom.transform.localScale = Vector3.one * 1.1f;
                }
            }
        }

        public static void SyncFlowerBedsFromStory()
        {
            bool allWatered = EchoStory.Has("garden_watered");
            for (int i = flowerBeds.Count - 1; i >= 0; i--)
            {
                var bed = flowerBeds[i];
                if (!bed.root) { flowerBeds.RemoveAt(i); continue; }
                bed.watered = allWatered;
                if (bed.bloom)
                {
                    bed.bloom.color = allWatered ? new Color(0.95f, 1f, 0.9f, 1f) : new Color(0.62f, 0.56f, 0.42f, 1f);
                    bed.bloom.transform.localScale = Vector3.one * (allWatered ? 1.1f * 1.28f : 1.1f);
                }
            }
        }

        public static void RegisterFlowerBed(Transform root, SpriteRenderer bloom)
        {
            if (!root) return;
            flowerBeds.Add(new FlowerBed { root = root, bloom = bloom, watered = EchoStory.Has("garden_watered") });
        }

        public static void WaterEnvironment(Vector3 pos, float radius, float push, Vector3 dir)
        {
            var flat = new Vector2(pos.x, pos.z);
            foreach (var f in EchoFire.All.ToArray())
                if (f && Vector2.Distance(flat, new Vector2(f.transform.position.x, f.transform.position.z)) < radius + 1.1f) f.Extinguish();
            foreach (var p in EchoPushable.All.ToArray())
            {
                if (!p) continue;
                var d = new Vector2(p.transform.position.x - pos.x, p.transform.position.z - pos.z);
                if (d.magnitude < radius + 1.0f) p.Push(d.sqrMagnitude > 0.01f ? new Vector3(d.x, 0, d.y).normalized : dir, push);
            }
            for (int i = flowerBeds.Count - 1; i >= 0; i--)
            {
                var bed = flowerBeds[i];
                if (!bed.root) { flowerBeds.RemoveAt(i); continue; }
                if (bed.watered) continue;
                var d = new Vector2(bed.root.position.x - pos.x, bed.root.position.z - pos.z);
                if (d.magnitude <= radius + 1.65f)
                {
                    bed.watered = true;
                    if (bed.bloom)
                    {
                        bed.bloom.color = new Color(0.95f, 1f, 0.9f, 1f);
                        bed.bloom.transform.localScale *= 1.28f;
                    }
                    EchoFx.Burst(bed.root.position + Vector3.up * 0.35f, new Color(0.45f, 1f, 0.58f, 0.95f), 16, 1.4f, 0.18f, 0.9f, -0.15f, 1.4f);
                    var hfx = EchoPixelFx.Play("heal", bed.root.position + Vector3.up * 0.05f, 1.8f);
                    if (hfx) hfx.Occlude(0.15f);
                    EchoDamageNumber.Show(bed.root.position + Vector3.up * 1.1f, "花苗浇好啦！", EchoDamageNumber.Style.Heal, new Color(0.6f, 1f, 0.7f));
                    EchoSfx.Play("revive", 0.45f, 1.25f);
                    EchoStory.Add("garden_water", 3, "garden_watered");
                }
            }
            if (Farm.Contains(flat)) WaterSoil(flat);
        }

        public static void BlastEnvironment(Vector3 pos, float radius, Vector3 dir, int element)
        {
            if (element == 1)
                foreach (var f in EchoFire.All.ToArray())
                    if (f && Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(f.transform.position.x, f.transform.position.z)) < radius + 1.1f) f.Light();
            foreach (var p in EchoPushable.All.ToArray())
            {
                if (!p) continue;
                var d = new Vector2(p.transform.position.x - pos.x, p.transform.position.z - pos.z);
                if (d.magnitude < radius + 1.0f) p.Push(d.sqrMagnitude > 0.01f ? new Vector3(d.x, 0, d.y).normalized : dir, element == 2 ? 6f : 2f);
            }
        }

        public static void Splash(Vector3 pos, float radius, int dmg, float push, Vector3 dir)
        {
            var flat = new Vector2(pos.x, pos.z);
            foreach (var t in EchoTarget.All.ToArray())
                if (Vector2.Distance(flat, new Vector2(t.transform.position.x, t.transform.position.z)) < radius + 0.7f) { if (t.Hit(dmg, dir, true)) EchoStory.Fire("magic_hit"); }
            WaterEnvironment(pos, radius, push, dir);
        }

        /// <summary>Fire (1) and wind (2) land: targets get Fire()/Gust(), campfires are lit by fire, light props are shoved by wind.</summary>
        public static void Blast(Vector3 pos, float radius, int dmg, Vector3 dir, int element)
        {
            var flat = new Vector2(pos.x, pos.z);
            foreach (var t in EchoTarget.All.ToArray())
                if (Vector2.Distance(flat, new Vector2(t.transform.position.x, t.transform.position.z)) < radius + 0.7f) { if (element == 1) t.Fire(dmg, dir); else t.Gust(dmg, dir); EchoStory.Fire("magic_hit"); }
            BlastEnvironment(pos, radius, dir, element);
        }

        static void WaterSoil(Vector2 p)
        {
            var cell = new Vector2Int(Mathf.FloorToInt(p.x / 2.5f), Mathf.FloorToInt(p.y / 2.5f));
            var c = new Vector3((cell.x + 0.5f) * 2.5f, 0, (cell.y + 0.5f) * 2.5f); c.y = EchoTerrain.Height(c.x, c.z) + 0.07f;
            var o = new GameObject("watered"); o.transform.position = c; o.transform.rotation = Quaternion.Euler(90, 0, 0);
            var sr = o.AddComponent<SpriteRenderer>(); sr.sprite = EchoFx.Disc; sr.sharedMaterial = EchoFx.Glow; sr.color = new Color(0.1f, 0.09f, 0.07f, 0.55f); o.transform.localScale = Vector3.one * 3.4f;
            Object.Destroy(o, 90f);
            EchoFx.Burst(c + Vector3.up * 0.2f, new Color(0.55f, 1f, 0.55f, 0.9f), 10, 0.9f, 0.16f, 0.9f, -0.1f, 1.2f);   // little green sprouts of light
            Debug.Log($"[Magic] soil watered at {c.x:0.0},{c.z:0.0}");
            if (watered.Add(cell)) EchoStory.Add("water", 5, "water_done");
        }
    }
}
