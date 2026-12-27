#!/usr/bin/env bash
set -euo pipefail
export DOTNET_TieredCompilation=0
outdir="${1:-my-runs}"
mkdir -p "$outdir"
policies=(Concat Every Batch32 Once Delta Framework)
app="StreamLab/bin/Release/net10.0/StreamLab.dll"
for round in 1 2 3 4 5; do
    for i in 0 1 2 3 4 5; do
        mode="${policies[$(((i+round-1)%6))]}"
        dotnet "$app" --load "$mode" > "$outdir/$mode-$round.csv"
    done
done
