# 战斗反馈

- `CombatFeedbackProfile` 是可在 Inspector 中调节的 ScriptableObject，保存粒子预制体、闪白、hit-stop、镜头、击退和音效参数。
- `EchoVfxPool` 为一次性 ParticleSystem 预制体预热实例，并在全部子粒子结束后自动归还。每个预制体在使用前调用 `EchoVfxPool.Prewarm(prefab, n)`；总实例数受 `maxCapacity` 限制。未预热或池已用尽时会跳过该次特效，不会在命中播放路径实例化对象。
- `EchoHitStop` 只暂停指定的 Animator 和可选 ParticleSystem，按未缩放时间恢复，并将连续请求限制在 0.12 秒内；它不会修改 `Time.timeScale`。
- `EchoFeedbackHub` 是技能和目标使用的统一入口，会派发闪白、视觉子节点击退、镜头冲击、预热粒子、音效和 hit-stop，并通过 `Played` 事件提供命中位置及配置供调试工具监听。

技能在命中时调用：

```csharp
EchoFeedbackHub.Play(profile, hitPosition, hitDirection, targetVisual);
```

`targetVisual` 传目标的视觉子节点（例如挂有 SpriteRenderer 或 Animator 的节点）；逻辑根节点不会因反馈击退而移动。`cameraZoomPunch` 对应 `EchoCamera.Punch` 的 `zoomIn`，`shake` 对应 `shakeAmount`。若配置了 `vfxPrefab`，请在战斗开始或加载阶段先为它预热。
