# PixelPipe

面向 Unity 的像素角色资产工作台，提供动作序列帧的生成、图像处理、人工审核和导出。

## 功能

- 按项目、角色、动作和朝向组织资产规格及生成任务。
- 对候选图去背景、切分精灵、统一像素网格和画布，再执行帧图质检。
- 在工作台审批或返工候选，仅将已批准的资产导出至 Unity。
- 项目配置独立存放；本地 SQLite、登录状态和产出不进入版本库。此仓库不包含 Unity 游戏工程。

## 素材预览

| 朝南行走 | 朝南跑步 |
| :---: | :---: |
| <img src="backend/assets/flow/walk_s.png" alt="朝南行走动作参考帧图" width="225"> | <img src="backend/assets/flow/run_s.png" alt="朝南跑步动作参考帧图" width="225"> |

以上为生成管线内置的动作参考帧图，不是工作台截图。

## 技术栈

React、TypeScript、Vite、Tailwind CSS；FastAPI、Pillow、OpenCV、SQLite。

## 快速开始

需要 Python 3.12+、uv、npm 和 Node.js 22.12+（或 20.19.x）。从仓库根目录打开两个终端。

**终端 1：启动离线后端（PowerShell）。** 图片使用合成样本；队列、转换、质检、审核和导出使用实际代码。不调用外部生成服务。

```powershell
cd backend
$env:PIXELPIPE_FAKE_GENERATION = "synthetic"
uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

在 Bash 中等效运行 `PIXELPIPE_FAKE_GENERATION=synthetic uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000`。

**终端 2：启动前端。**

```bash
cd frontend
npm ci
npm run dev
```

访问 `http://localhost:5173`；如端口被占用，以 Vite 输出为准。真实生成与视频抽帧另需配置对应工具，见[后端说明](backend/README.md)。

## 文档与检查

- [开发手册](docs/HANDBOOK.md) · [前端说明](frontend/README.md) · [Unity 导出](backend/pixelpipe/wb_export.py)
- 后端：在 `backend/` 运行 `uv run pytest -q`。
- 前端：在 `frontend/` 运行 `npm run typecheck` 和 `npm run lint`；端到端测试需 Chromium，见前端说明。
