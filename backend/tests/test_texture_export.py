"""Texture exports are standalone assets and never replace game resources."""
import base64
import json
from types import SimpleNamespace

import pytest
from PIL import Image

from pixelpipe import api_tools


@pytest.fixture
def texture_project(tmp_path, monkeypatch):
    root = tmp_path / "project"
    source = root / "textures" / "brick"
    source.mkdir(parents=True)
    for kind, color in (("albedo", "red"), ("normal", "blue")):
        Image.new("RGB", (8, 8), color).save(source / f"{kind}.png")
    Image.new("RGB", (8, 8), "red").save(source / "source.png")
    (source / "meta.json").write_text(json.dumps({"id": "brick", "name": "brick"}), encoding="utf-8")
    game = tmp_path / "game" / "Assets" / "Resources" / "EchoGround"
    game.mkdir(parents=True)
    (game / "boulder_d.png").write_bytes(b"existing game resource")
    project = SimpleNamespace(root=root, cfg={"unity": {"project_root": str(tmp_path / "game")}})
    monkeypatch.setattr(api_tools, "wb", lambda pid: SimpleNamespace(p=project))
    return project, source, game


def test_export_uses_asset_name_and_keeps_previous_export(client, texture_project):
    project, source, game = texture_project
    base = "/api/projects/export_test/tools/textures"
    body = {"name": "rustic_moss_brick", "directory": "textures"}
    response = client.post(f"{base}/brick/export", json=body)
    assert response.status_code == 200, response.text
    first = response.json()
    assert first["directory"] == "exports/textures/rustic_moss_brick"
    assert len(first["written"]) == 2
    for kind, suffix in (("albedo", "d"), ("normal", "n")):
        target = project.root / first["directory"] / f"rustic_moss_brick_{suffix}.png"
        assert target.read_bytes() == (source / f"{kind}.png").read_bytes()
    old = (project.root / first["written"][0]).read_bytes()
    Image.new("RGB", (8, 8), "green").save(source / "albedo.png")
    second = client.post(f"{base}/brick/export", json=body).json()
    assert second["directory"].endswith("rustic_moss_brick_2")
    assert (project.root / first["written"][0]).read_bytes() == old
    assert (game / "boulder_d.png").read_bytes() == b"existing game resource"
    assert len(list(game.iterdir())) == 1
    meta = json.loads((source / "meta.json").read_text("utf-8"))
    assert meta["name"] == body["name"] and meta["exported_to"] == second["directory"]
    assert client.post(f"{base}/brick/import-to-game", json={"target_slot": "boulder"}).status_code == 404


def test_export_directory_cannot_point_to_game(client, texture_project):
    project, _, _ = texture_project
    project.cfg["texture_exports"] = [{"id": "bad", "label": "Bad", "path": "../game"}]
    response = client.post("/api/projects/export_test/tools/textures/brick/export",
                           json={"name": "brick", "directory": "bad"})
    assert response.status_code == 400
    assert not (project.root / "exports").exists()


def test_texture_list_and_ai_only_describe_assets(client, texture_project, monkeypatch):
    response = client.get("/api/projects/export_test/tools/textures")
    assert response.status_code == 200
    assert "game_slots" not in response.json() and "texture_targets" not in response.json()
    assert response.json()["export_directories"][0]["path"] == "exports/textures"
    prompts = []

    def classify(prompt, image):
        prompts.append(prompt)
        return {"category_en": "wall", "category_zh": "墙面", "candidates": [{"name_en": "wall_brick", "label_zh": "砖墙"}]}

    monkeypatch.setattr(api_tools, "_ask_codex_classify", classify)
    result = client.post("/api/projects/export_test/tools/textures/classify", json={"tid": "brick"})
    assert result.status_code == 200
    assert "recommended_target" not in api_tools._CLASSIFY_SCHEMA["properties"]
    assert "recommended_slot" not in api_tools._CLASSIFY_SCHEMA["properties"]
    assert "Unity" not in prompts[0] and "replace" not in prompts[0]


