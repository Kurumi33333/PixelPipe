# motionpack

Samples the pose-guide mocap (joints per frame) of the humanoid motions from the Quaternius Universal Animation Library (CC0)
into `backend/pixelpipe/imaging/data/<motion>_ual.json` (handbook §150, §165).

- `extract.py` — the motion list (library clip, frame count, loop) and the sampler; `python backend/scripts/motionpack/extract.py [motion ...]`
- `fk.py`, `glb.py` — forward kinematics over the library's glTF binary
- `guide_gifs.py` — renders the guides to `docs/pose_guides/`
- `x/` and `ual.zip` — the library itself (Godot Standard); not versioned. Download "Universal Animation Library [Standard]" from
  quaternius.com (CC0) and unzip it here so that `x/Animation Library[Standard]/Godot/AnimationLibrary_Godot_Standard.glb` exists.
