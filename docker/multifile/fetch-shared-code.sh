#!/bin/bash
# Fetch the files of the submodule with the shared source.
# Usage: fetch-shared-code.sh
#
# While the repository of the submodule is private, set SHARED_CODE_KEY to a
# private SSH key that can read it. Without a key we fetch it as a public
# repository.
. "$(dirname "$0")/common.sh"
load_settings
cd "$REPOSITORY_DIR" || exit

export GIT_TERMINAL_PROMPT=0
options=()
help="Without a key, only a public repository can be read. Set the secret MULTIFILE_CORE_KEY while it is private."
if [ -n "${SHARED_CODE_KEY:-}" ]; then
    help="Check that the secret MULTIFILE_CORE_KEY is a deploy key of that repository."
    folder=$(mktemp -d)
    trap 'rm -f "$folder/key" "$folder/known_hosts"; rmdir "$folder"' EXIT
    (umask 077 && printf '%s\n' "$SHARED_CODE_KEY" > "$folder/key")
    # The host key that GitHub lists at https://api.github.com/meta.
    echo "github.com ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl" > "$folder/known_hosts"
    export GIT_SSH_COMMAND="ssh -i '$folder/key' -o IdentitiesOnly=yes -o BatchMode=yes -o UserKnownHostsFile='$folder/known_hosts'"
    options=(-c "url.ssh://git@github.com/.insteadOf=https://github.com/")
fi

git ${options[@]+"${options[@]}"} submodule update --init -- "$SHARED_CODE" \
    || fail "The source in $SHARED_CODE could not be fetched." "$help" \
        "Also check that this commit was pushed there: $(shared_code_commit)"
require_shared_code
echo "Fetched $SHARED_CODE at $(shared_code_commit)"
