#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
fail() { echo "Release verification failed: $*" >&2; exit 1; }

products=out
records=.build/release
if [[ $# == 2 && $1 == --staged && -d $2 ]]; then
    products=$2
    records=$2
elif [[ $# != 0 ]]; then
    fail "usage: $0 [--staged directory]"
fi
app=$products/Glancy.app
/usr/bin/python3 -B Scripts/check_bundle.py "$app"
/usr/bin/python3 -B Scripts/check_bundle.py --bench "$products"/GlancyBench.app
/usr/bin/python3 -B Scripts/build_version.py --check "$products" "$records"

# Compare against sources, not objects left in the build directory.
sources=(.build/swift-cmark/{src,extensions}/*.c .build/swift-markdown/Sources/CAtomic/*.c)
objects=("${sources[@]##*/}")
expected=$(printf '%s\n' "${objects[@]/%.c/.o}" Markdown.o ReaderCore.o | LC_ALL=C sort)
actual=$(ar -t "$records/libReader.a" | sed '/^__\.SYMDEF/d' | LC_ALL=C sort)
[[ $actual == "$expected" ]] || fail "unexpected libReader.a members"

for bundle in "$products"/Glancy{,Bench}.app; do
    record=$records/$(basename "$bundle" .app).build-info
    binaries=(MacOS/Glancy Helpers/GlancyDiagram Helpers/GlancyMath Helpers/GlancySyntax)
    if [[ $bundle == "$app" ]]; then
        preview=PlugIns/GlancyPreview.appex/Contents
        binaries+=("$preview/MacOS/GlancyPreview" "$preview/XPCServices/GlancyPreviewEngine.xpc/Contents/MacOS/GlancyPreviewEngine"
                   "$preview/XPCServices/GlancyPreviewWebImages.xpc/Contents/MacOS/GlancyPreviewWebImages")
    fi
    (cd "$bundle/Contents" && shasum -a 256 "${binaries[@]}") |
        cmp -s - <(tail -n "${#binaries[@]}" "$record") || fail "executable hashes differ from $record"
done

cmp Info.plist "$app/Contents/Info.plist"
for language in en zh-Hans; do
    cmp "Preview/$language.lproj/Localizable.strings" \
        "$app/Contents/PlugIns/GlancyPreview.appex/Contents/Resources/$language.lproj/Localizable.strings"
done
for file in Resources/Glancy.icns Resources/{en,zh-Hans}.lproj/Localizable.strings; do
    cmp "$file" "$app/Contents/$file"
done
cmp ../../LICENSE "$app/Contents/Resources/Glancy-LICENSE.txt"
cmp ThirdParty/Mermaid/Mermaid-LICENSE.txt "$app/Contents/Resources/Mermaid-LICENSE.txt"
cmp ThirdParty/Prism/Prism-LICENSE.txt "$app/Contents/Resources/Prism-LICENSE.txt"
for file in .build/swift-markdown/{LICENSE,NOTICE}.txt .build/swift-cmark/COPYING; do
    cmp "$file" "$app/Contents/Resources/${file##*/}"
done
cat ThirdParty/SwiftMath/README.md .build/SwiftMath/LICENSE \
    .build/SwiftMath/Sources/SwiftMath/mathFonts.bundle/{LICENSE,GUST-FONT-LICENSE.txt} |
    cmp - "$app/Contents/Resources/SwiftMath-LICENSE.txt"
diff -r "$app/Contents/Resources" "$products"/GlancyBench.app/Contents/Resources
fonts="$app/Contents/Resources/mathFonts.bundle"
for file in latinmodern-math.otf latinmodern-math.plist; do
    cmp ".build/SwiftMath/Sources/SwiftMath/mathFonts.bundle/$file" "$fonts/$file"
    cmp "$fonts/$file" "$app/Contents/$preview/XPCServices/GlancyPreviewEngine.xpc/Contents/Resources/mathFonts.bundle/$file"
done
diff -r "$app/Contents/Helpers" "$products"/GlancyBench.app/Contents/Helpers
