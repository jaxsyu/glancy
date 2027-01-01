#!/bin/bash
# CLT 14 can compile Swift but its SwiftPM requires Xcode's PlatformPath.
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
name=Glancy
clean=0
archive=0
for arg in "$@"; do
    case "$arg" in
        --bench) name=GlancyBench ;;
        --clean) clean=1 ;;
        --archive) archive=1; clean=1 ;;
        *) echo "Usage: $0 [--clean] [--bench | --archive]" >&2; exit 2 ;;
    esac
done

fail() { echo "Build failed: $*" >&2; exit 1; }
[[ $archive == 0 || $name == Glancy ]] || fail "--archive cannot be combined with --bench"
release=$root/.build/release
modules=$release/GlancyModuleCache
dest=$root/out/$name.app
info=$release/$name.build-info
for dir in .build out .build/.build.lock; do
    [[ ! -L $dir ]] || fail "unexpected symlink: $dir"
done
mkdir -p .build out
exec 9>>.build/.build.lock
/usr/bin/lockf -t 0 9 || fail "another build is running"
if [[ $archive == 1 ]]; then
    [[ ! -L out/archives && ( ! -e out/archives || -d out/archives ) ]] || fail "unexpected out/archives"
else
    for dir in "$release" "$modules" "$dest"; do
        [[ ! -L $dir ]] || fail "unexpected symlink: $dir"
    done
    mkdir -p "$release"
    [[ ! -L $info && ( ! -e $info || -f $info ) ]] || fail "unexpected build record: $info"
fi
version_fields=$(/usr/bin/python3 -B Scripts/build_version.py Info.plist)
revision=unknown
# An unpacked source tree can sit inside an unrelated Git checkout.
if git ls-files --error-unmatch -- Info.plist >/dev/null 2>&1; then
    revision=$(git rev-parse --verify 'HEAD^{commit}' 2>/dev/null) || revision=unknown
fi
work=$(mktemp -d "$root/.build/.build.XXXXXX")
cleanup() {
    if [[ $? -ne 0 && -e $work/.publishing ]]; then
        echo "Check interrupted publication: $work" >&2
    else
        rm -rf "$work"
    fi
}
trap cleanup EXIT
if [[ $archive == 1 ]]; then
    modules=$work/GlancyModuleCache
    mkdir "$work/tmp"
    export TMPDIR="$work/tmp/" CLANG_MODULE_CACHE_PATH="$modules"
fi

