#!/bin/bash
# Run one step of a workflow. On failure, write what went wrong to the job
# summary. The step fails on purpose when its name is in FAIL_STEP.
# Usage: run-step.sh <step name> <command> [arguments]
. "$(dirname "$0")/common.sh"

name=$1
shift
log=$(mktemp)
trap 'rm -f "$log"' EXIT

run() {
    if [ "${FAIL_STEP:-}" = "$name" ]; then
        fail "The step \"$name\" was made to fail on purpose with the fail-step input."
    fi
    "$@"
}

if (run "$@") 2>&1 | tee "$log"; then
    exit 0
fi

errors=$(sed -n 's/^ERROR: //p' "$log")
errors=${errors:-"The command ended with an error. The last lines of its output are below."}
echo "::error title=$name::$(echo "$errors" | head -1)"
add_summary "## Failed: $name" "" 'The image tag `latest` was not moved, and the main branch is as it was before this run.' "" '```text' "$errors" '```' "" \
    '<details><summary>Last lines of the output</summary>' "" '````text' "$(tail -60 "$log")" '````' '</details>'
exit 1
