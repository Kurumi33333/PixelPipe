using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Wild species retain their combat behaviours and share the approved character's placeholder art.</summary>
    public static class EchoWildSpecies
    {
        public static EchoPlayer Player => Object.FindFirstObjectByType<EchoPlayer>();

        public static GameObject SpawnFloatingEye(Vector3 pos) => 浮眼.Spawn(pos);
        public static GameObject SpawnStoneback(Vector3 pos) => 岩背.Spawn(pos);
    }

    /// <summary>Ranged harasser that maintains distance, fires every three seconds, and flees when weakened.</summary>
    public sealed class 浮眼 : MonoBehaviour
    {
        EchoTarget target;
        Transform eye;
        EchoPlayer player;
        float shotTimer = 1f;
        float bob;
        const float MaxHp = 55f;

        public static GameObject Spawn(Vector3 pos)
        {
            pos.y = EchoTerrain.Height(pos.x, pos.z);
            var root = new GameObject("浮眼"); root.transform.position = pos;
            var core = EchoLife.Body(null, root.transform);
            var coreRenderer = core.GetComponent<SpriteRenderer>(); coreRenderer.color = new Color(0.55f, 0.85f, 1f); coreRenderer.sortingOrder = 10;
            var target = root.AddComponent<EchoTarget>(); target.respawn = 25f; target.Bind(core.transform); target.Configure((int)MaxHp, true, 2.1f);
            var enemy = root.AddComponent<EchoEnemy>(); enemy.enabled = false; enemy.Init(target, coreRenderer, EchoWildSpecies.Player);
            var behaviour = root.AddComponent<浮眼>(); behaviour.Init(target, core.transform, EchoWildSpecies.Player);
            Debug.Log("[SPECIES] spawned 浮眼");
            return root;
        }

        void Init(EchoTarget t, Transform visual, EchoPlayer p) { target = t; eye = visual; player = p; }

        void Update()
        {
            if (!target || target.Hp <= 0 || !player) return;
            bob += Time.deltaTime;
            eye.localPosition = new Vector3(0, 0.38f + Mathf.Sin(bob * 2.2f) * 0.1f, 0);
            var delta = player.transform.position - transform.position; delta.y = 0;
            float distance = delta.magnitude;
            bool fleeing = target.Hp < MaxHp * 0.3f;
            Vector3 direction = fleeing ? -delta.normalized : distance < 6f ? -delta.normalized : distance > 8f ? delta.normalized : Vector3.zero;
            Move(direction, fleeing ? 3.2f : 1.8f);
            shotTimer -= Time.deltaTime;
            if (!fleeing && shotTimer <= 0f) { shotTimer = 3f; FireAtPlayer(); }
        }

        void Move(Vector3 direction, float speed)
        {
            if (direction.sqrMagnitude < 0.01f) return;
            var next = transform.position + direction * speed * Time.deltaTime;
            if (!EchoTerrain.CanStep(transform.position, next)) return;
            next.y = EchoTerrain.Height(next.x, next.z); transform.position = next;
        }

        void FireAtPlayer()
        {
            var go = new GameObject("浮眼弹"); go.transform.position = transform.position + Vector3.up * 0.8f;
            var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = EchoFx.Disc; sr.color = new Color(0.45f, 0.85f, 1f); sr.sortingOrder = 12;
            go.transform.localScale = Vector3.one * 0.24f; go.AddComponent<EchoBillboard>();
            var projectile = go.AddComponent<EchoWildProjectile>(); projectile.Launch(player, 8, 3.2f, 0.32f);
        }
    }

    /// <summary>Slow, durable defender whose third hit in a two second window triggers a damaging shockwave.</summary>
    public sealed class 岩背 : MonoBehaviour
    {
        EchoTarget target;
        EchoPlayer player;
        SpriteRenderer shell;
        readonly Queue<float> recentHits = new();
        const int MaxHp = 120;

        public static GameObject Spawn(Vector3 pos)
        {
            pos.y = EchoTerrain.Height(pos.x, pos.z);
            var root = new GameObject("岩背"); root.transform.position = pos;
            var body = EchoLife.Body(null, root.transform);
            var shell = body.GetComponent<SpriteRenderer>(); shell.color = new Color(0.55f, 0.51f, 0.46f);
            var target = root.AddComponent<EchoTarget>(); target.respawn = 25f; target.Bind(body.transform); target.Configure(MaxHp, true, 2.4f);
            var enemy = root.AddComponent<EchoEnemy>(); enemy.enabled = false; enemy.speed = 0.55f; enemy.Init(target, shell, EchoWildSpecies.Player);
            var behaviour = root.AddComponent<岩背>(); behaviour.Init(target, shell, EchoWildSpecies.Player);
            Debug.Log("[SPECIES] spawned 岩背");
            return root;
        }

        void Init(EchoTarget t, SpriteRenderer shellRenderer, EchoPlayer p)
        {
            target = t; shell = shellRenderer; player = p;
            target.onHit += OnHit;
        }

        void Update()
        {
            if (!target || target.Hp <= 0 || !player) return;
            var toPlayer = player.transform.position - transform.position; toPlayer.y = 0;
            if (toPlayer.magnitude > 2.5f) Move(toPlayer.normalized, 0.55f);
            else if (toPlayer.magnitude < 1.4f) Move(-toPlayer.normalized, 0.25f);
        }

        void Move(Vector3 direction, float speed)
        {
            var next = transform.position + direction * speed * Time.deltaTime;
            if (!EchoTerrain.CanStep(transform.position, next)) return;
            next.y = EchoTerrain.Height(next.x, next.z); transform.position = next;
        }

        void OnHit(int damage, Vector3 direction)
        {
            float now = Time.time;
            while (recentHits.Count > 0 && now - recentHits.Peek() > 2f) recentHits.Dequeue();
            recentHits.Enqueue(now);
            if (shell) shell.color = Color.Lerp(Color.white, new Color(0.95f, 0.68f, 0.38f), 0.45f);
            if (recentHits.Count < 3) return;
            recentHits.Clear();
            EchoFx.Burst(transform.position + Vector3.up * 0.25f, new Color(0.78f, 0.72f, 0.57f, 0.9f), 36, 3.2f, 0.45f, 1.1f, -0.25f, 0.8f);
            if (player && Vector3.Distance(player.transform.position, transform.position) <= 3.2f)
                EchoVitals.Instance?.TakeHit(20, transform.position);
            Debug.Log("[SPECIES] 岩背 shockwave damage=20");
        }
    }

    sealed class EchoWildProjectile : MonoBehaviour
    {
        Transform target;
        int damage;
        float speed, radius, life = 5f;
        public void Launch(EchoPlayer player, int hitDamage, float travelSpeed, float hitRadius)
        { target = player ? player.transform : null; damage = hitDamage; speed = travelSpeed; radius = hitRadius; }

        void Update()
        {
            if (!target || life <= 0f) { Destroy(gameObject); return; }
            life -= Time.deltaTime;
            var delta = target.position - transform.position; delta.y = 0;
            if (delta.magnitude <= radius) { EchoVitals.Instance?.TakeHit(damage, transform.position); Destroy(gameObject); return; }
            transform.position += delta.normalized * speed * Time.deltaTime;
        }
    }
}

