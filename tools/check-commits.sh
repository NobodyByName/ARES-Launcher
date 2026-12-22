#!/usr/bin/env bash
# Checks that commit messages follow Conventional Commits 1.0.0, with the type's emoji before the description:
#   <type>[(<scope>)][!]: <emoji> <description>
# Merge commits and the messages git writes for reverts are left alone.
# Usage: tools/check-commits.sh <range>            the commits of a range, for example origin/main..HEAD
#        tools/check-commits.sh --message <file>   one message being written (.githooks/commit-msg)
set -euo pipefail

types=(feat fix docs style refactor perf test build ci chore)
emojis=(✨ 🐛 📚 💎 🔨 🚀 🚨 📦 👷 🔧)
header_pattern='^([a-z]+)(\([^()]+\))?!?: +([^ ].*)$'

# Prints what is wrong with a message, or nothing when it is fine.
problems() {
    local message=$1
    local header=${message%%$'\n'*}
    if [[ "$header" == 'Revert "'* || "$header" == 'Reapply "'* ]]; then
        return
    fi

    if [[ ! "$header" =~ $header_pattern ]]; then
        echo "the first line must look like \"feat(scope): ✨ Description\" (the scope is optional)"
    else
        local type=${BASH_REMATCH[1]}
        local description=${BASH_REMATCH[3]}
        local expected="" text=$description i
        for i in "${!types[@]}"; do
            if [[ "${types[i]}" == "$type" ]]; then expected=${emojis[i]}; fi
            text=${text#"${emojis[i]}"}
        done
        text=${text#"${text%%[! ]*}"}
        if [[ -z "$expected" ]]; then
            echo "unknown type \"$type\" (use one of: ${types[*]})"
        elif [[ -z "$text" ]]; then
            echo "the description is missing"
        elif [[ "$header" != "${header%%: *}: $expected $text" ]]; then
            echo "expected: ${header%%: *}: $expected $text"
        fi
    fi

    if [[ "$message" == *$'\n'* ]]; then
        local rest=${message#*$'\n'}
        if [[ -n "${rest%%$'\n'*}" ]]; then
            echo "leave a blank line after the first line"
        fi
        if grep -iE '^breaking[ -]change:' <<< "$rest" | grep -qvE '^BREAKING[ -]CHANGE:'; then
            echo "write \"BREAKING CHANGE:\" in capitals"
        fi
    fi
}

# Reports the problems of one message under a title; fails when there are any.
check() {
    local found
    found=$(problems "$2")
    if [[ -z "$found" ]]; then
        return 0
    fi
    printf '%s: %s\n' "$1" "${2%%$'\n'*}" >&2
    sed 's/^/  - /' <<< "$found" >&2
    return 1
}

usage() {
    echo "Usage: tools/check-commits.sh <range> | --message <file>" >&2
    exit 2
}

if [[ "${1:-}" == --message ]]; then
    [[ $# -eq 2 ]] || usage
    # What git will keep: no comments, and nothing below the scissors line of "git commit --verbose".
    message=$(sed '/^. -* >8 -*$/,$d' "$2" | git stripspace --strip-comments)
    # git itself aborts on an empty message; fixup commits are squashed away before they are pushed.
    if [[ -z "$message" || "$message" =~ ^(fixup|squash|amend)!\  ]] || git rev-parse --quiet --verify MERGE_HEAD > /dev/null; then
        exit 0
    fi
    check "Commit message refused" "$message" && exit 0
    failed=1
else
    [[ $# -eq 1 ]] || usage
    commits=$(git rev-list --no-merges --reverse "$1" --)
    failed=0
    count=0
    for commit in $commits; do
        count=$((count + 1))
        check "${commit:0:9}" "$(git log -1 --format=%B "$commit")" || failed=1
    done
    if [[ $failed -eq 0 ]]; then
        echo "$count commit messages checked"
    fi
fi

if [[ $failed -ne 0 ]]; then
    {
        echo
        echo "Types:"
        for i in "${!types[@]}"; do
            printf '  %s %s\n' "${emojis[i]}" "${types[i]}"
        done
    } >&2
fi
exit "$failed"
