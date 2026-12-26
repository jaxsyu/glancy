#!/bin/bash
# Sourced by build.sh. Check bundled inputs even on cache hits.
(cd ThirdParty/Mermaid && shasum -a 256 --check SHA256SUMS)
build_diagram() {
    {
        echo 'let mermaidSource = ####"""'
        cat ThirdParty/Mermaid/Mermaid.min.js
        echo '"""####'
    } > "$work/Mermaid.swift"
    "$swiftc" "${flags[@]}" Sources/Diagram/main.swift "$work/Mermaid.swift" -o "$work/GlancyDiagram"
    codesign --force --sign - "$work/GlancyDiagram"
}
