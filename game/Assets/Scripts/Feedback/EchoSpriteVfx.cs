using System;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>按序播放精灵序列帧，并在播放结束后停用对象以便特效池回收。</summary>
    public sealed class EchoSpriteVfx : MonoBehaviour
    {
        /// <summary>按播放顺序排列的精灵帧。</summary>
        public Sprite[] frames;

        /// <summary>每秒播放的帧数。</summary>
        [Min(0.01f)] public float fps = 20f;

        /// <summary>是否循环播放。</summary>
        public bool loop;

        /// <summary>特效根节点的统一缩放，用于控制世界尺寸。</summary>
        [Min(0f)] public float worldSize = 2f;

        /// <summary>子 SpriteRenderer 的排序顺序。</summary>
        public int sortingOrder = 60;

        /// <summary>当前是否正在播放。</summary>
        public bool IsPlaying { get; private set; }

        SpriteRenderer spriteRenderer;
        int frameIndex;
        float frameProgress;

        void OnEnable()
        {
            Play();
        }

        void OnDisable()
        {
            IsPlaying = false;
            frameProgress = 0f;
        }

        void Update()
        {
            if (!IsPlaying) return;
            if (!spriteRenderer || frames == null || frames.Length == 0)
            {
                IsPlaying = false;
                return;
            }

            if (!(fps > 0f) || float.IsInfinity(fps))
            {
                IsPlaying = false;
                return;
            }

            if (frameIndex < 0 || frameIndex >= frames.Length)
            {
                frameIndex = 0;
                spriteRenderer.sprite = frames[0];
            }

            double elapsedFrames = frameProgress + Time.deltaTime * (double)fps;
            if (elapsedFrames < 1d)
            {
                frameProgress = (float)elapsedFrames;
                return;
            }

            double wholeFrames = Math.Floor(elapsedFrames);
            frameProgress = (float)(elapsedFrames - wholeFrames);

            if (loop)
            {
                int advance = (int)(wholeFrames % frames.Length);
                frameIndex = (frameIndex + advance) % frames.Length;
            }
            else
            {
                int framesUntilFinish = frames.Length - frameIndex;
                if (wholeFrames >= framesUntilFinish)
                {
                    IsPlaying = false;
                    gameObject.SetActive(false);
                    return;
                }

                frameIndex += (int)wholeFrames;
            }

            spriteRenderer.sprite = frames[frameIndex];
        }

        /// <summary>从第 0 帧重新开始播放。</summary>
        public void Play()
        {
            EnsureSpriteRenderer();
            ApplyWorldSize();

            frameIndex = 0;
            frameProgress = 0f;
            IsPlaying = false;

            if (!spriteRenderer) return;

            spriteRenderer.enabled = true;
            spriteRenderer.sortingOrder = sortingOrder;
            spriteRenderer.sprite = null;

            if (frames == null || frames.Length == 0 || !(fps > 0f) || float.IsInfinity(fps)) return;

            spriteRenderer.sprite = frames[0];
            IsPlaying = true;
        }

        void EnsureSpriteRenderer()
        {
            var rootRenderer = GetComponent<SpriteRenderer>();
            if (rootRenderer) rootRenderer.enabled = false;

            if (!spriteRenderer)
            {
                for (int i = 0; i < transform.childCount; i++)
                {
                    spriteRenderer = transform.GetChild(i).GetComponentInChildren<SpriteRenderer>(true);
                    if (spriteRenderer) break;
                }
            }

            if (!spriteRenderer)
            {
                var child = new GameObject("SpriteRenderer");
                child.transform.SetParent(transform, false);
                spriteRenderer = child.AddComponent<SpriteRenderer>();
            }

            if (spriteRenderer && !spriteRenderer.GetComponent<EchoBillboard>())
                spriteRenderer.gameObject.AddComponent<EchoBillboard>();
        }

        void ApplyWorldSize()
        {
            float size = worldSize;
            if (float.IsNaN(size) || float.IsInfinity(size)) size = 2f;
            transform.localScale = Vector3.one * Mathf.Max(0f, size);
        }
    }
}
