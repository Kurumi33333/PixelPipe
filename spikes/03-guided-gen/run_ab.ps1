# Spike 1c: run the three A/B groups sequentially (one codex exec call each).
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
python make_prompts.py
python run_codex.py prompts_1c\a_none.md --tag a_none --timeout 300
python run_codex.py prompts_1c\b_anchor.md --image guides\anchor.png --tag b_anchor --timeout 300
python run_codex.py prompts_1c\c_anchor_guide.md --image guides\anchor.png --image guides\guide_small.png --tag c_anchor_guide --timeout 300