fetch() {
    local repo=$1 version=$2 commit=$3 dir=.build/${1##*/}
    if [[ ! -e $dir ]]; then
        git clone --branch "$version" --depth 1 "https://github.com/$repo.git" "$dir"
    fi
    [[ ! -L $dir && -d $dir/.git && $(git -C "$dir" rev-parse HEAD) == "$commit" ]] ||
        fail "unexpected $dir revision (expected $commit)"
    # Globs and header lookup can also see untracked and ignored files.
    local changes
    changes=$(git -C "$dir" status --porcelain --ignored --untracked-files=all)
    [[ -z $changes ]] || fail "modified dependency, inspect $dir before rebuilding"
    echo "$repo $version $commit" >> "$work/inputs"
}
fetch swiftlang/swift-markdown 0.3.0 e4f95e2dc23097a1a9a1dfdfe3fe3ee44de77378
fetch swiftlang/swift-cmark 0.3.0 f218e5d7691f78b55bfa39b367763f4612486c35
source Scripts/build_syntax.sh
source Scripts/build_diagram.sh
source Scripts/build_math.sh

# Avoid implicit headers, libraries and compiler overrides from the shell.
unset CPATH C_INCLUDE_PATH CPLUS_INCLUDE_PATH OBJC_INCLUDE_PATH OBJCPLUS_INCLUDE_PATH LIBRARY_PATH CCC_OVERRIDE_OPTIONS
swiftc=$(xcrun --sdk macosx --find swiftc)
clang=$(xcrun --sdk macosx --find clang)
ar=$(xcrun --sdk macosx --find ar)
SDKROOT=$(xcrun --sdk macosx --show-sdk-path)
MACOSX_DEPLOYMENT_TARGET=$(plutil -extract LSMinimumSystemVersion raw Info.plist)
export SDKROOT MACOSX_DEPLOYMENT_TARGET
target="$(uname -m)-apple-macosx$MACOSX_DEPLOYMENT_TARGET"
flags=(-target "$target" -sdk "$SDKROOT" -O -whole-module-optimization -module-cache-path "$modules")
md=../swift-markdown/Sources
cm=../swift-cmark
cflags=(-target "$target" -isysroot "$SDKROOT" -O3 -DNDEBUG -I"$cm/src/include" -I"$cm/extensions/include")
if [[ $archive == 1 ]]; then
    flags+=(-gline-tables-only)
    cflags+=(-gline-tables-only)
fi
(
    echo "$swiftc"
    "$swiftc" --version 2>&1
    echo "$clang"
    "$clang" --version
    echo "$ar"
    printf 'macOS SDK: '
    xcrun --sdk macosx --show-sdk-version
    printf 'SDK build: '
    xcrun --sdk macosx --show-sdk-build-version
    # Bash 3.2 can escape individual bytes of a UTF-8 path in a mixed locale.
    export LC_ALL=C
    printf 'Swift flags: '
    printf '%q ' "${flags[@]}"
    printf '\nC flags: '
    printf '%q ' "${cflags[@]}"
    printf '\n'
    head -n 1 ThirdParty/Prism/README.md
    head -n 1 ThirdParty/Mermaid/README.md
    shasum -a 256 Scripts/build{,_syntax,_diagram,_math}.sh ThirdParty/{Prism,Mermaid,SwiftMath}/SHA256SUMS \
        Sources/Syntax/{main.swift,Tokenizer.js} Sources/Diagram/main.swift Sources/Math/*.swift \
        Sources/Glancy/MathRaster.swift Sources/PreviewEngine/*.swift
) >> "$work/inputs"

# Only the dependencies and signed helpers are shared. Always compile the
# host and ReaderCore in an empty directory, at the same depth as release.
cd "$work"
sources=("$cm"/{src,extensions}/*.c "$md"/CAtomic/*.c)
objects=("${sources[@]##*/}")
objects=("${objects[@]/%.c/.o}")
helpers=(GlancySyntax GlancyDiagram GlancyMath)
helpers_executable() {
    local helper
    for helper in "${helpers[@]}"; do
        [[ ! -L $1/$helper && -f $1/$helper && -x $1/$helper ]] || return 1
    done
}
cached=("${objects[@]}" Markdown.{o,swiftmodule,swiftdoc,swiftsourceinfo} "${helpers[@]}" GlancyPreviewEngine)
if [[ $clean == 0 ]] && cmp -s inputs "$modules/inputs" && helpers_executable "$release" &&
    (cd "$release" && shasum -a 256 "${cached[@]}" | cmp -s - outputs); then
    echo "Reusing Markdown, cmark and helpers"
    (cd "$release" && cp -p "${cached[@]}" "$work/")
else
    echo "Building Markdown, cmark and helpers"
    # The receipt lives with its module cache. A failed rebuild cannot
    # leave a new toolchain's modules under an old receipt.
    if [[ -d $modules ]]; then
        [[ -f $modules/.glancy ]] || fail "unrecognized module cache: $modules"
        mv "$modules" "$work/old-modules"
    fi
    mkdir "$modules"
    touch "$modules/.glancy"
    (cd "$root"; build_syntax; build_diagram; build_math)
    for helper in "${helpers[@]}" GlancyPreviewEngine; do
        if [[ $archive == 1 ]]; then xcrun strip -S "$helper"; fi
        codesign --force --sign - "$helper"
    done
    "$clang" "${cflags[@]}" -c "${sources[@]}"
fi
for helper in "${helpers[@]}" GlancyPreviewEngine; do codesign --verify --strict "$helper"; done
cat > module.modulemap <<EOF
module cmark_gfm_extensions { header "$cm/extensions/include/cmark-gfm-core-extensions.h" export * }
module CAtomic { header "$md/CAtomic/include/CAtomic.h" export * }
EOF
flags+=(-I . -I "$cm/src/include")
if [[ ! -f Markdown.o ]]; then
    find "$md/Markdown" -name '*.swift' -print0 | LC_ALL=C sort -z |
        xargs -0 "$swiftc" "${flags[@]}" -module-name Markdown -parse-as-library -emit-module -emit-object -o Markdown.o
fi
shasum -a 256 "${cached[@]}" > outputs
"$swiftc" "${flags[@]}" -module-name ReaderCore -parse-as-library -emit-module -emit-object "$root"/Sources/ReaderCore/*.swift -o ReaderCore.o
"$ar" rcs libReader.a "${objects[@]}" Markdown.o ReaderCore.o
# Swift 5.8 treats a bare .a as source. Only the fresh archive is here.
"$swiftc" "${flags[@]}" "$root"/Tests/Checks/*.swift -L . -lReader -o Checks
# swiftc runs dsymutil at link time. Strip only the debug map before signing,
# retaining the symbols used by the Release/Bench isolation checks.
build_app() (
    name=$1
    app=$work/$name.app
    if [[ $name == GlancyBench ]]; then
        flags+=(-D GLANCY_BENCH)
    fi
    "$swiftc" "${flags[@]}" -module-name Glancy "$root"/Sources/Glancy/*.swift -L . -lReader -o "$name"

    mkdir -p "$app/Contents/"{MacOS,Resources,Helpers}
    cp "${helpers[@]}" "$app/Contents/Helpers/"
    cp "$root/ThirdParty/Mermaid/Mermaid-LICENSE.txt" "$app/Contents/Resources/"
    cp "$root/ThirdParty/Prism/Prism-LICENSE.txt" "$app/Contents/Resources/"
    fonts=../SwiftMath/Sources/SwiftMath/mathFonts.bundle
    resources="$app/Contents/Resources"
    cp "$root/Resources/Glancy.icns" "$resources/"
    for language in en zh-Hans; do
        mkdir "$resources/$language.lproj"
        cp "$root/Resources/$language.lproj/Localizable.strings" "$resources/$language.lproj/"
    done
    cp "$root/../../LICENSE" "$resources/Glancy-LICENSE.txt"
    mkdir -p "$resources/mathFonts.bundle"
    cp "$fonts"/latinmodern-math.{otf,plist} "$resources/mathFonts.bundle/"
    cat "$root/ThirdParty/SwiftMath/README.md" ../SwiftMath/LICENSE "$fonts"/{LICENSE,GUST-FONT-LICENSE.txt} \
        > "$resources/SwiftMath-LICENSE.txt"
    cp "$name" "$app/Contents/MacOS/Glancy"
    if [[ $archive == 1 ]]; then xcrun strip -S "$app/Contents/MacOS/Glancy"; fi
    cp "$root/Info.plist" "$app/Contents/"
    binaries=(MacOS/Glancy Helpers/GlancyDiagram Helpers/GlancyMath Helpers/GlancySyntax)
    if [[ $name == GlancyBench ]]; then
        # Keep the instrumented app out of Finder's document handler list.
        /usr/libexec/PlistBuddy -c 'Set :CFBundleIdentifier org.glancy.reader.bench' \
            -c 'Set :CFBundleName GlancyBench' -c 'Delete :CFBundleDocumentTypes' \
            -c 'Delete :UTImportedTypeDeclarations' "$app/Contents/Info.plist"
    else
        plugin=PlugIns/GlancyPreview.appex
        preview=$app/Contents/$plugin
        shared=()
        while read -r source; do shared+=("$root/Sources/Glancy/$source.swift"); done < "$root/Preview/Sources.txt"
        "$swiftc" "${flags[@]}" -D GLANCY_PREVIEW -module-name GlancyPreview -parse-as-library -application-extension \
            -Xlinker -e -Xlinker _NSExtensionMain "$root"/Sources/Preview/*.swift \
            "$root/Sources/PreviewEngine/Interface.swift" "$root/Sources/PreviewWebImages/WebImagesInterface.swift" \
            "${shared[@]}" -L . -lReader -o GlancyPreview
        mkdir -p "$preview/Contents/"{MacOS,Resources}
        cp GlancyPreview "$preview/Contents/MacOS/"
        if [[ $archive == 1 ]]; then xcrun strip -S "$preview/Contents/MacOS/GlancyPreview"; fi
        cp "$root"/Preview/Info.plist "$preview/Contents/"
        service=Contents/XPCServices/GlancyPreviewEngine.xpc
        engine=$preview/$service
        mkdir -p "$engine/Contents/"{MacOS,Resources/mathFonts.bundle}
        cp GlancyPreviewEngine "$engine/Contents/MacOS/"
        cp "$resources"/mathFonts.bundle/latinmodern-math.{otf,plist} "$engine/Contents/Resources/mathFonts.bundle/"
        cp "$root/Preview/Engine.plist" "$engine/Contents/Info.plist"
        # Only the isolated transfer service has a network entitlement.
        "$swiftc" "${flags[@]}" -D GLANCY_WEB_IMAGES "$root"/Sources/PreviewWebImages/*.swift \
            "$root"/Sources/Glancy/{RemoteImage,ImageEndpoint}.swift -o GlancyPreviewWebImages
        transfer=Contents/XPCServices/GlancyPreviewWebImages.xpc
        web=$preview/$transfer
        mkdir -p "$web/Contents/MacOS"
        cp GlancyPreviewWebImages "$web/Contents/MacOS/"
        if [[ $archive == 1 ]]; then xcrun strip -S "$web/Contents/MacOS/GlancyPreviewWebImages"; fi
        cp "$root/Preview/WebImages.plist" "$web/Contents/Info.plist"
        for field in CFBundleShortVersionString CFBundleVersion LSMinimumSystemVersion; do
            value=$(plutil -extract "$field" raw "$app/Contents/Info.plist")
            for target in "$preview" "$engine" "$web"; do
                plutil -insert "$field" -string "$value" "$target/Contents/Info.plist"
            done
        done
        codesign --force --sign - --entitlements "$root/Preview/Engine.entitlements" "$engine"
        codesign --verify --strict "$engine"
        codesign --force --sign - --entitlements "$root/Preview/WebImages.entitlements" "$web"
        codesign --verify --strict "$web"
        for language in en zh-Hans; do
            mkdir "$preview/Contents/Resources/$language.lproj"
            cp "$root/Preview/$language.lproj/Localizable.strings" "$preview/Contents/Resources/$language.lproj/"
        done
        codesign --force --sign - --entitlements "$root/Preview/Preview.entitlements" "$preview"
        codesign --verify --strict "$preview"
        binaries+=("$plugin/Contents/MacOS/GlancyPreview" "$plugin/$service/Contents/MacOS/GlancyPreviewEngine"
                   "$plugin/$transfer/Contents/MacOS/GlancyPreviewWebImages")
    fi
    cp ../swift-markdown/{LICENSE,NOTICE}.txt ../swift-cmark/COPYING "$app/Contents/Resources/"
    codesign --force --sign - "$app"
    codesign --verify --strict --deep "$app"
    helpers_executable "$app/Contents/Helpers" || fail "invalid or non-executable helper in $name.app"

    # Prepare both outputs before publishing either one.
    packaged=$(/usr/bin/python3 -B "$root/Scripts/build_version.py" "$app/Contents/Info.plist")
    [[ $packaged == "$version_fields" ]] || fail "version or build number changed while building $name"
    cp inputs "$name.build-info"
    printf 'Product: %s\n%s\nGit commit: %s\n' "$name" "$packaged" "$revision" >> "$name.build-info"
    if [[ $archive == 1 ]]; then
        printf 'Architecture: %s\nDeployment target: %s\n' "$(uname -m)" "$MACOSX_DEPLOYMENT_TARGET" >> "$name.build-info"
        (cd "$app/Contents" && xcrun dwarfdump --uuid "${binaries[@]}") >> "$name.build-info"
    fi
    (cd "$app/Contents" && shasum -a 256 "${binaries[@]}") >> "$name.build-info"
)
build_app "$name"
if [[ $archive == 1 ]]; then
    # The comparison must use the very same signed helpers, never out/GlancyBench.app.
    build_app GlancyBench
    ./Checks
    "$root/Scripts/check_release.sh" --staged "$work"
    mkdir -m 700 archive
    mv Glancy.app Glancy.build-info Glancy.dSYM GlancyPreview.dSYM GlancyPreviewEngine.dSYM \
        GlancyPreviewWebImages.dSYM "${helpers[@]/%/.dSYM}" archive/
    /usr/bin/python3 -B "$root/Scripts/check_archive.py" archive --publish "$root/out/archives"
    exit 0
fi
app=$work/$name.app
mv "${cached[@]}" module.modulemap ReaderCore.{o,swiftmodule,swiftdoc,swiftsourceinfo} libReader.a Checks "$name" outputs "$release/"
mv inputs "$modules/"
if [[ -e $dest ]]; then
    expected=$(plutil -extract CFBundleIdentifier raw "$app/Contents/Info.plist")
    [[ -n $expected && $(plutil -extract CFBundleIdentifier raw "$dest/Contents/Info.plist") == "$expected" ]] ||
        fail "unexpected bundle: $dest"
fi
/usr/bin/python3 -B "$root/Scripts/publish_build.py" "$app" "$dest" "$info"
echo "$dest"
