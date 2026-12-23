#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
(cd ThirdParty/Mermaid && shasum -a 256 --check SHA256SUMS)
out=.build/release/GlancyDiagram
if [[ $out -nt ThirdParty/Mermaid/Mermaid.min.js && $out -nt Sources/Diagram/main.swift && $out -nt $0 ]]; then
    codesign --verify --strict "$out"
    exit 0
fi
{
    echo 'let mermaidSource = ####"""'
    cat ThirdParty/Mermaid/Mermaid.min.js
    echo '"""####'
} > .build/release/Mermaid.swift
swiftc -O -whole-module-optimization -module-cache-path .build/modules \
    -target "$(uname -m)-apple-macosx13.0" Sources/Diagram/main.swift .build/release/Mermaid.swift \
    -o "$out"
codesign --force --sign - "$out"
