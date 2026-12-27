#!/bin/bash
# Check that an image contains everything and starts with the data folders that
# we allow. The other data folders are in start-test.sh.
# Usage: smoke-test.sh <image> [--unmodified-source]
#
# With --unmodified-source the image can be a build of the official source. We
# then skip the checks of our changes in the application: the marker file it
# writes, and its own refusal of a folder with an official database.
. "$(dirname "$0")/common.sh"
load_settings
. "$MULTIFILE_DIR/containers.sh"

image=${1:?"Usage: smoke-test.sh <image> [--unmodified-source]"}
unmodified_source=${2:-}
database=${DATABASE_FILES%% *}
report=()

passed() {
    echo "PASSED: $1"
    report+=("- Passed: $1")
}

skipped() {
    echo "SKIPPED: $1"
    report+=("- Skipped: $1")
}

test_application() {
    [ "$unmodified_source" != --unmodified-source ]
}

expect_equal() {
    [ "$2" = "$3" ] || show_log_and_fail "$1 is \"$3\" and not \"$2\"."
}

copy_volume() {
    in_image "$image" "cp -a /from/. /to/ && rm -f '/to/$MARKER_FILE' && chown -R 4321:4321 /to" \
        --volume "$1:/from:ro" --volume "$2:/to"
}

echo "== Files in the image"
missing=$(comm -23 \
    <(in_image "$BASE_IMAGE" "cd /app/$APP/bin && find . -type f ! -path './UI/*' | sort") \
    <(in_image "$image" "cd /app/$APP/bin && find . -type f ! -path './UI/*' | sort"))
[ -z "$missing" ] || fail "These files of the official image are missing:" "$missing"
package_info=$(in_image "$image" "cat /app/$APP/package_info")
grep -qx 'UpdateMethod=docker' <<< "$package_info" || fail "UpdateMethod is not docker."
in_image "$image" 'sqlite3 :memory: "select 1"' > /dev/null || fail "sqlite3 does not run."
grep -q "^PackageVersion=$OFFICIAL_VERSION-.*multifile" <<< "$package_info" || fail "package_info does not contain our version."
passed "the image contains every program file of the official image"

echo "== Empty data folder"
new_volume own
start "$image" --volume "$own:/config"
wait_until_ready
status=$(api GET system/status)
expect_equal "The version" "$OFFICIAL_VERSION" "$(jq -r .version <<< "$status")"
expect_equal "The update method" docker "$(jq -r .packageUpdateMechanism <<< "$status")"
script=$(in_container sed -n 's/.*src="\([^"]*\.js\)".*/\1/p' "/app/$APP/bin/UI/index.html" | head -1)
[ -n "$script" ] || fail "The page of the web interface contains no script."
request "$script" > /dev/null
docker exec --user 1234:2345 "$TEST_PREFIX" "/app/$APP/bin/ffprobe" -version > /dev/null \
    || fail "ffprobe does not run as the user of the application."
expect_equal "The owner of the database" 1234:2345 "$(in_container stat -c %u:%g "/config/$database")"
passed "the application starts with an empty folder: $(jq -r '"\(.appName) \(.version), package \(.packageVersion)"' <<< "$status")"
if test_application; then
    in_container test -s "/config/$MARKER_FILE" || fail "The application did not write $MARKER_FILE."
    passed "the application marks a new folder"
else
    skipped "the application marks a new folder"
    in_container touch "/config/$MARKER_FILE"
fi
stop

echo "== Marked folder with a database"
# The file contains two ids for a moment while the application changes the id.
in_image "$image" "printf '\nanother-id' >> '/config/$MARKER_FILE'" --volume "$own:/config"
start "$image" --volume "$own:/config"
wait_until_ready
stop
passed "the application starts again with its own folder"

echo "== Data folders that are refused"
# Bash 3 can end a script after an error with the exit code 0, so we also check
# that the last line was printed.
output=$("$MULTIFILE_DIR/start-test.sh" "$image" | tee /dev/stderr) || fail "A data folder was not refused."
grep -q '^PASSED: every data folder' <<< "$output" || fail "start-test.sh ended too early."
passed "the container refuses other data folders and changes nothing in them"

new_volume unmarked
copy_volume "$own" "$unmarked"
if test_application; then
    echo "== The application without the start script"
    database_checksum="sha256sum /config/$database"
    before=$(in_image "$image" "$database_checksum" --volume "$unmarked:/config:ro")
    result=0
    output=$(in_image "$image" "timeout 60 /app/$APP/bin/$APP_NAME -nobrowser -exitimmediately -data=/config 2>&1" \
        --volume "$unmarked:/config") || result=$?
    if [ "$result" -eq 0 ] || ! grep -q 'MULTIFILE_ADOPT_DATABASE' <<< "$output"; then
        echo "$output" | tail -40
        fail "The application did not refuse the folder. Its exit code is $result."
    fi
    expect_equal "The database" "$before" "$(in_image "$image" "$database_checksum" --volume "$unmarked:/config:ro")"
    passed "the application itself refuses a folder with an official database"
else
    skipped "the application itself refuses a folder with an official database"
fi

echo "== Copy of an official database, with MULTIFILE_ADOPT_DATABASE=true"
in_image "$image" "touch '/config/$COPY_FILE'" --volume "$unmarked:/config"
# With this /init the container ends before the application starts, as when the
# computer is switched off at that moment.
in_image "$image" 'printf "#!/bin/bash\necho the application would start here\n" > /init && exec multifile-start' \
    --volume "$unmarked:/config" --env MULTIFILE_ADOPT_DATABASE=true > /dev/null \
    || fail "The start script refused a complete copy."
in_image "$image" "test -e '/config/$COPY_FILE' && ! test -e '/config/$MARKER_FILE'" --volume "$unmarked:/config:ro" \
    || fail "The copy cannot be used again after an interrupted first start."
start "$image" --volume "$unmarked:/config" --env MULTIFILE_ADOPT_DATABASE=true
wait_until_ready
if test_application; then
    in_container test -s "/config/$MARKER_FILE" || fail "The application did not mark the adopted folder."
    copies=$(in_container find /config -mindepth 2 -name "$database" -size +0)
    [ -n "$copies" ] || fail "The application did not copy the database before adopting it."
    passed "the application copies the database before adopting it"
fi
stop
passed "the application starts with an adopted database, also after an interrupted first start"
test_application || in_image "$image" "touch '/config/$MARKER_FILE'" --volume "$unmarked:/config"
start "$image" --volume "$unmarked:/config" --env MULTIFILE_ADOPT_DATABASE=true
wait_until_ready
# With a pipe, grep -q could end first, and docker would then report an error.
output=$(docker logs "$TEST_PREFIX" 2>&1)
grep -q 'MULTIFILE_ADOPT_DATABASE is still true' <<< "$output" \
    || show_log_and_fail "There is no message that MULTIFILE_ADOPT_DATABASE is still true."
in_container test ! -e "/config/$COPY_FILE" || fail "The file $COPY_FILE is still there after the second start."
stop
passed "a second start with MULTIFILE_ADOPT_DATABASE=true prints a message and ends the permission to adopt"

add_summary "### Smoke test" "" "${report[@]}"
