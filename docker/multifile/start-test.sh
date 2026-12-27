#!/bin/bash
# Check with which data folders the container refuses to start, and that it
# changes nothing in them.
# Usage: start-test.sh <image>
. "$(dirname "$0")/common.sh"
load_settings
. "$MULTIFILE_DIR/containers.sh"

image=${1:?"Usage: start-test.sh <image>"}
database=${DATABASE_FILES%% *}
postgres_variable=$(tr '[:lower:]' '[:upper:]' <<< "$APP_NAME")__POSTGRES__
report=()

# Owner, mode, size, time and content of everything in a data folder.
snapshot() {
    in_image "$image" 'cd /config && find . -exec stat -c "%n %u:%g %a %s %y" {} + | sort && find . -type f -exec sha256sum {} + | sort' \
        --volume "$1:/config:ro"
}

# Start a container and expect that it stops with a message.
# Usage: expect_stop <description> <text in the message> [docker options]
expect_stop() {
    local description=$1 message=$2 waited=0 code
    shift 2
    start "$image" "$@"
    while is_running; do
        [ "$waited" -lt 60 ] || show_log_and_fail "$description: the container is still running."
        sleep 1
        waited=$((waited + 1))
    done
    code=$(docker inspect --format '{{.State.ExitCode}}' "$TEST_PREFIX")
    [ "$code" = 1 ] || show_log_and_fail "$description: the exit code is $code."
    docker logs "$TEST_PREFIX" 2>&1 | grep -F '[multifile] STOPPED: ' | grep -Fq -- "$message" \
        || show_log_and_fail "$description: the message does not contain \"$message\"."
    echo "PASSED: $description"
    report+=("- Passed: $description")
}

# Make a data folder with a shell command, and expect that it is refused and
# not changed.
# Usage: expect_refusal <description> <text in the message> <command> [docker options]
expect_refusal() {
    local description=$1 message=$2 command=$3 folder before after
    shift 3
    new_volume folder
    in_image "$image" "cd /config && $command && chown -R 4321:4321 /config" --volume "$folder:/config"
    before=$(snapshot "$folder")
    expect_stop "$description" "$message" --volume "$folder:/config" "$@"
    after=$(snapshot "$folder")
    [ "$before" = "$after" ] || { diff <(echo "$before") <(echo "$after") || true; fail "$description: the folder was changed."; }
}

not_ours="was not made by this modified build"
no_copy="is not marked as a complete copy"
no_database="contains no database of $APP_NAME"
adopt=(--env MULTIFILE_ADOPT_DATABASE=true)
with_database="echo data > $database"

expect_refusal "an official database" "$not_ours" "$with_database"
expect_refusal "an official database with MULTIFILE_ADOPT_DATABASE=false" "$not_ours" "$with_database" --env MULTIFILE_ADOPT_DATABASE=false
expect_refusal "a PostgreSQL server in config.xml" "$not_ours" "echo '<Config><PostgresHost>server</PostgresHost></Config>' > config.xml"
expect_refusal "a PostgreSQL connection string in config.xml" "$not_ours" \
    "echo '<Config><PostgresMainDbConnectionString>Host=server</PostgresMainDbConnectionString></Config>' > config.xml"
expect_refusal "a PostgreSQL server in a variable" "$not_ours" "echo '<Config></Config>' > config.xml" --env "${postgres_variable}HOST=server"
expect_refusal "a PostgreSQL connection string in a variable" "$not_ours" "echo '<Config></Config>' > config.xml" \
    --env "${postgres_variable}MainDbConnectionString=Host=server"
expect_refusal "a folder with backups and no database" "$no_database" \
    "echo '<Config></Config>' > config.xml && mkdir Backups && echo data > $database-wal"
expect_refusal "a data folder that is one level deeper" "$no_database" "mkdir $APP && echo data > $APP/$database"
expect_refusal "the database of another application" "$no_database" "echo data > other.db"
expect_refusal "a hidden file" "$no_database" "echo data > .hidden"
expect_refusal "an empty folder with MULTIFILE_ADOPT_DATABASE=true" "$no_database" true "${adopt[@]}"
expect_refusal "another database with MULTIFILE_ADOPT_DATABASE=true" "$no_database" "echo data > other.db" "${adopt[@]}"
expect_refusal "a marked folder without a database" "its database is missing" "echo id > $MARKER_FILE"
expect_refusal "an official database with MULTIFILE_ADOPT_DATABASE=true" "$no_copy" "$with_database" "${adopt[@]}"
expect_refusal "a folder that was used before and has no marker file" "$no_copy" \
    "$with_database && touch $COPY_FILE-used" "${adopt[@]}"
expect_refusal "a copy without MULTIFILE_ADOPT_DATABASE" "$not_ours" "$with_database && touch $COPY_FILE"
expect_refusal "a copy without a database" "$no_database" "touch $COPY_FILE" "${adopt[@]}"
expect_refusal "a folder that the user of the container cannot read" "cannot be read" "$with_database && chmod 700 ." --user 5432:5432
expect_stop "no data folder" "no folder is mounted"

add_summary "### Data folders that are refused" "" "${report[@]}"
echo "PASSED: every data folder in start-test.sh"
