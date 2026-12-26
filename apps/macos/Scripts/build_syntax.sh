#!/bin/bash
# Sourced by build.sh. Check bundled inputs even on cache hits.
(cd ThirdParty/Prism && shasum -a 256 --check SHA256SUMS)
build_syntax() {
    {
        echo 'let prismSource = ####"""'
        cat ThirdParty/Prism/Prism.min.js Sources/Syntax/Tokenizer.js
        echo '"""####'
    } > "$work/Prism.swift"
    "$swiftc" "${flags[@]}" Sources/Syntax/main.swift "$work/Prism.swift" -o "$work/GlancySyntax"
    codesign --force --sign - "$work/GlancySyntax"
}
