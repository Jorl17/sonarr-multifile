#!/bin/bash
# Test the scripts that merge an official release and publish an image. We use
# small Git repositories in a temporary folder and a replacement for docker, so
# nothing leaves this machine.
# Usage: script-test.sh
. "$(dirname "$0")/common.sh"
load_settings

work=$(mktemp -d)
trap 'rm -rf "${work:?}"' EXIT
export FAKE=$work/fake
mkdir -p "$FAKE" "$work/bin"
export PATH=$work/bin:$PATH
export PUBLISHED_IMAGE=registry.test/app
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@example.com GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@example.com
export GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=init.defaultBranch GIT_CONFIG_VALUE_0=main
unset GITHUB_OUTPUT GITHUB_STEP_SUMMARY FAIL_STEP

# The folder $FAKE contains the commit of the local image (revision), the
# published image (published) and a log of the pushed tags with the commit that
# main had at that time. A push of the tag in "fail" does not work, and with
# the tag in "cancel" we end the script that pushes, like a cancelled run.
cat > "$work/bin/docker" <<'DOCKER'
#!/bin/bash
case "$1 $2" in
    'image inspect')
        case $5 in *image.version*) echo 1.0.0.0-1;; *image.revision*) cat "$FAKE/revision";; esac;;
    'tag '*) ;;
    'push '*)
        tag=${3##*:}
        ! grep -Fxqs "$tag" "$FAKE/fail" || exit 1
        ! grep -Fxqs "$tag" "$FAKE/cancel" || { kill -KILL "$PPID"; exit 1; }
        echo "$tag $(git ls-remote origin refs/heads/main | cut -f1)" >> "$FAKE/pushed";;
    'buildx imagetools') cat "$FAKE/published";;
    *) echo "docker: unknown command $*" >&2; exit 99;;
esac
DOCKER
printf '#!/bin/bash\n' > "$work/bin/sleep"
chmod +x "$work/bin/"*

passed() { echo "PASSED: $1"; }
expect_equal() { [ "$2" = "$3" ] || { echo "$output"; fail "$1: \"$3\" and not \"$2\"."; }; }
expect_text() { grep -Fq -- "$2" <<< "$output" || { echo "$output"; fail "$1: the output does not contain \"$2\"."; }; }
run() { code=0; output=$("$@" 2>&1) || code=$?; }
main() { git -C "$work/remote" rev-parse main; }
pushed_tags() { cut -d' ' -f1 "$FAKE/pushed" 2> /dev/null | paste -sd' ' -; }

add_migration() {
    mkdir -p src/NzbDrone.Core/Datastore/Migration
    printf '[Migration(%s)]\n' "$1" > "src/NzbDrone.Core/Datastore/Migration/$1_example.cs"
}

echo "== Files of this repository"
output=$(git -C "$REPOSITORY_DIR" ls-files .github | grep -v '^\.github/workflows/multifile-') || output=
expect_equal "The official files in .github" "" "$output"
passed "there is no official file in .github"

# Change every file of the official repository that we removed or replaced, and
# add new ones next to them.
write_official_files() {
    mkdir -p .github/workflows .github/actions/test
    for file in .github/workflows/build.yml .github/actions/test/action.yml .github/dependabot.yml \
        README.md SECURITY.md ".github/workflows/$1.yml"; do
        echo "$1" > "$file"
    done
}

# Write a class with a method that deletes a file under the given condition.
write_cleanup() {
    mkdir -p src/NzbDrone.Core
    printf '%s\n' 'class Cleanup' '{' '    public void Clean(string path)' '    {' "        if ($1)" '        {' \
        '            _log.Info(path);' '            _log.Debug(path);' '            _log.Trace(path);' '            _log.Trace(path);' \
        '            _disk.DeleteFile(path);' '        }' '    }' '' '    public int Count()' '    {' "        return $2;" '    }' '}' \
        > src/NzbDrone.Core/Cleanup.cs
}

# A small official repository. The second release contains a database change.
# The third changes a method next to the one that deletes a file, and the
# fourth changes only the condition for the delete.
git init --quiet "$work/official"
cd "$work/official" || exit
cp "$REPOSITORY_DIR/global.json" .
add_migration 9
add_migration 10
write_cleanup isOld 1
write_official_files one
git add . && git commit --quiet -m one && git tag v1.0.0.0
add_migration 11
write_official_files two
git add . && git commit --quiet -m two && git tag v1.0.0.1
echo text > new-file
write_cleanup isOld 2
write_official_files three
git rm -r --force --quiet .github/dependabot.yml
git add . && git commit --quiet -m three && git tag v1.0.0.2
write_cleanup true 2
git add . && git commit --quiet -m four && git tag v1.0.0.3

# Our repository, which is based on the first release.
git clone --quiet --no-checkout "$work/official" "$work/source"
cd "$work/source" || exit
git switch --quiet --force-create main v1.0.0.0
git rm -r --quiet .github SECURITY.md
mkdir -p docker .github/workflows
echo ours | tee README.md > .github/workflows/multifile-main.yml
cp -R "$MULTIFILE_DIR" docker/multifile
sed -i -e "s|^OFFICIAL_VERSION=.*|OFFICIAL_VERSION=1.0.0.0|" -e "s|^OFFICIAL_COMMIT=.*|OFFICIAL_COMMIT=$(git rev-parse HEAD)|" docker/multifile/settings.env
git add . && git commit --quiet -m ours
git clone --quiet --bare . "$work/remote"
git remote set-url origin "$work/remote"
scripts=$work/source/docker/multifile
export OFFICIAL_URL=$work/official GITHUB_STEP_SUMMARY=$work/summary

