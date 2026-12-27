# shellcheck shell=bash
# Functions for tests that run the application in containers. Source it after
# common.sh.
#
# The containers have no network, so that no test depends on a service on the
# internet. We send requests from inside the container.

TEST_PREFIX=multifile-test-$APP-$$
START_TIMEOUT=${START_TIMEOUT:-300}
volumes=()

remove_containers() {
    docker ps --all --quiet --filter "name=^$TEST_PREFIX" | xargs docker rm --force --volumes >/dev/null 2>&1 || true
}

remove_everything() {
    remove_containers
    if [ "${#volumes[@]}" -gt 0 ]; then
        docker volume rm "${volumes[@]}" >/dev/null 2>&1 || true
    fi
}
trap remove_everything EXIT

# Create a volume and set the variable with the given name to its name.
new_volume() {
    local volume=$TEST_PREFIX-${#volumes[@]}
    docker volume create "$volume" >/dev/null
    volumes+=("$volume")
    printf -v "$1" '%s' "$volume"
}

# Run a shell command in the image without starting the application.
# Usage: in_image <image> <command> [docker options]
in_image() {
    local image=$1 command=$2
    shift 2
    docker run --rm --platform linux/amd64 --network none "$@" --entrypoint bash "$image" -c "$command"
}

# Usage: start <image> [docker options]
start() {
    local image=$1
    shift
    remove_containers
    docker run --detach --name "$TEST_PREFIX" --platform linux/amd64 --network none \
        --env PUID=1234 --env PGID=2345 "$@" "$image" >/dev/null
}

in_container() {
    docker exec "$TEST_PREFIX" "$@"
}

is_running() {
    [ "$(docker inspect --format '{{.State.Running}}' "$TEST_PREFIX")" = true ]
}

stop() {
    docker stop --time 60 "$TEST_PREFIX" >/dev/null
}

show_log_and_fail() {
    docker logs "$TEST_PREFIX" 2>&1 | tail -60
    fail "$@"
}

wait_until_ready() {
    local waited=0
    until in_container curl --silent --fail "http://localhost:$PORT/ping" 2>/dev/null | grep -q '"OK"'; do
        is_running || show_log_and_fail "The container stopped during the start."
        [ "$waited" -lt "$START_TIMEOUT" ] || show_log_and_fail "The application did not start in $START_TIMEOUT seconds."
        sleep 2
        waited=$((waited + 2))
    done
}

# Usage: request <path> [curl options]
request() {
    local path=$1 key
    shift
    key=$(in_container sed -n 's|.*<ApiKey>\(.*\)</ApiKey>.*|\1|p' /config/config.xml)
    in_container curl --silent --show-error --fail-with-body --header "X-Api-Key: $key" \
        "$@" "http://localhost:$PORT$path" \
        || fail "The request for $path did not work."
}

# Usage: api <method> <path after /api/v3/> [JSON body]
api() {
    local body=${3:-}
    request "/api/v3/$2" --request "$1" --header 'Content-Type: application/json' ${body:+--data "$body"}
}
