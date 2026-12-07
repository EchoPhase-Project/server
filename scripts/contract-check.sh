#!/usr/bin/env bash
# Fails when an API contract breaks clients of its compatibility series.
#
#   scripts/contract-check.sh <repository> <openapi.json> [oras options...]
#   e.g. scripts/contract-check.sh registry.registry.svc:5000/echophase/openapi artifacts/openapi.json --plain-http
#
# A series is what semver promises compatibility within: the major version
# (1.x.y), or for 0.x the minor one (0.2.y: 0.x may break with every minor).
# The contract is compared with the newest release (X.Y.Z) published in its
# own series; a breaking change there fails. In a new series there is no such
# release: breaking changes are allowed, and listed against the previous one.
#
# This build's version: CONTRACT_VERSION (X.Y.Z, e.g. from a release tag),
# else the checkout's release tag, else the next one as `cog bump --auto`
# (cocogitto 7) will make it from the commits since that tag:
#   from 1.0: a breaking commit ("type!:", "BREAKING CHANGE:") -> next major
#   on 0.x:   a feat (feat!: too) -> next minor; a breaking fix!, refactor!
#             and the like stay in the series (cog does not bump for them)
#
# Breaking changes accepted within a series anyway are listed in
# openapi.err-ignore (CONTRACT_ERR_IGNORE overrides the path); see that file.
#
# The gateway's protocol, asyncapi.json beside openapi.json, is compared the
# same way with `asyncapi diff` (scripts/asyncapi.sh): its payloads refer to
# ./openapi.json, so an event schema that breaks fails here too. It needs
# Node.js (npx); without it the step is skipped with a note, unless
# ASYNCAPI_DIFF=required (GitHub). A release published before the gateway
# had a document (0.11.0 and older) has nothing to compare with.
set -euo pipefail

repository=${1:?repository}
contract=${2:?openapi.json}
shift 2
oras_options=("$@")

semver='^[0-9]+\.[0-9]+\.[0-9]+$'


# The series a version belongs to: "2" for 2.3.1, "0.4" for 0.4.1.
series_of() {
    local major minor
    IFS=. read -r major minor _ <<<"$1"
    if [ "$major" -gt 0 ]; then echo "$major"; else echo "0.$minor"; fi
}

# The series after it: what a breaking change moves to.
next_series() {
    local major minor
    IFS=. read -r major minor _ <<<"$1"
    if [ "$major" -gt 0 ]; then echo "$((major + 1))"; else echo "0.$((minor + 1))"; fi
}

