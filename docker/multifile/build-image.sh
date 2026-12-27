#!/bin/bash
# Build the linux/amd64 image from the files in this repository.
# Usage: build-image.sh <local tag> [build number]
. "$(dirname "$0")/common.sh"
load_settings
require_shared_code

tag=${1:?"Usage: build-image.sh <local tag> [build number]"}
build=${2:-$(date -u +%Y%m%d%H%M)}
version=$OFFICIAL_VERSION-$build
revision=$(git -C "$REPOSITORY_DIR" rev-parse HEAD 2>/dev/null || echo unknown)

labels=(
    "org.opencontainers.image.title=$APP-multifile"
    "org.opencontainers.image.description=Modified build of $APP_NAME $OFFICIAL_VERSION. Not an official release."
    "org.opencontainers.image.version=$version"
    "org.opencontainers.image.revision=$revision"
    "multifile.shared-code-revision=$(shared_code_commit)"
    "org.opencontainers.image.created=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    "org.opencontainers.image.authors="
    "org.opencontainers.image.vendor="
    "org.opencontainers.image.documentation="
    "org.opencontainers.image.url="
    "org.opencontainers.image.source=${GITHUB_REPOSITORY:+https://github.com/$GITHUB_REPOSITORY}"
    "org.opencontainers.image.ref.name=$version"
    "build_version=$APP-multifile $version"
    "maintainer="
    "multifile.database-version=$(database_version)"
    "multifile.official-image=${BASE_IMAGE%@*}"
)
label_arguments=()
for label in "${labels[@]}"; do
    label_arguments+=(--label "$label")
done

docker buildx build --load --platform linux/amd64 --target image --tag "$tag" --progress plain \
    --build-arg "SDK_IMAGE=$SDK_IMAGE" \
    --build-arg "NODE_IMAGE=$NODE_IMAGE" \
    --build-arg "BASE_IMAGE=$BASE_IMAGE" \
    --build-arg "FRAMEWORK=$FRAMEWORK" \
    --build-arg "APP=$APP" \
    --build-arg "PACKAGE_VERSION=$version" \
    "${label_arguments[@]}" \
    --file "$MULTIFILE_DIR/Dockerfile" "$REPOSITORY_DIR"
echo "Built $tag, version $version"
