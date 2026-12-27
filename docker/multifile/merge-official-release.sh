#!/bin/bash
# Merge an official release into the current branch, as one commit.
# Usage: merge-official-release.sh <official tag> <base image with tag and digest>
#
# We compare the previous and the new official version, and apply the changes
# to our source. The commit has one parent, so the official commits are not
# part of our history. GitHub refuses a push with the default workflow token
# when it contains commits that change workflow files, as many official
# commits do.
#
# After a conflict the files stay in the working tree. To finish by hand,
# correct the listed files, "git add" them, and commit.
. "$(dirname "$0")/common.sh"
load_settings

tag=${1:?"Usage: merge-official-release.sh <official tag> <base image>"}
base_image=${2:?"Usage: merge-official-release.sh <official tag> <base image>"}
official_url=${OFFICIAL_URL:-https://github.com/$OFFICIAL_REPOSITORY.git}
cd "$REPOSITORY_DIR" || exit
[ -z "$(git status --porcelain --untracked-files=no)" ] || fail "There are changes that are not committed."

fetch_options=(--quiet --no-tags)
if [ "$(git rev-parse --is-shallow-repository)" = true ]; then
    fetch_options+=(--depth=1)
fi
git cat-file -e "$OFFICIAL_COMMIT^{tree}" 2>/dev/null \
    || git fetch "${fetch_options[@]}" "$official_url" "$OFFICIAL_COMMIT" \
    || fail "The previous official version $OFFICIAL_COMMIT could not be fetched."
git fetch "${fetch_options[@]}" "$official_url" "refs/tags/$tag" \
    || fail "The official tag $tag could not be fetched."
new_commit=$(git rev-parse 'FETCH_HEAD^{commit}')

# Print a tree with the files of an official version, but with OWN_PATHS as they
# are in our source. Git then finds no changes in these paths, so the merge
# leaves them alone, including the files of the submodule.
tree_with_own_paths() {
    local index tree
    index=$(git rev-parse --absolute-git-dir)/multifile-merge-index
    # We join the commands with &&, because bash does not stop at an error here.
    # shellcheck disable=SC2086
    tree=$(
        export GIT_INDEX_FILE=$index
        git read-tree "$1" \
            && git rm -r -f --cached --quiet --ignore-unmatch -- $OWN_PATHS \
            && git ls-tree -r HEAD -- $OWN_PATHS | git update-index --add --index-info \
            && git write-tree
    ) || fail "The files of $1 could not be prepared for the merge."
    rm -f "$index"
    echo "$tree"
}
previous_tree=$(tree_with_own_paths "$OFFICIAL_COMMIT")
new_tree=$(tree_with_own_paths "$new_commit")

# Exit code 1 means conflicts, which we list below. Higher codes are errors.
merge_result=0
git merge-recursive "$previous_tree" -- HEAD "$new_tree" || merge_result=$?
[ "$merge_result" -le 1 ] || fail "Git could not merge $tag."

updated=$(sed \
    -e "s|^OFFICIAL_VERSION=.*|OFFICIAL_VERSION=${tag#v}|" \
    -e "s|^OFFICIAL_COMMIT=.*|OFFICIAL_COMMIT=$new_commit|" \
    -e "s|^BASE_IMAGE=.*|BASE_IMAGE=$base_image|" "$SETTINGS_FILE")
printf '%s\n' "$updated" > "$SETTINGS_FILE"
git add -- "$SETTINGS_FILE"

conflicts=$(git diff --name-only --diff-filter=U)
if [ -n "$conflicts" ]; then
    fail "$tag changes the same places as we do in these files:" "$conflicts"
fi

git commit --quiet -m "Merge $APP_NAME ${tag#v}" -m "Official commit: $new_commit"
echo "Merged $tag as $(git rev-parse HEAD)"
