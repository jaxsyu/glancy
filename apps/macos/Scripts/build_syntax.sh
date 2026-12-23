#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
(cd ThirdParty/Prism && shasum -a 256 --check SHA256SUMS)
# Compile the fixed scripts into the signed helper. No runtime script lookup.
{
    echo 'let prismSource = ####"""'
    cat ThirdParty/Prism/Prism.min.js Sources/Syntax/Tokenizer.js
    echo '"""####'
} > .build/release/Prism.swift
swiftc -O -whole-module-optimization -module-cache-path .build/modules \
    -target "$(uname -m)-apple-macosx13.0" Sources/Syntax/main.swift .build/release/Prism.swift \
    -o .build/release/GlancySyntax
codesign --force --sign - .build/release/GlancySyntax
