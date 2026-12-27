#!/bin/bash
# Publish a tested image, and move the main branch to the tested commit when
# it is an official update. Run it with the tested commit checked out.
# Usage: publish.sh <local image> <update main: true or false>
. "$(dirname "$0")/common.sh"
load_settings

image=${1:?"Usage: publish.sh <local image> <true|false>"}
update_main=${2:?"Usage: publish.sh <local image> <true|false>"}
published_image=$(published_image)
published_tags=()
build_version=$(docker image inspect "$image" --format '{{index .Config.Labels "org.opencontainers.image.version"}}')
revision=$(docker image inspect "$image" --format '{{index .Config.Labels "org.opencontainers.image.revision"}}')

cd "$REPOSITORY_DIR" || exit
commit=$(git rev-parse HEAD)
[ "$revision" = "$commit" ] || fail "The image was built from $revision, but the tested commit is $commit."
main=$(git ls-remote origin refs/heads/main | cut -f1)

push_tag() {
    docker tag "$image" "$published_image:$1"
    local attempt
    for attempt in 1 2 3; do
        if docker push --quiet "$published_image:$1"; then
            published_tags+=("$1")
            return
        fi
        echo "Attempt $attempt to push the tag $1 did not work."
        sleep 5
    done
    return 1
}

fail_to_publish() {
    local tags="These tags were published before: ${published_tags[*]:-none}. The tag latest was not moved."
    if [ "$main_was_moved" = true ]; then
        git push --quiet --force-with-lease="refs/heads/main:$commit" origin "$main:refs/heads/main" \
            || fail "$1 The branch main could not be moved back to $main." "$tags"
        fail "$1 We moved main back to $main." "$tags"
    fi
    fail "$1" "$tags"
}

if [ "$update_main" = true ]; then
    [ "$main" = "$(git rev-parse HEAD^)" ] \
        || fail "Someone changed main during the tests. Run the workflow again."
elif [ "$main" != "$commit" ]; then
    message="Not published, because main has a newer commit. That commit has its own run."
    echo "$message"
    add_summary "$message"
    exit 0
fi

# The tag with the build number is first, because its push contains all data and
# no installation uses it. Then we move main. "latest" is last, so we only move
# it when everything else worked. When a run ends between these steps, the next
# run of the workflow for official releases publishes main again.
main_was_moved=false
push_tag "$build_version" || fail_to_publish "The image tag $build_version could not be published."
if [ "$update_main" = true ]; then
    git push --quiet origin "$commit:refs/heads/main" || fail_to_publish "The branch main could not be updated."
    main_was_moved=true
fi
for tag in "$OFFICIAL_VERSION" latest; do
    push_tag "$tag" || fail_to_publish "The image tag $tag could not be published."
done

add_summary "### Published" "" "\`$published_image\` with the tags \`latest\`, \`$OFFICIAL_VERSION\` and \`$build_version\`"
echo "Published $published_image:$build_version"
