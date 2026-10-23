# Spike 1d: draw N candidates with the simple prompt + identity anchor, one codex call each.
param([int]$N = 4, [switch]$NoAnchor, [switch]$Bible, [switch]$Fuzzy, [string]$Tag = "")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
for ($i = 1; $i -le $N; $i++) {
    if ($Fuzzy) {
        $t = if ($Tag) { "$Tag$i" } else { "fuzzy$i" }
        python run_codex.py prompts_1e\walk_s_fuzzy.md --tag $t --timeout 300
    } elseif ($Bible) {
        python run_codex.py prompts_1e\walk_s_bible.md --tag "bible$i" --timeout 300
    } elseif ($NoAnchor) {
        python run_codex.py prompts_1d\simple_noanchor.md --tag "noanchor$i" --timeout 300
    } else {
        python run_codex.py prompts_1d\simple_anchor.md --image guides\anchor.png --tag "gacha$i" --timeout 300
    }
}
