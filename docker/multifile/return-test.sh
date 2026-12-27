#!/bin/bash
# Check the way from the official image to ours and back. We start with a data
# folder of the official image, use a copy of it with our image, and go back
# and forth. Items, settings, our own tables and the files in the library must
# be the same each time.
# Usage: return-test.sh <image> [--unmodified-source]
#
# With --unmodified-source the image can be a build of the official source,
# which has no tables for second copies and writes no marker file. We then skip
# the parts about second copies.
. "$(dirname "$0")/common.sh"
load_settings
. "$MULTIFILE_DIR/containers.sh"

image=${1:?"Usage: return-test.sh <image> [--unmodified-source]"}
unmodified_source=${2:-}
database=/config/${DATABASE_FILES%% *}
new_volume official_data
new_volume data
new_volume library
volumes_in_use=(--volume "$data:/config" --volume "$library:/library")

# Commands and times of scheduled tasks are different after every start.
volatile_tables='Commands|ScheduledTasks|sqlite_sequence'

passed() { echo "PASSED: $1"; }

# Run SQL from standard input in the database of a volume.
run_sql() {
    docker run --rm --interactive --platform linux/amd64 --network none --volume "$1:/config" \
        --entrypoint sqlite3 "$image" -bail "$database"
}

dump_database() {
    run_sql "$data" <<< .dump | grep -vE "^INSERT INTO \"?($volatile_tables)\"? " | sort
}

checksums() {
    in_image "$image" 'cd /library && find . -type f -exec sha256sum {} + | sort' --volume "$library:/library:ro"
}

# Start an image with the copied data folder.
start_with() {
    start "$1" "${volumes_in_use[@]}" "${@:2}"
    wait_until_ready
}

# Check the settings with which the official version replaces no file on its
# own, and moves files to the recycle bin before it replaces or deletes them.
expect_safe_settings() {
    [ "$(api GET config/mediamanagement | jq -r '"\(.recycleBin) \(.recycleBinCleanupDays) \(.downloadPropersAndRepacks)"')" = "/library/recycle-bin 30 doNotPrefer" ] \
        || fail "The settings for media management are different."
    [ "$(api GET qualityprofile | jq 'map(select(.upgradeAllowed)) | length')" = 0 ] || fail "Upgrades are on in a profile."
    [ "$(api GET config/importlist | jq -r .listSyncLevel)" != removeAndDelete ] || fail "Import lists can delete files."
}

# Start an image, check the items over the API, and stop it.
use_with() {
    start_with "$1"
    expect_items
    [ "$(api GET tag | jq -r '.[].label')" = return-test ] || fail "The tag is missing."
    expect_safe_settings
    stop
}

expect_same() {
    local what=$1 before=$2 after=$3
    if [ "$before" != "$after" ]; then
        diff <(echo "$before") <(echo "$after") | cut -c1-300 | head -40
        fail "$what."
    fi
}

expect_same_files() {
    expect_same "$1 changed files in the library" "$files_before" "$(checksums)"
}

# Scan the folder of the first item and wait for the end of the scan.
rescan() {
    local id waited=0
    id=$(api POST command "$rescan_command" | jq .id)
    until [ "$(api GET "command/$id" | jq -r .status)" = completed ]; do
        [ "$waited" -lt 120 ] || show_log_and_fail "The scan did not finish."
        sleep 1
        waited=$((waited + 1))
    done
}

# Print the files of the first item: main or extra, kept or not, and the path.
versions() {
    api GET "multifile/version?$owner_parameter=1" \
        | jq -r '.[] | "\(if .isMain then "main" else "extra" end) \(if .keep then "kept" else "replaceable" end) \(.relativePath)"' | sort
}

. "$MULTIFILE_DIR/return-test-items.sh"

echo "== The official image creates a database, and a person prepares it for the switch"
in_image "$image" 'mkdir -p /library/items /library/recycle-bin && chown -R 1234:2345 /library' --volume "$library:/library"
start "$BASE_IMAGE" --volume "$official_data:/config" --volume "$library:/library"
wait_until_ready
api POST rootfolder '{"path": "/library/items"}' > /dev/null
api POST tag '{"label": "return-test"}' > /dev/null
settings=$(api GET config/mediamanagement \
    | jq -c '.recycleBin = "/library/recycle-bin" | .recycleBinCleanupDays = 30 | .downloadPropersAndRepacks = "doNotPrefer"')
api PUT config/mediamanagement "$settings" > /dev/null
for id in $(api GET qualityprofile | jq '.[].id'); do
    profile=$(api GET "qualityprofile/$id" | jq -c '.upgradeAllowed = false')
    api PUT "qualityprofile/$id" "$profile" > /dev/null
