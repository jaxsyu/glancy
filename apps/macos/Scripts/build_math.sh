#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
repo=.build/SwiftMath
if [[ ! -d $repo ]]; then
    git clone --depth 1 --branch 1.8.1 https://github.com/mgriebling/SwiftMath.git "$repo"
fi
[[ $(git -C "$repo" rev-parse HEAD) == 404bdc709e43d0940e27969db0d98adc6ff39c4b ]] || exit 1
(cd "$repo" && shasum -a 256 --check --status ../../ThirdParty/SwiftMath/SHA256SUMS)
out=.build/release/GlancyMath
inputs=(Sources/Math/main.swift Sources/Glancy/MathRaster.swift)
while read -r digest path; do
    if [[ $path == *.swift ]]; then inputs+=("$repo/$path"); fi
done < ThirdParty/SwiftMath/SHA256SUMS
for input in "$0" "$repo/.git/HEAD" ThirdParty/SwiftMath/SHA256SUMS "${inputs[@]}"; do
    if [[ ! -f "$out" || "$input" -nt "$out" ]]; then
        swiftc -O -whole-module-optimization -module-cache-path .build/modules \
            -target "$(uname -m)-apple-macosx13.0" "${inputs[@]}" -o "$out"
        codesign --force --sign - "$out"
        break
    fi
done
codesign --verify --strict "$out"
