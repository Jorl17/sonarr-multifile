#!/bin/bash
# Compare the commit that is checked out with the published image. Set the
# output "commit" to this commit when "latest" was built from another one, for
# example because a run was cancelled, and leave it empty otherwise.
. "$(dirname "$0")/common.sh"
load_settings

image=$(published_image):latest
commit=$(git -C "$REPOSITORY_DIR" rev-parse HEAD)

# Without an answer we cannot know the commit. Publishing the same source again
# changes nothing for a person who uses the image, so we do that.
published=$(docker buildx imagetools inspect "$image" --format '{{json .Image}}' \
    | jq -r '(.["linux/amd64"] // .).config.Labels["org.opencontainers.image.revision"] // empty') || published=

if [ "$published" = "$commit" ]; then
    echo "$image was built from $commit, which is the newest commit of main."
    set_output commit ""
    exit 0
fi
message="$image was built from ${published:-an unknown commit}, but main is at $commit. We test and publish main again."
echo "$message"
add_summary "$message"
set_output commit "$commit"