def test_pasted_source_is_listed_and_processing_keeps_same_asset(client, texture_project):
    _, source, _ = texture_project
    base = "/api/projects/export_test/tools/textures"
    data = base64.b64encode((source / "albedo.png").read_bytes()).decode()
    response = client.post(f"{base}/source", json={"name": "pasted", "data": data})
    assert response.status_code == 200, response.text
    pasted = response.json()
    assert pasted["has_albedo"] is True and pasted["has_normal"] is True
    for kind in ("albedo", "normal"):
        with Image.open(texture_project[0].root / "textures" / pasted["id"] / f"{kind}.png") as image:
            assert image.size == (128, 128)
    assert {item["id"] for item in client.get(base).json()["items"]} == {"brick", pasted["id"]}
    response = client.patch(f"{base}/{pasted['id']}/settings", json={
        "name": "adjusted", "contrast": 1.4, "hue": 30, "target_size": 64,
        "normal_strength": 3, "canvas_view": "grade",
    })
    assert response.status_code == 200, response.text
    stored = next(item for item in client.get(base).json()["items"] if item["id"] == pasted["id"])
    assert stored["contrast"] == 1.4 and stored["normal_strength"] == 3 and stored["canvas_view"] == "grade"
    response = client.post(f"{base}/pixelize", json={"name": stored["name"], "texture_id": pasted["id"], "data": data})
    assert response.status_code == 200, response.text
    assert response.json()["id"] == pasted["id"] and response.json()["has_albedo"] is True
    assert {item["id"] for item in client.get(base).json()["items"]} == {"brick", pasted["id"]}



