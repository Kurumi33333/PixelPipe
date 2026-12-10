# PixelPipe · Unity 像素资产工作台

把一张角色动作帧图变成 Unity 能用的精灵序列，中间要做什么？PixelPipe 把去背景、切帧、统一像素网格、质检和人工挑选放在同一个工作台里。美术可以逐帧检查候选，只有批准的资产才进入导出流程。

[工作台手册](docs/HANDBOOK.md) · [图像管线与离线模式](backend/README.md) · [前端开发](frontend/README.md)

| 行走 · 朝南 | 跑步 · 朝南 |
| :---: | :---: |
| <img src="backend/assets/flow/walk_s.png" alt="朝南行走动作参考帧图" width="225"> | <img src="backend/assets/flow/run_s.png" alt="朝南跑步动作参考帧图" width="225"> |

这是工作台随附的**动作参考图**：列与行定义了帧的排列，新角色沿用动作与版式，不必逐帧重新摆姿势。

## 一份素材如何通过工作台

1. **生成候选。** 按项目指定角色、动作和方向；真实生成和离线测试共用后续流程。
2. **把图变成帧。** [图像处理](backend/pixelpipe/imaging)去掉色键背景、检测精灵、统一网格与画布，再检查动作周期中的帧顺序。
3. **人工定稿。** 在 React 工作台里审阅候选，决定批准还是返工。[导出模块](backend/pixelpipe/wb_export.py)负责把定稿资产交给 Unity。
4. **分项目保存。** 配置留在 `projects/<id>/project.json`；SQLite、生成结果和登录状态留在本地。本仓库提供工作台，不包含 Unity 游戏工程。

## 本地体验，不调用生成服务

需要 Python 3.12+、uv、Node.js 和 npm。从仓库根目录打开两个终端：

```powershell
# 终端一：FastAPI。仅图片来源换成合成样本，质检、审核与导出仍走实际代码。
cd backend
$env:PIXELPIPE_FAKE_GENERATION = "synthetic"
uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

```bash
# 终端二：React + TypeScript
cd frontend
npm install
npm run dev
```

打开 Vite 打印的地址（默认 `http://localhost:5173`）。要核对实现，可在 `backend/` 运行 `uv run pytest -q`；前端的 `npm run typecheck`、`npm run lint` 和 `npm run e2e` 分别覆盖类型、布局规则和工作台交互。
