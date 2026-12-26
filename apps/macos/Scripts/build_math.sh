#!/bin/bash
# Sourced by build.sh. Verify the checkout, fonts and sources on every build.
fetch mgriebling/SwiftMath 1.8.1 404bdc709e43d0940e27969db0d98adc6ff39c4b
(cd .build/SwiftMath && shasum -a 256 --check --quiet ../../ThirdParty/SwiftMath/SHA256SUMS)
build_math() {
    local inputs=(Sources/Math/main.swift Sources/Glancy/MathRaster.swift)
    local digest path
    while read -r digest path; do
        if [[ $path == *.swift ]]; then inputs+=(".build/SwiftMath/$path"); fi
    done < ThirdParty/SwiftMath/SHA256SUMS
    "$swiftc" "${flags[@]}" "${inputs[@]}" -o "$work/GlancyMath"
    codesign --force --sign - "$work/GlancyMath"
}