def test_adjustments_bake_real_maps_and_export_repairs_stale_outputs(client, texture_project):
    project, source, _ = texture_project
    image = Image.new("RGB", (8, 8))
    image.putdata([(30 + x * 25, 40 + y * 20, 25) for y in range(8) for x in range(8)])
    image.save(source / "source.png")
    base = "/api/projects/export_test/tools/textures/brick"
    settings = {"name": "brick", "hue": 0, "normal_strength": 0.2, "seamless_edge": 0, "palette_colors": 0}
    first = client.patch(f"{base}/settings", json=settings)
    assert first.status_code == 200, first.text
    original_color = (source / "albedo.png").read_bytes()
    original_normal = (source / "normal.png").read_bytes()
    settings.update(hue=100, saturation=0.3, normal_strength=5)
    changed = client.patch(f"{base}/settings", json=settings)
    assert changed.status_code == 200, changed.text
    assert (source / "albedo.png").read_bytes() != original_color
    assert (source / "normal.png").read_bytes() != original_normal
    assert changed.json()["revision"] != first.json()["revision"]
    # Older versions saved parameters without rendering: export must repair that state.
    meta = json.loads((source / "meta.json").read_text("utf-8"))
    meta["saturation"] = 0
    (source / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    result = client.post(f"{base}/export", json={"name": "brick", "directory": "textures"})
    assert result.status_code == 200, result.text
    folder = project.root / result.json()["directory"]
    for kind, suffix in (("albedo", "d"), ("normal", "n")):
        assert (folder / f"brick_{suffix}.png").read_bytes() == (source / f"{kind}.png").read_bytes()
    with Image.open(folder / "brick_d.png") as exported:
        pixels = exported.tobytes()
        assert pixels[0::3] == pixels[1::3] == pixels[2::3]


def test_grading_pixelization_and_normal_are_independent(client, texture_project, monkeypatch):
    _, source, _ = texture_project
    image = Image.new("RGB", (8, 8))
    image.putdata([(30 + x * 25, 40 + y * 20, 25) for y in range(8) for x in range(8)])
    image.save(source / "source.png")
    base = "/api/projects/export_test/tools/textures/brick/settings"
    settings = {"name": "brick", "normal_strength": 0.2}
    assert client.patch(base, json=settings).status_code == 200
    original_normal = (source / "normal.png").read_bytes()
    original_base = (source / "pixel_base.png").read_bytes()
    original_base_time = (source / "pixel_base.png").stat().st_mtime_ns
    normal_time = (source / "normal.png").stat().st_mtime_ns
    calls = {"pixels": 0, "normal": 0, "grade": 0}
    quantize = Image.Image.quantize
    normal = api_tools._compute_normal_bytes
    grade = api_tools._apply_color_grading

    def counted_pixels(*args, **kwargs):
        calls["pixels"] += 1
        return quantize(*args, **kwargs)

    def counted_normal(*args, **kwargs):
        calls["normal"] += 1
        return normal(*args, **kwargs)

    def counted_grade(*args, **kwargs):
        calls["grade"] += 1
        return grade(*args, **kwargs)

    monkeypatch.setattr(Image.Image, "quantize", counted_pixels)
    monkeypatch.setattr(api_tools, "_compute_normal_bytes", counted_normal)
    monkeypatch.setattr(api_tools, "_apply_color_grading", counted_grade)
    settings.update(hue=90, contrast=1.4)
    assert client.patch(base, json=settings).status_code == 200
    assert calls == {"pixels": 0, "normal": 0, "grade": 1}
    assert (source / "pixel_base.png").read_bytes() == original_base
    assert (source / "pixel_base.png").stat().st_mtime_ns == original_base_time
    assert (source / "normal.png").read_bytes() == original_normal
    assert (source / "normal.png").stat().st_mtime_ns == normal_time
    color = (source / "albedo.png").read_bytes()
    color_time = (source / "albedo.png").stat().st_mtime_ns
    settings["normal_strength"] = 5
    assert client.patch(base, json=settings).status_code == 200
    assert calls == {"pixels": 0, "normal": 1, "grade": 1}
    assert (source / "albedo.png").read_bytes() == color
    assert (source / "albedo.png").stat().st_mtime_ns == color_time
    assert (source / "normal.png").read_bytes() != original_normal
    settings["palette_colors"] = 32
    assert client.patch(base, json=settings).status_code == 200
    assert calls == {"pixels": 1, "normal": 1, "grade": 2}


def test_existing_pixel_cache_without_revision_remains_previewable(client, texture_project, monkeypatch):
    _, source, _ = texture_project
    base = "/api/projects/export_test/tools/textures"
    assert client.patch(f"{base}/brick/settings", json={"name": "brick"}).status_code == 200
    meta = json.loads((source / "meta.json").read_text("utf-8"))
    meta["pixel_revision"] = None
    (source / "meta.json").write_text(json.dumps(meta), encoding="utf-8")
    image_bytes = (source / "pixel_base.png").read_bytes()

    def unexpected(*args, **kwargs):
        raise AssertionError("Reading an existing cache must not recompute the asset")

    monkeypatch.setattr(Image.Image, "quantize", unexpected)
    monkeypatch.setattr(api_tools, "_compute_normal_bytes", unexpected)
    listed = client.get(base).json()["items"]
    assert next(item for item in listed if item["id"] == "brick")["pixel_revision"]
    response = client.get(f"{base}/brick/file/pixel_base")
    assert response.status_code == 200 and response.content == image_bytes


def test_legacy_asset_without_pixel_cache_builds_it_for_preview(client, texture_project):
    _, source, _ = texture_project
    response = client.get("/api/projects/export_test/tools/textures/brick/file/pixel_base")
    assert response.status_code == 200
    assert (source / "pixel_base.png").is_file()


def test_content_zoom_changes_density_with_fixed_canvas_and_aligned_normals(client, texture_project, monkeypatch):
    project, source, _ = texture_project
    image = Image.new("RGB", (8, 8))
    image.putdata([(x * 30, y * 30, (x + y) * 15) for y in range(8) for x in range(8)])
    image.save(source / "source.png")
    base = "/api/projects/export_test/tools/textures/brick"
    settings = {"name": "brick", "palette_colors": 0, "seamless_edge": 0}
    assert client.patch(f"{base}/settings", json=settings).status_code == 200
    with Image.open(source / "albedo.png") as original:
        color_base = original.copy()
    with Image.open(source / "normal.png") as original:
        normal_base = original.copy()

    def unexpected(*args, **kwargs):
        raise AssertionError("Content zoom must reuse the pixel grid and normal map")

    monkeypatch.setattr(Image.Image, "quantize", unexpected)
    monkeypatch.setattr(api_tools, "_compute_normal_bytes", unexpected)
    for scale in (0.5, 2.0, 1.0):
        settings["content_scale"] = scale
        response = client.patch(f"{base}/settings", json=settings)
        assert response.status_code == 200, response.text
        assert response.json()["target_size"] == 128 and response.json()["content_scale"] == scale
        for kind, source_image in (("albedo", color_base), ("normal", normal_base)):
            with Image.open(source / f"{kind}.png") as result:
                assert result.size == (128, 128)
                if scale == 2:
                    expected = source_image.crop((32, 32, 96, 96)).resize((128, 128), Image.Resampling.NEAREST)
                    assert result.tobytes() == expected.tobytes()
                elif scale == 0.5:
                    assert result.crop((0, 0, 64, 128)).tobytes() == result.crop((64, 0, 128, 128)).tobytes()
                    assert result.crop((0, 0, 128, 64)).tobytes() == result.crop((0, 64, 128, 128)).tobytes()
                else:
                    assert result.tobytes() == source_image.tobytes()
    settings["content_scale"] = 2.0
    assert client.patch(f"{base}/settings", json=settings).status_code == 200
    result = client.post(f"{base}/export", json={"name": "brick", "directory": "textures"})
    assert result.status_code == 200, result.text
    for filename in result.json()["written"]:
        with Image.open(project.root / filename) as image:
            assert image.size == (128, 128)
            original = normal_base if filename.endswith("_n.png") else color_base
            expected = original.crop((32, 32, 96, 96)).resize((128, 128), Image.Resampling.NEAREST)
            assert image.tobytes() == expected.tobytes()
