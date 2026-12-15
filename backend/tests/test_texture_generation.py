from types import SimpleNamespace

import pytest
from PIL import Image

from pixelpipe import api_texture_generation as api, api_tools, texture_generation as drafts

BASE = "/api/projects/test/tools/texture-drafts"


@pytest.fixture
def studio(tmp_path, monkeypatch):
    project = SimpleNamespace(cfg={}, root=tmp_path, runs_dir=tmp_path / "runs", gen={"timeout_s": 600})
    queued = []
    workbench = SimpleNamespace(p=project, _enqueue_jobs=lambda kind, ids, video: queued.append((kind, ids, video)))
    for module in (api, api_tools):
        monkeypatch.setattr(module, "wb", lambda _: workbench)
    monkeypatch.setattr(api.codex, "preflight", lambda engine: engine)
    monkeypatch.setattr(api, "_check_flow_cooldown", lambda _: None)
    return project, queued


@pytest.mark.parametrize("engine", ["codex", "flow"])
def test_review_before_import(client, studio, monkeypatch, engine):
    project, queued = studio

    def draw(purpose, prompt, refs, folder, timeout):
        assert purpose == "image.texture" and timeout == 600
        assert "128 x 128" in prompt and "wet grass" in prompt
        assert len(refs) == 2 and refs[0].name == "grass_d.png"
        with Image.open(refs[0]) as src:
            src.resize((512, 512)).save(folder / "raw_1.png")

    def flow(refs, prompt, out, callback, **kwargs):
        assert kwargs["square"] and kwargs["count"] == 1
        assert kwargs["options"].model == "Nano Banana 3"
        draw("image.texture", prompt.read_text(encoding="utf8"), refs, out.parent, 600)

    monkeypatch.setattr(drafts.codex, "draw", draw)
    monkeypatch.setattr(drafts.videojob, "run_flow_images", flow)
    body = {"name": "wet_grass", "detail": "wet grass", "family": "grass"}
    if engine == "flow":
        body["engine"] = engine
    job = client.post(BASE, json=body).json()
    jid = job["id"]
    url = f"{BASE}/{jid}"
    assert queued == [("texture", [jid], engine == "flow")]
    assert client.post(url + "/approve").status_code == 409
    drafts.run_texture(project, jid)
    result = client.get(BASE).json()["items"][0]
    assert result["status"] == "review", result.get("error")
    assert not (project.root / "textures").exists()
    preview = client.get(url + "/preview").content
    approved = client.post(url + "/approve").json()
    tid = approved["id"]
    assert client.post(url + "/approve").json()["id"] == tid
    assert not client.get(BASE).json()["items"]
    folder = project.root / "textures" / tid
    assert (folder / "albedo.png").read_bytes() == preview
    assert Image.open(folder / "source.png").size == (512, 512)
    assert Image.open(folder / "normal.png").size == (128, 128)
    assert client.get(url).json()["texture_id"] == tid
    assert approved["ground_family"] == "grass"
    Image.new("RGB", (128, 128), "grey").save(folder / "albedo.png")
    export = client.post(f"/api/projects/test/tools/textures/{tid}/export",
                         json={"name": "wet_grass", "directory": "textures"})
    assert export.status_code == 400
    assert not (project.root / "exports").exists()


def test_failure_and_rejection(client, studio, monkeypatch):
    project, _ = studio

    def draw(purpose, prompt, refs, folder, timeout):
        Image.new("RGB", (128, 96)).save(folder / "raw_1.png")

    monkeypatch.setattr(drafts.codex, "draw", draw)
    body = {"name": "dirt", "detail": "dry", "family": "soil"}
    jid = client.post(BASE, json=body).json()["id"]
    drafts.run_texture(project, jid)
    assert client.get(BASE).json()["items"][0]["status"] == "failed"
    assert client.post(f"{BASE}/{jid}/reject").is_success
    assert client.post(f"{BASE}/{jid}/approve").status_code == 409
    assert not (project.root / "textures").exists()
    assert client.post(BASE, json={**body, "family": "../other"}).status_code == 400


def test_flow_square_is_opt_in(monkeypatch, tmp_path):
    monkeypatch.setattr(drafts.videojob, "_run_real_job", lambda args, *a, **kw: args)
    def args(**kwargs):
        return drafts.videojob.run_flow_images([], tmp_path / "prompt.md", tmp_path / "raw_1.png",
                                               lambda *_: None, **kwargs)
    assert "--square-image" in args(square=True)
    assert "--square-image" not in args()


def test_ground_baseline_and_removed_family(client, studio):
    from pixelpipe.texture_style import approved_reference, check_tile
    for path in drafts.GROUND.glob("*_d.png"):
        approved_reference(path)
        family = "grass" if path.stem.startswith(("grass", "soil", "moss")) else "stone"
        with Image.open(path) as tile:
            check_tile(tile, family)
    assert "dirt" not in client.get(BASE).json()["families"]
    assert client.get(BASE + "/reference/dirt").status_code == 404


def test_reject_macro_shading_at_generation_and_on_old_drafts(client, studio, monkeypatch):
    from pixelpipe.texture_style import check_tile
    project, _ = studio
    # Same dimensions and palette budget as an accepted tile, broad baked light.
    tile = Image.open(drafts.GROUND / "soil_earthy_mottled_d.png").convert("RGB")
    tile.paste(tile.crop((0, 0, 64, 128)).point(lambda x: x + 75), (0, 0))
    tile = tile.quantize(64).convert("RGB")
    for family in drafts.FAMILIES:
        with pytest.raises(ValueError, match="大块明暗"):
            check_tile(tile, family)
    def draw(purpose, prompt, refs, folder, timeout):
        tile.save(folder / "raw_1.png")
    monkeypatch.setattr(drafts.codex, "draw", draw)
    jid = client.post(BASE, json={"name": "soil", "detail": "dark", "family": "soil"}).json()["id"]
    drafts.run_texture(project, jid)
    folder = drafts.directory(project, jid)
    job = drafts.read(folder)
    assert job["status"] == "failed" and "大块明暗" in job["error"]
    drafts.save(folder, {**job, "status": "review", "source": "raw_1.png"})
    assert client.post(f"{BASE}/{jid}/approve").status_code == 400
    assert not (project.root / "textures").exists()