done
expect_safe_settings
stop
in_image "$image" "$item_files
chown -R 1234:2345 /library/items" --volume "$library:/library"
run_sql "$official_data" <<< "$item_rows"
in_image "$image" "cp -a /from/. /to/ && touch '/to/$COPY_FILE'" --volume "$official_data:/from:ro" --volume "$data:/to"
passed "the official image has the four safe settings"

echo "== Our image uses a copy of the data folder"
start_with "$image" --env MULTIFILE_ADOPT_DATABASE=true
if [ "$unmodified_source" = --unmodified-source ]; then
    in_container touch "/config/$MARKER_FILE"
else
    waited=0
    until [ "$(api GET multifile/status | jq .firstScan.running)" = false ]; do
        [ "$waited" -lt 300 ] || show_log_and_fail "The first scan did not finish."
        sleep 1
        waited=$((waited + 1))
    done
fi
expect_items
stop
has_our_tables=$(run_sql "$data" <<< "SELECT COUNT(*) FROM sqlite_master WHERE name = 'MultifileFiles'")
if [ "$has_our_tables" -eq 1 ]; then
    in_image "$image" "$second_copy_file
chown -R 1234:2345 /library/items" --volume "$library:/library"
    run_sql "$data" <<< "$second_copy_rows"
elif [ "$unmodified_source" != --unmodified-source ]; then
    fail "The database has no table MultifileFiles."
fi

use_with "$image"
files_before=$(checksums)
database_before=$(dump_database)
passed "our image has all items"

use_with "$BASE_IMAGE"
expect_same "The official version changed the database" "$database_before" "$(dump_database)"
expect_same_files "The official version"
passed "the official version opens the database with all items, settings and main files"

use_with "$image"
expect_same "The database is different after the return to our image" "$database_before" "$(dump_database)"
expect_same_files "Our image"
passed "our image opens the database again and everything is the same"

if [ "$has_our_tables" -eq 0 ]; then
    echo "SKIPPED: this source has no second copies"
    add_summary "### Return test" "" "The official version $OFFICIAL_VERSION opened our database, and our image opened it again. Items, settings and files were the same. This source has no second copies, so their part was skipped."
    exit 0
fi

echo "== A changed list of copies"
start_with "$image"
expect_same "The second copy is different after the return" "$versions_with_second_copy" "$(versions)"
copies=$(api GET multifile/copy | jq -c '{copies: (map(select(.start == 2160) | {id, name: "Four K", start}) + [{name: "Full HD", start: 1080}] + map(select(.start == 0) | {id, name: "Small", start}))}')
token=$(api POST multifile/copy/preview "$copies" | jq -r .token)
api PUT multifile/copy "$(jq -c --arg token "$token" '.token = $token' <<< "$copies")" > /dev/null
copies_before=$(api GET multifile/copy)
[ "$(jq -r 'map(.name) | join(",")' <<< "$copies_before")" = "Four K,Full HD,Small" ] || fail "The list of copies was not changed:" "$copies_before"
stop
use_with "$BASE_IMAGE"
expect_same_files "The official version"
start_with "$image"
expect_same "The list of copies is different after the return" "$copies_before" "$(api GET multifile/copy)"
expect_same "The second copy is different after the return" "$versions_with_second_copy" "$(versions)"
expect_same_files "Our image"
stop
passed "the changed list of copies and the kept files are the same after another return"

echo "== The official version starts with its old data folder"
start "$BASE_IMAGE" --volume "$official_data:/config" --volume "$library:/library"
wait_until_ready
expect_safe_settings
rescan
expect_safe_settings
stop
expect_same_files "The official version with its old data folder"
passed "the official version changes no file when it starts and scans with its old data folder"

echo "== The second copy becomes the main file"
start_with "$image"
deleted_checksum=$(checksums | grep -F "/$replaced_main_file" | cut -d ' ' -f 1)
main_id=$(api GET "multifile/version?$owner_parameter=1" | jq -r --arg path "$replaced_main_file" '.[] | select(.isMain and .relativePath == $path) | .id')
request "/api/v3/multifile/version/$main_id" --request DELETE > /dev/null
rescan
expect_same "The second copy did not become the main file" "$versions_after_promotion" "$(versions)"
api POST multifile/actions/prepare-for-official > /dev/null
stop
files_before=$(checksums)
grep -q "^$deleted_checksum  ./recycle-bin/.*/$(basename "$replaced_main_file")\$" <<< "$files_before" \
    || fail "The deleted main file is not in the recycle bin:" "$files_before"
start_with "$BASE_IMAGE"
expect_safe_settings
rescan
expect_promoted_file
stop
expect_same_files "The official version"
start_with "$image"
rescan
expect_same "The files are different after the return" "$versions_after_promotion" "$(versions)"
stop
expect_same_files "Our image"
passed "the former second copy is the main file in both versions, and it is still kept"

add_summary "### Return test" "" "The official version $OFFICIAL_VERSION opened our database, and our image opened it again. Items, settings, copies and kept files were the same each time. The official version also started with its old data folder and changed no file."