# Print the files that we do not take from official releases, with their content.
own_files() { git ls-tree -r HEAD -- .github README.md SECURITY.md; }
own_files_before=$(own_files)

echo "== merge-official-release.sh"
run "$scripts/merge-official-release.sh" v1.0.0.1 example/base:1.0.0.1
expect_equal "The exit code" 0 "$code"
run "$scripts/approve-release.sh"
expect_equal "The exit code" 1 "$code"
expect_text "A database change" "changes the database from number 10 to 11"
passed "a release with a database change stops until a person approves it"
run env APPROVED_RELEASE=1.0.0.0 "$scripts/approve-release.sh"
expect_equal "The exit code with the approval of another version" 1 "$code"
run env APPROVED_RELEASE=1.0.0.1 "$scripts/approve-release.sh"
expect_equal "The exit code with the approval" 0 "$code"
passed "only the approval of the same version is accepted"

run "$scripts/merge-official-release.sh" v1.0.0.2 example/base:1.0.0.2
expect_equal "The exit code" 0 "$code"
run "$scripts/approve-release.sh"
expect_equal "The exit code" 0 "$code"
passed "a release that changes neither the database nor a delete needs no approval"
expect_equal "The content of new-file" text "$(git show HEAD:new-file)"
expect_equal "The files of ours" "$own_files_before" "$(own_files)"
passed "official files that we removed or replaced do not come back, and official workflows are not added"

run "$scripts/merge-official-release.sh" v1.0.0.3 example/base:1.0.0.3
expect_equal "The exit code" 0 "$code"
run "$scripts/approve-release.sh"
expect_equal "The exit code" 1 "$code"
expect_text "A changed condition" "src/NzbDrone.Core/Cleanup.cs"
passed "a release with another condition for a delete stops until a person approves it"
git reset --quiet --hard HEAD^

# Every test starts with an update that is one commit after main.
prepare() {
    rm -f "${FAKE:?}/pushed" "${FAKE:?}/fail" "${FAKE:?}/cancel"
    git push --quiet --force origin "HEAD^:refs/heads/main"
    git rev-parse HEAD > "$FAKE/revision"
    before=$(main)
    commit=$(git rev-parse HEAD)
}
publish() { "$scripts/publish.sh" local-image "$1"; }

echo "== publish.sh"
prepare
run publish true
expect_equal "The exit code" 0 "$code"
expect_equal "The tags" "1.0.0.0-1 1.0.0.2 latest" "$(pushed_tags)"
expect_equal "The branch main" "$commit" "$(main)"
expect_equal "The branch main while the first tag was pushed" "1.0.0.0-1 $before" "$(head -1 "$FAKE/pushed")"
passed "an official update is published, and main is moved after the first tag"

prepare
echo 1.0.0.0-1 > "$FAKE/cancel"
run publish true
expect_equal "The branch main" "$before" "$(main)"
passed "a run that is cancelled during the first push does not move main"

prepare
echo 1.0.0.0-1 > "$FAKE/fail"
run publish true
expect_equal "The exit code" 1 "$code"
expect_equal "The branch main" "$before" "$(main)"
expect_text "The tags in the message" "published before: none"
passed "a failed first push does not move main"

prepare
echo latest > "$FAKE/fail"
run publish true
expect_equal "The exit code" 1 "$code"
expect_equal "The branch main" "$before" "$(main)"
expect_text "The tags in the message" "published before: 1.0.0.0-1 1.0.0.2"
passed "main is moved back when latest cannot be pushed, and the message contains the published tags"

prepare
git push --quiet --force origin "HEAD^^:refs/heads/main"
run publish true
expect_equal "The exit code" 1 "$code"
expect_equal "The tags" "" "$(pushed_tags)"
passed "nothing is published when main changed during the tests"

prepare
run publish false
expect_equal "The exit code" 0 "$code"
expect_equal "The tags" "" "$(pushed_tags)"
passed "nothing is published when main has another commit"

echo "== find-unpublished-commit.sh"
prepare
echo latest > "$FAKE/cancel"
run publish true
expect_equal "The branch main" "$commit" "$(main)"
label='"config": {"Labels": {"org.opencontainers.image.revision":'
echo "{$label \"$before\"}}}" > "$FAKE/published"
run "$scripts/find-unpublished-commit.sh"
expect_text "The output" "commit=$commit"
passed "main is published again after a run that was cancelled before latest"
for published in "{$label \"$commit\"}}}" "{\"linux/amd64\": {$label \"$commit\"}}}}"; do
    echo "$published" > "$FAKE/published"
    run "$scripts/find-unpublished-commit.sh"
    expect_equal "The last line" "commit=" "$(tail -1 <<< "$output")"
done
passed "nothing is published again when latest was built from main"
: > "$FAKE/published"
run "$scripts/find-unpublished-commit.sh"
expect_text "The output" "commit=$commit"
passed "main is published when there is no published image"
