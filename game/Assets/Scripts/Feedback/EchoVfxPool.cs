using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

namespace EchoDemo
{
    /// <summary>一次性特效池（VFX Graph GPU 粒子 / Shuriken 粒子 / 3D Rig / 精灵序列帧）。请在战斗开始前预热；播放时只从对应池中取出已有实例。</summary>
    public sealed class EchoVfxPool : MonoBehaviour
    {
        [Min(1)] public int maxCapacity = 96;

        sealed class PooledVfx
        {
            public GameObject instance;
            public VisualEffect[] vfxGraphs;
            public ParticleSystem[] systems;
            public EchoVfxRig rig;
            public EchoSpriteVfx sprite;
            public float elapsed;
            public float minDuration;
            public bool busy;
            public bool attached;
        }

        sealed class PrefabPool
        {
            public GameObject prefab;
            public readonly Stack<PooledVfx> available = new();
            public readonly List<PooledVfx> instances = new();
        }

        static EchoVfxPool instance;
        readonly List<PrefabPool> pools = new();
        int instanceCount;
        int peakInstances;

        /// <summary>测试/验收用：打印每个 prefab 的总数、空闲、使用中，以及历史峰值。</summary>
        public static void LogStats(string label)
        {
            if (!instance) { Debug.Log($"[VfxPool] {label}: no pool"); return; }
            int total = 0, busy = 0;
            var sb = new System.Text.StringBuilder();
            foreach (var p in instance.pools)
            {
                int t = p.instances.Count, b = 0;
                foreach (var it in p.instances) if (it.busy) b++;
                total += t; busy += b;
                sb.Append($" {p.prefab.name}:{t - b}/{t}");
            }
            Debug.Log($"[VfxPool] {label}: total={total} available={total - busy} busy={busy} peak={instance.peakInstances} pools={instance.pools.Count}{sb}");
        }

        /// <summary>测试用：当前是否有实例在使用中。</summary>
        public static bool AnyBusy()
        {
            if (!instance) return false;
            foreach (var p in instance.pools) foreach (var it in p.instances) if (it.busy) return true;
            return false;
        }

        /// <summary>预先创建 n 个特效实例。所有预热池共用 maxCapacity 上限。</summary>
        public static void Prewarm(GameObject prefab, int n)
        {
            if (!prefab || n <= 0) return;

            var owner = EnsureInstance();
            var pool = owner.FindPool(prefab);
            if (pool == null)
            {
                pool = new PrefabPool { prefab = prefab };
                owner.pools.Add(pool);
            }

            int count = Mathf.Min(n, Mathf.Max(0, owner.maxCapacity - owner.instanceCount));
            for (int i = 0; i < count; i++)
            {
                var go = Instantiate(prefab, owner.transform);
                go.SetActive(false);
                var vfxGraphs = go.GetComponentsInChildren<VisualEffect>(true);
                var systems = go.GetComponentsInChildren<ParticleSystem>(true);
                var rig = go.GetComponent<EchoVfxRig>();
                var sprite = go.GetComponent<EchoSpriteVfx>();
                if (vfxGraphs.Length == 0 && systems.Length == 0 && !rig && !sprite)
                {
                    Destroy(go);
                    continue;
                }

                for (int j = 0; j < vfxGraphs.Length; j++)
                {
                    var vfx = vfxGraphs[j];
                    if (vfx) vfx.Stop();
                }
                bool keepLoop = rig && rig.persistentLoop;
                for (int j = 0; j < systems.Length; j++)
                {
                    var ps = systems[j];
                    if (!ps) continue;
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main = ps.main;
                    if (!keepLoop) main.loop = false;
                    main.playOnAwake = false;
                    main.stopAction = ParticleSystemStopAction.None;
                }

                var item = new PooledVfx
                {
                    instance = go,
                    vfxGraphs = vfxGraphs,
                    systems = systems,
                    rig = rig,
                    sprite = sprite,
                    minDuration = rig ? Mathf.Max(0.2f, rig.meshSweepDuration) : (vfxGraphs.Length > 0 ? 0.35f : 0f),
                };
                pool.instances.Add(item);
                pool.available.Push(item);
                owner.instanceCount++;
                owner.peakInstances = Mathf.Max(owner.peakInstances, owner.instanceCount);
            }
        }

        /// <summary>如果尚未预热过该 prefab，则补齐至 targetCount 个实例。</summary>
        public static void EnsurePrewarmed(GameObject prefab, int targetCount)
        {
            if (!prefab || targetCount <= 0) return;
            var owner = EnsureInstance();
            var pool = owner.FindPool(prefab);
            int existing = pool != null ? pool.instances.Count : 0;
            if (existing < targetCount) Prewarm(prefab, targetCount - existing);
        }

        /// <summary>从预热池播放特效。池未预热或已用尽时会安静跳过，不在命中路径创建对象。</summary>
        public static void Play(GameObject prefab, Vector3 pos, Quaternion rot)
            => Play(prefab, pos, rot, null);

