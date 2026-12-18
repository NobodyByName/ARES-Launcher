#!/usr/bin/env bash
# Downloads the pinned AppImage tools into <folder>, checks them and prints the variables tools/package.sh reads
# (APPIMAGETOOL, APPIMAGE_RUNTIME), one per line, for $GITHUB_ENV or eval.
# Usage: tools/appimage-tools.sh <folder>
set -euo pipefail

APPIMAGETOOL_URL=https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
APPIMAGETOOL_SHA256=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
APPIMAGE_RUNTIME_URL=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
APPIMAGE_RUNTIME_SHA256=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

if [[ $# -ne 1 ]]; then
    echo "usage: $0 <folder>" >&2
    exit 2
fi

tools=$(realpath -m "$1")
mkdir -p "$tools"
curl -fsSL -o "$tools/appimagetool" "$APPIMAGETOOL_URL"
curl -fsSL -o "$tools/runtime" "$APPIMAGE_RUNTIME_URL"
echo "$APPIMAGETOOL_SHA256  $tools/appimagetool" | sha256sum -c - >&2
echo "$APPIMAGE_RUNTIME_SHA256  $tools/runtime" | sha256sum -c - >&2
chmod +x "$tools/appimagetool"
echo "APPIMAGETOOL=$tools/appimagetool"
echo "APPIMAGE_RUNTIME=$tools/runtime"
