#!/bin/bash
# Find the newest official release and compare it with the version this source
# is based on. Set the outputs "tag" and "base-image" when there is a newer
# one, and leave them empty otherwise.
. "$(dirname "$0")/common.sh"
load_settings

no_update() {
    echo "$1"
    add_summary "$1"
    set_output tag ""
    set_output base-image ""
    exit 0
}

releases=$(gh api --paginate "repos/$OFFICIAL_REPOSITORY/releases?per_page=100" \
    --jq '.[] | select(.prerelease or .draft | not) | "\(.tag_name) \(.published_at)"') \
    || fail "The list of releases of $OFFICIAL_REPOSITORY could not be read."
newest=$(echo "$releases" | awk -v pattern="${OFFICIAL_TAG_PATTERN//\\/\\\\}" '$1 ~ pattern' | sort -V | tail -1)
[ -n "$newest" ] || fail "$OFFICIAL_REPOSITORY has no stable release with a tag like $OFFICIAL_TAG_PATTERN."
tag=${newest% *}
published=${newest#* }
version=${tag#v}

if [ "$(printf '%s\n' "$version" "$OFFICIAL_VERSION" | sort -V | tail -1)" = "$OFFICIAL_VERSION" ]; then
    no_update "The newest official release is $tag. This source already contains version $OFFICIAL_VERSION."
fi

repository=${BASE_IMAGE%%:*}
if ! description=$(docker buildx imagetools inspect "$repository:version-$version" --format '{{json .}}'); then
    # The LinuxServer image is usually built some hours after the release.
    age_in_days=$(jq -n --arg published "$published" '(now - ($published | fromdate)) / 86400 | floor')
    if [ "$age_in_days" -lt 7 ]; then
        no_update "$tag is released, but there is no LinuxServer image for it yet. We try again in the next run."
    fi
    fail "$tag was released $age_in_days days ago, but there is no image $repository:version-$version."
fi
digest=$(jq -r '.manifest.digest' <<< "$description")
build_label=$(jq -r '.image["linux/amd64"].config.Labels.build_version' <<< "$description")
image_tag=$(grep -oE "${version//./\\.}-ls[0-9]+" <<< "$build_label") \
    || fail "The label build_version of $repository:version-$version does not contain a tag: $build_label"

add_summary "New official release: $tag"
set_output tag "$tag"
set_output base-image "$repository:$image_tag@$digest"