version_series() {
    if [ -n "${CONTRACT_VERSION:-}" ]; then
        [[ $CONTRACT_VERSION =~ $semver ]] || { echo "CONTRACT_VERSION '$CONTRACT_VERSION' is not X.Y.Z" >&2; exit 2; }
        series_of "$CONTRACT_VERSION"
        return
    fi

    local tag
    if ! tag=$(git describe --tags --abbrev=0 --match 'v[0-9]*' 2>/dev/null); then
        echo "0.0"   # no release yet: nothing to be compatible with
        return
    fi
    local released=${tag#v}
    if [ "$(git rev-list -n1 "$tag")" = "$(git rev-parse HEAD)" ]; then
        series_of "$released"
    elif [ "${released%%.*}" -gt 0 ] && breaking_since "$tag"; then
        next_series "$released"
    elif [ "${released%%.*}" -eq 0 ] && git log --format='%s' "$tag..HEAD" | grep -qE '^feat(\([^)]*\))?!?:'; then
        next_series "$released"
    else
        series_of "$released"
    fi
}

breaking_since() {
    git log --format='%s' "$1..HEAD" | grep -qE '^[A-Za-z]+(\([^)]*\))?!:' \
        || git log --format='%b' "$1..HEAD" | grep -qE '^BREAKING[ -]CHANGE:'
}

series=$(version_series)

# Releases published so far, oldest first (main builds' tags like
# 0.2.0-3-gabc and "latest" are not releases). A repository that does not
# exist yet has none; any other registry error fails the check rather than
# letting it pass unchecked.
if ! tags=$(oras repo tags "${oras_options[@]}" "$repository" 2>&1); then
    if grep -qiE 'not found|name unknown|NAME_UNKNOWN' <<<"$tags"; then
        tags=""
    else
        echo "cannot list $repository: $tags" >&2
        exit 2
    fi
fi
# Filtered in bash, not with grep: a grep that fails (not installed, an
# error) must not read as "no releases yet" and let the check pass.
releases=()
while IFS= read -r tag; do
    [[ $tag =~ $semver ]] && releases+=("$tag")
done <<<"$tags"
if [ "${#releases[@]}" -gt 0 ]; then
    sorted=$(printf '%s\n' "${releases[@]}" | sort -V)
    mapfile -t releases <<<"$sorted"
fi

base="" previous=""
for release in "${releases[@]}"; do
    if [ "$(series_of "$release")" = "$series" ]; then
        base=$release
    elif [ -z "$base" ]; then
        previous=$release   # the newest release before this series
    fi
done

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# oasdiff has no comments: it ignores any change a line's text matches, "#"
# lines included. Hand it only the entries.
err_ignore=${CONTRACT_ERR_IGNORE:-"$(dirname "$0")/../openapi.err-ignore"}
ignore_options=()
accepted=0
if [ -f "$err_ignore" ]; then
    grep -vE '^[[:space:]]*(#|$)' "$err_ignore" > "$work/err-ignore" || true
    accepted=$(wc -l < "$work/err-ignore")
    [ "$accepted" -gt 0 ] && ignore_options=(--err-ignore "$work/err-ignore")
fi

# The release's files, in a folder of their own: asyncapi.json finds the
# openapi.json it refers to beside it.
pull() {
    [ -d "$work/$1" ] || oras pull "${oras_options[@]}" "$repository:$1" -o "$work/$1" >/dev/null
    echo "$work/$1"
}

asyncapi=$(dirname "$contract")/asyncapi.json

# asyncapi_diff <release> <fail|list>: the gateway against that release.
asyncapi_diff() {
    if [ ! -f "$asyncapi" ]; then
        echo "no $asyncapi: the gateway is not compared"
        return
    fi
    local old
    old="$(pull "$1")/asyncapi.json"
    if [ ! -f "$old" ]; then
        echo "$1 has no AsyncAPI document: the gateway is not compared"
        return
    fi
    if ! command -v npx >/dev/null; then
        if [ "${ASYNCAPI_DIFF:-}" = required ]; then
            echo "the gateway check needs Node.js (npx)" >&2
            exit 2
        fi
        echo "no Node.js (npx): the gateway is not compared with $1"
        return
    fi
    local script_dir new
    script_dir=$(dirname "$0")
    # info.version names the release, not the protocol, and the diff counts
    # any change of it as breaking (0.12.0 -> 0.0.0-local on a main build).
    # Compared is a copy with the release's version, beside its openapi.json.
    new="$work/current/asyncapi.json"
    mkdir -p "$work/current"
    cp "$contract" "$work/current/openapi.json"
    node -e '
        const fs = require("fs");
        const [old, cur] = process.argv.slice(1).map((f) => JSON.parse(fs.readFileSync(f, "utf8")));
        cur.info.version = old.info.version;
        process.stdout.write(JSON.stringify(cur, null, 2));
    ' "$old" "$asyncapi" > "$new"
    if [ "$2" = list ]; then
        "$script_dir/asyncapi.sh" diff "$old" "$new" --type breaking --format md --no-error
        return
    fi
    # Exit 17: breaking changes; any other failure (an invalid document) too.
    if ! "$script_dir/asyncapi.sh" diff "$old" "$new" --type breaking --format md; then
        echo "breaking gateway changes within series $series (or a document that does not parse)." >&2
        if [ "${series%%.*}" = 0 ]; then
            echo "Before 1.0 they need the next minor: a feat!: commit, or cog bump --minor." >&2
        else
            echo "They need the next major: mark a commit breaking (type!: or BREAKING CHANGE:)." >&2
        fi
        exit 1
    fi
    echo "no breaking gateway changes against $1"
}

if [ -n "$base" ]; then
    echo "series $series: comparing with $base"
    [ "$accepted" -gt 0 ] && echo "accepted as breaking anyway (not checked): $accepted in $err_ignore"
    if ! oasdiff breaking "$(pull "$base")/openapi.json" "$contract" --fail-on ERR "${ignore_options[@]}"; then
        echo "breaking changes within series $series." >&2
        if [ "${series%%.*}" = 0 ]; then
            echo "Before 1.0 they need the next minor: a feat!: commit, or cog bump --minor." >&2
        else
            echo "They need the next major: mark a commit breaking (type!: or BREAKING CHANGE:)." >&2
        fi
        echo "Or accept one in this series: add its line (METHOD path message) to $err_ignore." >&2
        exit 1
    fi
    echo "no breaking changes against $base"
    asyncapi_diff "$base" fail
elif [ -n "$previous" ]; then
    echo "series $series is new: breaking changes are allowed; against $previous they are:"
    oasdiff breaking "$(pull "$previous")/openapi.json" "$contract"
    asyncapi_diff "$previous" list
else
    echo "series $series: no published release to compare with"
fi