        /// <summary>从预热池播放特效，并向 EchoVfxRig / VFX Graph 注入运行时覆写参数（颜色、强度、缩放、点光源）。</summary>
        public static void Play(GameObject prefab, Vector3 pos, Quaternion rot, EchoVfxOverrides? overrides)
        {
            if (!prefab || !instance) return;
            var pool = instance.FindPool(prefab);
            if (pool == null || pool.available.Count == 0) return;

            var item = pool.available.Pop();
            if (!item.instance) return;

            item.busy = true;
            item.elapsed = 0f;
            item.instance.transform.SetPositionAndRotation(pos, rot);
            item.instance.SetActive(true);
            if (item.rig)
            {
                item.rig.Play(overrides);
            }
            else
            {
                if (item.sprite) item.sprite.Play();
                for (int i = 0; i < item.vfxGraphs.Length; i++)
                {
                    var vfx = item.vfxGraphs[i];
                    if (!vfx) continue;
                    vfx.Play();
                }
                for (int i = 0; i < item.systems.Length; i++)
                {
                    var ps = item.systems[i];
                    if (!ps) continue;
                    ps.Clear(true);
                    ps.Play(true);
                }
            }
        }

        /// <summary>从预热池借出挂载式特效（如 3D 弹道），绑定到目标节点；用完后调用 ReleaseAttached 归还。</summary>
        public static EchoVfxRig AcquireAttached(GameObject prefab, Transform parent, EchoVfxOverrides? overrides = null)
        {
            if (!prefab || !parent || !instance) return null;
            var pool = instance.FindPool(prefab);
            if (pool == null || pool.available.Count == 0) return null;

            var item = pool.available.Pop();
            if (!item.instance || !item.rig)
            {
                if (item.instance) pool.available.Push(item);
                return null;
            }

            item.busy = true;
            item.attached = true;
            item.elapsed = 0f;
            var tr = item.instance.transform;
            tr.SetParent(parent, false);
            tr.localPosition = Vector3.zero;
            tr.localRotation = Quaternion.identity;
            item.instance.SetActive(true);
            item.rig.Play(overrides);
            return item.rig;
        }

        /// <summary>归还通过 AcquireAttached 借出的挂载式特效到对象池。</summary>
        public static void ReleaseAttached(EchoVfxRig rig)
        {
            if (!rig || !instance) return;
            for (int i = 0; i < instance.pools.Count; i++)
            {
                var pool = instance.pools[i];
                for (int j = 0; j < pool.instances.Count; j++)
                {
                    var item = pool.instances[j];
                    if (item.rig != rig) continue;
                    rig.StopAll();
                    item.instance.transform.SetParent(instance.transform, false);
                    item.instance.SetActive(false);
                    item.attached = false;
                    item.busy = false;
                    pool.available.Push(item);
                    return;
                }
            }
        }

        void Update()
        {
            // 扫描池内实例：VFX Graph / 3D Rig / 粒子 / 精灵序列全部播放完毕后归还复用。
            for (int i = 0; i < pools.Count; i++)
            {
                var pool = pools[i];
                for (int j = 0; j < pool.instances.Count; j++)
                {
                    var item = pool.instances[j];
                    if (!item.instance || !item.busy || item.attached) continue;

                    item.elapsed += Time.deltaTime;
                    if (IsItemAlive(item)) continue;

                    if (item.rig) item.rig.StopAll();
                    for (int k = 0; k < item.vfxGraphs.Length; k++)
                        if (item.vfxGraphs[k]) item.vfxGraphs[k].Stop();
                    for (int k = 0; k < item.systems.Length; k++)
                    {
                        var ps = item.systems[k];
                        if (ps) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                    item.busy = false;
                    item.instance.SetActive(false);
                    pool.available.Push(item);
                }
            }
        }

        static bool IsItemAlive(PooledVfx item)
        {
            if (!item.instance.activeSelf) return false;
            if (item.sprite && item.sprite.IsPlaying) return true;
            if (item.rig && item.rig.IsPlaying) return true;
            if (item.vfxGraphs.Length > 0 && item.elapsed < item.minDuration) return true;

            for (int k = 0; k < item.vfxGraphs.Length; k++)
            {
                var vfx = item.vfxGraphs[k];
                if (vfx && vfx.aliveParticleCount > 0) return true;
            }
            for (int k = 0; k < item.systems.Length; k++)
            {
                var ps = item.systems[k];
                if (ps && ps.IsAlive(true)) return true;
            }
            return false;
        }

        PrefabPool FindPool(GameObject prefab)
        {
            for (int i = 0; i < pools.Count; i++)
                if (pools[i].prefab == prefab) return pools[i];
            return null;
        }

        static EchoVfxPool EnsureInstance()
        {
            if (instance) return instance;
            instance = FindFirstObjectByType<EchoVfxPool>();
            if (instance) return instance;

            var go = new GameObject("EchoVfxPool");
            instance = go.AddComponent<EchoVfxPool>();
            DontDestroyOnLoad(go);
            return instance;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }
    }
}
