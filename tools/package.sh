#!/usr/bin/env bash
# Builds the ARES-Launcher release packages for one runtime into <output dir>:
#   linux-x64: ARES-Launcher-<version>-linux-x64.tar.gz and ARES-Launcher-x86_64.AppImage
#   win-x64:   ARES-Launcher-<version>-win-x64.zip
# Every package holds an install-manifest.json listing its files, which updates rely on.
# Releases build linux-x64 on Linux and win-x64 on Windows, in Git Bash; the script needs bash, GNU coreutils, sed, find
# and tar, and the zip itself comes from the release tool.
# The AppImage needs APPIMAGETOOL (appimagetool) and APPIMAGE_RUNTIME (the type2 runtime file); tools/appimage-tools.sh
# downloads both.
# Usage: tools/package.sh <version> <runtime> <output dir>
set -euo pipefail

if [[ $# -ne 3 ]]; then
    echo "usage: $0 <version> <runtime> <output dir>" >&2
    exit 2
fi

version=$1
rid=$2
out=$(realpath -m "$3")
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
name=ARES-Launcher
stage=$out/stage/$rid
app=$stage/$name

rm -rf "$stage"
mkdir -p "$app"

dotnet build "$root/tools/Ares.Launcher.Release" -c Release -o "$out/release-tool" -v q -nologo
release_tool() { dotnet "$out/release-tool/Ares.Launcher.Release.dll" "$@"; }

dotnet publish "$root/src/Ares.Launcher.App" -c Release -r "$rid" --self-contained \
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true \
    -p:PublishDocumentationFile=false -p:PublishReferencesDocumentationFiles=false \
    -p:AresVersion="$version" -o "$app"

# Same timestamps and file order on every build of a commit, so the archives are reproducible. The static web
# asset manifest records each file's build time as Last-Modified; it gets the commit time too.
stamp=${SOURCE_DATE_EPOCH:-$(git -C "$root" log -1 --format=%ct)}
modified=$(LC_ALL=C date -u -d "@$stamp" '+%a, %d %b %Y %H:%M:%S GMT')
sed -i -E "s/(\"Name\":\"Last-Modified\",\"Value\":\")[^\"]*\"/\1$modified\"/g" "$app/$name.staticwebassets.endpoints.json"
release_tool install-manifest "$app" "$version" "$rid"
find "$app" -exec touch -h -d "@$stamp" {} +

case $rid in
    win-*)
        release_tool zip "$stage" "$name" "$out/$name-$version-$rid.zip" "$stamp"
        ;;
    linux-x64)
        tar --sort=name --mtime="@$stamp" --owner=0 --group=0 --numeric-owner -C "$stage" -cf - "$name" \
            | gzip -n -9 > "$out/$name-$version-$rid.tar.gz"

        appdir=$stage/AppDir
        mkdir -p "$appdir/usr/lib"
        cp -a "$app" "$appdir/usr/lib/$name"
        release_tool install-manifest "$appdir/usr/lib/$name" "$version" linux-x64-appimage
        cp "$root/src/Ares.Launcher.App/wwwroot/img/ares-icon.png" "$appdir/ares-launcher.png"
        ln -s ares-launcher.png "$appdir/.DirIcon"
        cat > "$appdir/ares-launcher.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=ARES-Launcher
Comment=Play ARC Raiders on independent ARES servers
Exec=$name
Icon=ares-launcher
Categories=Game;
Terminal=false
EOF
        cat > "$appdir/AppRun" <<EOF
#!/bin/sh
here=\$(dirname "\$(readlink -f "\$0")")
exec "\$here/usr/lib/$name/$name" "\$@"
EOF
        chmod +x "$appdir/AppRun"
        find "$appdir" -exec touch -h -d "@$stamp" {} +
        ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 SOURCE_DATE_EPOCH=$stamp \
            "${APPIMAGETOOL:?set APPIMAGETOOL to appimagetool}" --no-appstream \
            --runtime-file "${APPIMAGE_RUNTIME:?set APPIMAGE_RUNTIME to the type2 runtime}" \
            "$appdir" "$out/$name-x86_64.AppImage"
        ;;
    *)
        echo "unsupported runtime: $rid" >&2
        exit 2
        ;;
esac
