# PixelPipe

面向 Unity 的像素资产工作台：生成角色动作候选图，经切帧、质检和人工审批后导出资产包。

[开发手册](docs/HANDBOOK.md) · [后端](backend/README.md) · [前端](frontend/README.md)

## 工作台预览

![PixelPipe 工作台的设计稿页：选择候选、查看预览、定稿或发起重抽](docs/readme/pixelpipe-workbench.jpg)

*本地实际运行截图。图中的色块由模拟生成器产生，用于演示候选预览和人工定稿，不代表真实模型的画质。*

## 动作参考

| 朝南行走 | 朝南跑步 |
| :---: | :---: |
| <img src="backend/assets/flow/walk_s.png" alt="朝南行走动作参考帧图" width="225"> | <img src="backend/assets/flow/run_s.png" alt="朝南跑步动作参考帧图" width="225"> |

以上为生成管线内置的动作参考帧图，不是工作台截图。

## 快速开始

需要 Python 3.12+、uv、npm，以及 Node.js 20.19.x 或 22.12+。从仓库根目录打开两个终端。

**后端（PowerShell）**

```powershell
cd backend
$env:PIXELPIPE_FAKE_GENERATION = "synthetic"
uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000
```

Bash 中用 `PIXELPIPE_FAKE_GENERATION=synthetic uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000` 启动。可访问 `http://127.0.0.1:8000/api/status` 检查后端，合成模式应显示 `generation: "fake"`。

**前端**

```bash
cd frontend
npm ci
npm run dev
```

打开 Vite 输出的地址（默认 `http://localhost:5173`）。合成模式只替换图片生成器，转换、审批和导出仍执行实际代码。真实生成、抽帧所需的外部工具及参数参见[后端说明](backend/README.md)。

## 工作流与目录

1. **生成**：按项目、角色、动作和朝向组织任务。像素尺寸、调色板和锚点可通过[项目配置](projects/echo/project.json)定义。
2. **验收**：[图像处理](backend/pixelpipe/imaging)负责去背景、切帧、对齐像素网格和质检。操作者在前端批准候选或安排返工。
3. **导出**：[打包模块](backend/pixelpipe/wb_export.py)将获批帧图与导入清单写入 ZIP。仓库不包含 Unity 游戏工程，本地项目数据库和产物不随版本管理。

前端采用 React、TypeScript 和 Vite；后端采用 FastAPI、Pillow、OpenCV 和 SQLite。在 `backend/` 运行 `uv run pytest -q`，在 `frontend/` 运行 `npm run typecheck`、`npm run lint`。需要验证双服务交互时，按[前端说明](frontend/README.md)运行 Playwright 测试，它使用隔离的模拟后端。
