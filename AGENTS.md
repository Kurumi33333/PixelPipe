# PixelPipe — Repository Agent Rules

Asset pipeline and Unity HD-2D client for **《异界回响 / Echo3D》**. Always reply to the user in **Chinese**.
Living specification: `docs/HANDBOOK.md` — after every architectural or workflow decision, update the relevant section, add a changelog row in `附录 C`, and bump the version on line 6.

## PixelPipe workbench for Agents (handbook §788)

- Run `.\pp.cmd` at repository root. Use `status`, then `search texture|character|spec|atlas|effect|job|draft <keywords>` before generating. Default project is echo. Use `-p <pid>` before the command to switch. Prefer short JSON results over reading the full API schema.
- `texture <family> <name> "<detail>"`, `draw <specId>` and `video <specId>` preview one request. Add `--submit` only for intended generation. Images default to Codex, optional `--engine flow`. Video uses Flow. Keep server defaults and quota guards. Do not auto-retry or switch providers on errors.
- Use `job texture|generation <id> --wait 120` to read one result. Recheck the same ID if pending. Show previews for human review, never self-approve. After texture approval, `export <texture_id>` writes project exports only. Follow §787 separately to promote ground tiles.
- Models, environment props, vegetation, buildings, UI/icons, music and SFX are outside the workbench generation scope. Keep existing library and editing capabilities.

## 1. Unity Editor Control: Official Unity CLI ONLY (Legacy `unityMCP` Retired)
- **ALWAYS** use the official global Unity CLI (`unity` 1.0.1 + `com.unity.pipeline` 1.1.0) via shell commands (`unity pipeline editors`, `unity command`, `unity eval`, `unity pipeline ...`) to interact with the running Unity Editor (`d:\Code_project\PixelPipe\game`).
- **NEVER** use, install, or re-enable legacy third-party `com.coplaydev.unity-mcp` / `unityMCP` (`http://127.0.0.1:8080/mcp`), which was permanently retired on 2026-12-12 (handbook §740) to eliminate per-turn MCP schema token overhead and align with Unity's official Pipeline workflow.
- Do not ask the user to close Unity just to run `-batchmode`. Standalone player builds are only for build-specific verification in a visible window.

## 2. Unity Client Architecture & WYSIWYG (`game/`, handbook §670)
1. **WYSIWYG Scene & Config Authority**: Edit Mode must match Play Mode 1:1. Static world layout, lighting, camera framing, and PostFX live in baked/authored scene hierarchy and `ScriptableObject` profiles (`RoomLightingProfile`, `EchoDayNightProfile`, `EchoRenderConfig`), driven by `[ExecuteAlways]` controllers.
2. **Zero Rogue `[RuntimeInitializeOnLoadMethod]`**: Production runtime init goes only through `Scripts/Gameplay/Bootstrap/EchoSubsystemBootstrap.cs` + VContainer scopes.
3. **6-Layer `.asmdef` Boundaries**: Scripts under `game/Assets/Scripts/` belong strictly to `Echo.Core` -> `Echo.Feedback` & `Echo.Rendering` -> `Echo.Gameplay` -> `Echo.Diagnostics` -> `Echo.Editor`. Keep new C# files `<= 600` LOC; never write `RenderSettings.* =` directly outside whitelisted authority scripts; never call raw `VolumeProfile.Add<T>` in Editor scripts without `AssetDatabase.AddObjectToAsset`.
4. **Architecture Guard**: Run `EchoArchitectureGuard.ValidateAll()` (`Echo/Diagnostics/Validate Project Architecture`) after structural changes.
5. **Core vs. Biome Separation**: Reusable tech/shaders/themes live in `Assets/Echo/`; biome-specific scenes/art live in `Assets/Valley/` (and peer biome dirs); `Assets/Resources/` is strictly for runtime `Resources.Load(...)`.

### Production scenes and assets (handbook §743)
- Follow `docs/Unity-production-plan.md`. Boot loads `EchoBoot.FirstZone`. Reuse `EchoBuilder.ProductionScenes` for builds. Never restore the retired Valley or PcgSandbox scenes as entry points.
- Track game/Assets with .meta, Packages and ProjectSettings. Use .gitattributes for LFS. Keep YAML profiles diffable. Verify `git lfs fsck` before retiring assets. Local Git history requires a separate remote backup.
- Before deleting assets, call `EchoDemo.Editor.EchoArchitectureGuard.ReferencedBy("Assets/…")` via Unity CLI and search dynamic paths and generators. Preserve .meta on moves. Check sub-asset FileIDs after rebaking. Never bypass the guard by deleting referenced files from the shell.
- Run `ValidateProductionScenes()` and `ValidateAll()` on the same guard after changes. Verify both Boot and direct room Play Mode with isolated saves for startup changes.

## 3. HD-2D Box-Garden & Lighting Rules (handbook §692, §720)
- Keep buildings/doors aligned at `0° / 90°` with enterable doors facing south (`-Z`).
- Cover elevation steps with masonry walls, stairs, or props — zero bare terrain slopes.
- All local `Point/Spot` lights route through `EchoLightGlow` + `EchoDayNightController` for unified HDR Bloom & Day/Night transitions.

### Lighting change checklist (handbook §742, §746)
- Environment reflections use EchoDayNightProfile.reflectionIntensity → EchoDayNightController.Reflections → Custom HDR probe. Preserve the source asset and roughness mips. Never apply that gain again in a surface shader. Refresh probe bindings after rebaking.
- Trace the owner first. Shared BRDF → `EchoLightingCommon.hlsl`. Environment/time → `EchoDayNightProfile` assets via `EchoDayNightEditor.LoadPreset`. Map selection → `lightingPreset` via `ConfigureRoom`. Keep material smoothness in authored materials. Builders and repair tools must preserve it.
- From `game/`, run `unity command script eval --code "return EchoDemo.Editor.EchoArchitectureGuard.ValidateLightingPresets();"` for profile changes. Run `ValidateAll()` separately for structural changes. Inspect the returned report, not just CLI exit status. Never report global success from a scoped check.
- Compare one change at a time with the same camera, preset and hour. Restore temporary overrides in `finally`, keep captures in `game/local/lighting-lab/`, then pause for visual acceptance. Do not save diagnostic overrides into the scene.

### EchoGround pixel art (handbook §787)
- Use the shared texture generator and approved EchoGround RGB references. Never use photographic soil, PBR scans or realistic ground textures. Run `cd backend` then `uv run python -m pixelpipe.texture_style <family> <tile.png>` for each proposed 128×128 albedo.
- Show the actual tile and 3×3 repeat for user approval before promoting a new or changed EchoGround tile. Only then update that file's entry in `game/ProjectSettings/EchoGroundApproved.sha256`. Never bulk-refresh hashes, lower gate thresholds or bypass the gate to make validation pass. Run ValidateAll through Unity CLI.

## 4. Frontend, Backend & Scratch Files
- **Frontend (`frontend/src`)**: See `frontend/AGENTS.md` and `CLAUDE.md` (use `components/layout.tsx`, `<ScrollHint>`, `useConfirm()`, `notify.*`, `npm run lint` / `npx tsc -b`).
- **Deleting (`backend/pixelpipe/`)**: User-created assets delete ONLY via `wb(pid).trash.discard(...)` (recycle bin).
- **Scratch Files**: Screenshots, comparisons, logs, and experiments go under `local/` (git-ignored), never into `Assets/` or `game/look`.
