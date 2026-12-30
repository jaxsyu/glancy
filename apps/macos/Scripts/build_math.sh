#!/bin/bash
# Sourced by build.sh. Verify the checkout, fonts and sources on every build.
fetch mgriebling/SwiftMath 1.8.1 404bdc709e43d0940e27969db0d98adc6ff39c4b
(cd .build/SwiftMath && shasum -a 256 --check --quiet ../../ThirdParty/SwiftMath/SHA256SUMS)
build_math() {
    local inputs=(Sources/Math/Typeset.swift Sources/Glancy/MathRaster.swift)
    local digest path
    while read -r digest path; do
        if [[ $path == *.swift ]]; then inputs+=(".build/SwiftMath/$path"); fi
    done < ThirdParty/SwiftMath/SHA256SUMS
    "$swiftc" "${flags[@]}" Sources/Math/main.swift "${inputs[@]}" -o "$work/GlancyMath"
    # Compile the exact same verified literals and type setter into the
    # extension's sandboxed, application-scoped service. No runtime downloads.
    "$swiftc" "${flags[@]}" Sources/PreviewEngine/*.swift "$work"/{Prism,Mermaid}.swift \
        "${inputs[@]}" -o "$work/GlancyPreviewEngine"
}
