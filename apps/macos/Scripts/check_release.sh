#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
app=out/Glancy.app
release=$app/Contents/MacOS/Glancy
bench=out/GlancyBench.app/Contents/MacOS/Glancy
fail() { echo "Release verification failed: $*" >&2; exit 1; }

/usr/bin/python3 -B Scripts/build_version.py --check

# Compare against sources, not objects left in the build directory.
sources=(.build/swift-cmark/{src,extensions}/*.c .build/swift-markdown/Sources/CAtomic/*.c)
objects=("${sources[@]##*/}")
expected=$(printf '%s\n' "${objects[@]/%.c/.o}" Markdown.o ReaderCore.o | LC_ALL=C sort)
actual=$(ar -t .build/release/libReader.a | sed '/^__\.SYMDEF/d' | LC_ALL=C sort)
[[ $actual == "$expected" ]] || fail "unexpected libReader.a members"

# Neither a valid signature nor agreement between two bundles rules out
# an obsolete file shared by both. Check the complete payload as well.
for bundle in out/Glancy{,Bench}.app; do
    [[ -z $(find "$bundle" -type l -print) ]] || fail "symlink in $bundle"
    # Host, plist, signature, three helpers, six notices and two font files.
    [[ $(find "$bundle" -type f | wc -l) -eq 14 ]] || fail "unexpected files in $bundle"
    for helper in GlancySyntax GlancyDiagram GlancyMath; do
        [[ -x $bundle/Contents/Helpers/$helper ]] || fail "missing $helper in $bundle"
        codesign --verify --strict "$bundle/Contents/Helpers/$helper"
    done
    record=.build/release/$(basename "$bundle" .app).build-info
    (cd "$bundle/Contents" && shasum -a 256 MacOS/Glancy Helpers/Glancy*) |
        cmp -s - <(tail -n 4 "$record") || fail "executable hashes differ from $record"
done
bench_plist=out/GlancyBench.app/Contents/Info.plist
[[ $(plutil -extract CFBundleIdentifier raw "$bench_plist") == org.glancy.reader.bench ]] || fail "Bench ID"
for key in CFBundleDocumentTypes UTImportedTypeDeclarations; do
    if plutil -extract "$key" xml1 -o - "$bench_plist" >/dev/null 2>&1; then fail "Bench declares $key"; fi
done

plutil -lint "$app/Contents/Info.plist"
cmp Info.plist "$app/Contents/Info.plist"
[[ -x $release ]] || fail "missing executable: $release"
for resource in LICENSE.txt NOTICE.txt COPYING SwiftMath-LICENSE.txt Prism-LICENSE.txt Mermaid-LICENSE.txt; do
    [[ -s $app/Contents/Resources/$resource ]] || fail "missing or empty $resource"
done
cmp ThirdParty/Mermaid/Mermaid-LICENSE.txt "$app/Contents/Resources/Mermaid-LICENSE.txt"
cmp ThirdParty/Prism/Prism-LICENSE.txt "$app/Contents/Resources/Prism-LICENSE.txt"
for file in .build/swift-markdown/{LICENSE,NOTICE}.txt .build/swift-cmark/COPYING; do
    cmp "$file" "$app/Contents/Resources/${file##*/}"
done
cat ThirdParty/SwiftMath/README.md .build/SwiftMath/LICENSE \
    .build/SwiftMath/Sources/SwiftMath/mathFonts.bundle/{LICENSE,GUST-FONT-LICENSE.txt} |
    cmp - "$app/Contents/Resources/SwiftMath-LICENSE.txt"
diff -r "$app/Contents/Resources" out/GlancyBench.app/Contents/Resources
fonts="$app/Contents/Resources/mathFonts.bundle"
[[ $(find "$fonts" -type f | wc -l) -eq 2 ]] || fail "unexpected math fonts"
for file in latinmodern-math.otf latinmodern-math.plist; do
    cmp ".build/SwiftMath/Sources/SwiftMath/mathFonts.bundle/$file" "$fonts/$file"
