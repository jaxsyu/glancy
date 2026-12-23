#!/bin/bash
# CLT 14 can compile Swift but its SwiftPM requires Xcode's PlatformPath.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build/release out
root=$PWD
case "${1:-}" in
    "") name=Glancy ;;
    --bench) name=GlancyBench ;;
    *) echo "Usage: $0 [--bench]" >&2; exit 2 ;;
esac
app="$root/out/$name.app"
fetch() {
    local repo=$1 commit=$2 dir=.build/$1
    if [[ ! -d $dir ]]; then
        git clone --branch 0.3.0 --depth 1 "https://github.com/swiftlang/$repo.git" "$dir"
    fi
    [[ $(git -C "$dir" rev-parse HEAD) == "$commit" ]] || { echo "Unexpected $repo revision" >&2; exit 1; }
}
fetch swift-markdown e4f95e2dc23097a1a9a1dfdfe3fe3ee44de77378
fetch swift-cmark f218e5d7691f78b55bfa39b367763f4612486c35
export MACOSX_DEPLOYMENT_TARGET=13.0
./Scripts/build_syntax.sh
./Scripts/build_diagram.sh
./Scripts/build_math.sh
cd .build/release
md=../swift-markdown/Sources
cm=../swift-cmark
flags=(-target "$(uname -m)-apple-macosx13.0" -O -whole-module-optimization -module-cache-path "$root/.build/modules" -I . -I "$cm/src/include")
if [[ ! -f Markdown.o || $root/Scripts/build.sh -nt deps.stamp ]]; then
    clang -O3 -DNDEBUG -I"$cm/src/include" -I"$cm/extensions/include" -c "$cm"/{src,extensions}/*.c "$md"/CAtomic/*.c
    cat > module.modulemap <<EOF
module cmark_gfm_extensions { header "$cm/extensions/include/cmark-gfm-core-extensions.h" export * }
module CAtomic { header "$md/CAtomic/include/CAtomic.h" export * }
EOF
    find "$md/Markdown" -name '*.swift' -print0 | xargs -0 swiftc "${flags[@]}" -module-name Markdown -parse-as-library -emit-module -emit-object -o Markdown.o
    touch deps.stamp
fi
swiftc "${flags[@]}" -module-name ReaderCore -parse-as-library -emit-module -emit-object "$root"/Sources/ReaderCore/*.swift -o ReaderCore.o
ar rcs libReader.a *.o
swiftc "${flags[@]}" "$root"/Tests/Checks/*.swift -L . -lReader -o Checks
if [[ $name == GlancyBench ]]; then
    flags+=(-D GLANCY_BENCH)
fi
swiftc "${flags[@]}" -module-name Glancy "$root"/Sources/Glancy/*.swift -L . -lReader -o "$name"
mkdir -p "$app/Contents/"{MacOS,Resources,Helpers}
cp GlancySyntax GlancyDiagram GlancyMath "$app/Contents/Helpers/"
cp "$root/ThirdParty/Mermaid/Mermaid-LICENSE.txt" "$app/Contents/Resources/"
cp "$root/ThirdParty/Prism/Prism-LICENSE.txt" "$app/Contents/Resources/"
fonts=../SwiftMath/Sources/SwiftMath/mathFonts.bundle
resources="$app/Contents/Resources"
mkdir -p "$resources/mathFonts.bundle"
cp "$fonts"/latinmodern-math.{otf,plist} "$resources/mathFonts.bundle/"
cat "$root/ThirdParty/SwiftMath/README.md" ../SwiftMath/LICENSE "$fonts"/{LICENSE,GUST-FONT-LICENSE.txt} \
    > "$resources/SwiftMath-LICENSE.txt"
cp "$name" "$app/Contents/MacOS/Glancy"
cp "$root/Info.plist" "$app/Contents/"
if [[ $name == GlancyBench ]]; then
    # Keep the instrumented app out of Finder's document handler list.
    /usr/libexec/PlistBuddy -c 'Set :CFBundleIdentifier org.glancy.reader.bench' \
        -c 'Set :CFBundleName GlancyBench' -c 'Delete :CFBundleDocumentTypes' \
        -c 'Delete :UTImportedTypeDeclarations' "$app/Contents/Info.plist"
fi
cp ../swift-markdown/{LICENSE,NOTICE}.txt ../swift-cmark/COPYING "$app/Contents/Resources/"
codesign --force --sign - "$app"
codesign --verify --strict "$app"
echo "$app"
