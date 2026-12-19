#!/usr/bin/env bash
# Prints the "## Unreleased" section of a changelog (default CHANGELOG.md): the notes of the next release.
# Fails when the section is missing or empty, so a release cannot go out without notes.
# Usage: tools/release-notes.sh [<changelog>]
set -euo pipefail

file=${1:-CHANGELOG.md}
notes=$(awk '/^## / { if (found) exit; if ($0 ~ /^## Unreleased[[:space:]]*$/) { found = 1; next } } found' "$file")
if [[ -z "${notes//[[:space:]]/}" ]]; then
    echo "$file has no notes under \"## Unreleased\"." >&2
    exit 1
fi

# Without the blank lines before the section's text ($(...) already dropped those after it).
printf '%s\n' "$notes" | sed -e '/./,$!d'
