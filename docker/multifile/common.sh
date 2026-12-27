# shellcheck shell=bash
# Shared by the scripts in this folder. Source it, do not run it.
set -euo pipefail

MULTIFILE_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
REPOSITORY_DIR=$(cd "$MULTIFILE_DIR/../.." && pwd)
SETTINGS_FILE=$MULTIFILE_DIR/settings.env

load_settings() {
    . "$SETTINGS_FILE"
    SDK_VERSION=$(sed -n 's/.*"version": *"\([0-9.]*\)".*/\1/p' "$REPOSITORY_DIR/global.json")
    [ -n "$SDK_VERSION" ] || fail "There is no SDK version in global.json."
    SDK_IMAGE=${SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:$SDK_VERSION}
    FRAMEWORK=net${SDK_VERSION%%.*}.0
}

# run-step.sh copies every line that starts with "ERROR: " to the job summary.
fail() {
    printf "%s\n" "$@" | sed "s/^/ERROR: /" >&2
    exit 1
}

set_output() {
    if [ -n "${GITHUB_OUTPUT:-}" ]; then
        echo "$1=$2" >> "$GITHUB_OUTPUT"
    fi
    echo "$1=$2"
}

add_summary() {
    if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
        printf '%s\n' "$@" >> "$GITHUB_STEP_SUMMARY"
    fi
}

# Print the highest number of the official database changes, either in the
# working tree or in the given commit. An application cannot open a database
# that was changed by a version with a higher number.
database_version() {
    git -C "$REPOSITORY_DIR" grep -hoE '\[Migration\([0-9]+' ${1:+"$1"} -- src/NzbDrone.Core/Datastore/Migration \
        | grep -oE '[0-9]+$' | sort -n | tail -1
}

# Print the commit of the submodule that belongs to the commit that is checked
# out, or nothing when there is no submodule.
shared_code_commit() {
    git -C "$REPOSITORY_DIR" ls-tree HEAD -- "$SHARED_CODE" | awk '$2 == "commit" { print $3 }'
}

# Without the files of the submodule, git finds the commit of this repository
# in the folder, so the comparison also fails for an empty folder.
require_shared_code() {
    local expected found
    expected=$(shared_code_commit)
    [ -n "$expected" ] || return 0
    found=$(git -C "$REPOSITORY_DIR/$SHARED_CODE" rev-parse HEAD 2>/dev/null) || found=nothing
    [ "$found" = "$expected" ] \
        || fail "The files of $SHARED_CODE are missing or are from a different commit than $expected." \
            "Run: git submodule update --init"
}

# Print the name of the image in the registry, without a tag.
published_image() {
    echo "${PUBLISHED_IMAGE:-ghcr.io/$(tr '[:upper:]' '[:lower:]' <<< "${GITHUB_REPOSITORY:?}")}"
}

# Print the name of an image that has the test programs. A local image can be
# set in TEST_TOOLS_IMAGE to skip the build.
test_tools_image() {
    if [ -n "${TEST_TOOLS_IMAGE:-}" ]; then
        echo "$TEST_TOOLS_IMAGE"
        return
    fi
    local tag=multifile-test-tools:$APP
    docker buildx build --quiet --load --target test-tools --tag "$tag" \
        --build-arg "SDK_IMAGE=$SDK_IMAGE" --build-arg "NODE_IMAGE=$NODE_IMAGE" --build-arg "BASE_IMAGE=$BASE_IMAGE" \
        --file "$MULTIFILE_DIR/Dockerfile" "$REPOSITORY_DIR" >&2 \
        || fail "The image with the test programs could not be built."
    echo "$tag"
}