done
cmp "$app/Contents/Helpers/GlancyMath" out/GlancyBench.app/Contents/Helpers/GlancyMath
cmp "$app/Contents/Helpers/GlancyDiagram" out/GlancyBench.app/Contents/Helpers/GlancyDiagram
cmp "$app/Contents/Helpers/GlancySyntax" out/GlancyBench.app/Contents/Helpers/GlancySyntax
codesign --verify --strict --deep out/GlancyBench.app
codesign --verify --strict --deep "$app"
codesign --verify --strict --verbose=2 "$app"
codesign -dv "$app" 2>&1 | grep -Fx 'Signature=adhoc' || fail "expected ad hoc signature"

# Require positive matches in Bench so a broken detector cannot silently pass.
symbols=$(nm "$bench")
markers=$(strings "$bench")
for symbol in ScrollProbe TrackpadProbe CGEventTapCreateForPid BenchImageProtocol Glancy5Probe CGWindowListCreateImage CGEventCreateScrollWheelEvent2 ImageReadGate BenchRecentDocuments syntaxInspection diagramInspection mathInspection htmlInspection tableInspection; do
    [[ $symbols == *"$symbol"* ]] || fail "Bench missing $symbol"
done
[[ $symbols != *SecKeychainCopyDefault* ]] || fail "default Keychain access in Bench"
[[ $symbols != *SecItemCopyMatching* && $symbols != *SecItemAdd* ]] || fail "Keychain item access in Bench"
[[ $markers == *GLANCY_BENCH_DIR* ]] || fail "Bench missing GLANCY_BENCH_DIR"
[[ $markers == *GLANCY_SCROLL_DETAIL* && $markers == *GLANCY_SCROLL_MARGIN* ]] || fail "Bench missing scroll diagnostics"
[[ $markers == *GLANCY_SCROLL_READING* ]] || fail "Bench missing continuous reading workload"
[[ $symbols == *trackedLines* && $symbols == *simulateContrast* ]] || fail "Bench missing decoration test probe"
[[ $symbols == *resizeSamples* ]] || fail "Bench missing live resize timing"
[[ $markers != *noteNewRecentDocumentURL:* && $markers != *clearRecentDocuments:* ]] || fail "system recents in Bench"
symbols=$(nm "$release")
markers=$(strings "$release")
[[ $symbols != *CGEventTapCreateForPid* && $symbols != *TrackpadProbe* && $markers != *GLANCY_BENCH_TRACKPAD* ]] || fail "trackpad measurement"
[[ $symbols != *ScrollProbe* && $markers != *GLANCY_SCROLL* ]] || fail "scroll timings or chapter click probe"
[[ $symbols != *Glancy5Probe* && $symbols != *CGWindowListCreateImage* ]] || fail "probe or screenshot symbol"
[[ $symbols != *CGEventCreateScrollWheelEvent2* ]] || fail "synthetic scroll input in Release"
[[ $symbols == *SecKeychainCopyDefault* ]] || fail "missing reading position Keychain access"
[[ $symbols == *SecItemCopyMatching* && $symbols == *SecItemAdd* ]] || fail "missing reading position Keychain operations"
[[ $symbols != *SecItemUpdate* && $symbols != *SecItemDelete* ]] || fail "unexpected Keychain item change"
[[ $symbols != *diagramInspection* ]] || fail "diagram test probe"
[[ $symbols != *htmlInspection* ]] || fail "HTML test probe"
[[ $symbols != *tableInspection* ]] || fail "table test probe"
[[ $symbols != *trackedLines* && $symbols != *simulateContrast* ]] || fail "decoration test probe"
[[ $symbols != *resizeSamples* && $symbols != *CGEventCreateMouseEvent* ]] || fail "live resize test probe"
[[ $symbols != *mathInspection* ]] || fail "math test probe"
[[ $symbols != *syntaxInspection* && $symbols != *geometryPreserved* ]] || fail "syntax test probe"
[[ $markers != *GLANCY_BENCH* && $markers != *GLANCY_TRACE* ]] || fail "test environment switch"
[[ $symbols != *ImageReadGate* && $markers != *slow.png* ]] || fail "image read gate"
[[ $symbols != *BenchImageProtocol* && $markers != *dummyimage.com* && $markers != *deny-image* ]] || fail "image test transport"
[[ $symbols != *BenchRecentDocuments* ]] || fail "test recent documents"
[[ $markers == *noteNewRecentDocumentURL:* && $markers == *clearRecentDocuments:* ]] || fail "missing AppKit recents"
