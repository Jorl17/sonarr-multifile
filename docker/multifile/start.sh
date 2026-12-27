#!/bin/bash
# Entry point of the image. We check the data folder before anything else in
# the container runs, because the normal start changes the owner of every file
# in it. We start only with a folder that is marked as ours, with a complete copy
# of a folder of the official application, or with an empty folder.
set -u

. /etc/multifile/settings.env
data=/config
adopt=${MULTIFILE_ADOPT_DATABASE:-}
adopt=${adopt,,}
# Whoever copies a data folder writes this file into the copy when the copy is
# complete. The folder of the official application never contains it, so we
# refuse that folder also when MULTIFILE_ADOPT_DATABASE stays true.
copy_file=$data/$COPY_FILE

stop() {
    printf '[multifile] STOPPED: %s\n' "$1" >&2
    shift
    printf '[multifile] %s\n' "Nothing in the folder was changed." "$@" >&2
    exit 1
}

# Without a data folder, Docker mounts a volume with a random name, which is
# deleted with the container.
has_own_folder() {
    local source
    source=$(awk -v folder="$data" '$5 == folder { print $4 }' /proc/self/mountinfo | tail -1)
    [ -n "$source" ] && ! [[ $source =~ /[0-9a-f]{64}/_data$ ]]
}

has_postgres() {
    local prefix=${APP_NAME^^}__POSTGRES__ name
    for name in HOST MAINDBCONNECTIONSTRING; do
        name=$(compgen -e | grep -ix "$prefix$name" | head -1)
        [ -z "$name" ] || [ -z "${!name}" ] || return 0
    done
    grep -Eqs '<Postgres(Host|MainDbConnectionString)>[^<]+' "$data/config.xml"
}

has_database() {
    local name
    for name in $DATABASE_FILES; do
        [ -e "$data/$name" ] || [ -L "$data/$name" ] && return 0
    done
    has_postgres
}

has_own_folder \
    || stop "no folder is mounted as $data, so the database would be deleted with the container." \
        "Mount the data folder as $data and start the container again."
content=$(ls -A "$data" 2> /dev/null) && [ -x "$data" ] \
    || stop "the data folder cannot be read." "Check its owner and permissions."

if [ -f "$data/$MARKER_FILE" ]; then
    has_database \
        || stop "the data folder was used by this modified build, but its database is missing." \
            "Check that the right folder is mounted, or put the database back."
    # The application has marked the folder, so nobody can adopt it again.
    [ ! -e "$copy_file" ] || mv -f "$copy_file" "$copy_file-used" \
        || echo "[multifile] The file $COPY_FILE could not be renamed."
    [ "$adopt" != true ] \
        || echo "[multifile] MULTIFILE_ADOPT_DATABASE is still true, and it is not needed any more. Set it to false."
elif has_database; then
    [ "$adopt" = true ] \
        || stop "the data folder contains a database that was not made by this modified build." \
            "Use a complete copy of the folder, with an empty file $COPY_FILE in it." \
            "Then set MULTIFILE_ADOPT_DATABASE=true and start the container with the copy."
    [ -f "$copy_file" ] \
        || stop "MULTIFILE_ADOPT_DATABASE is true, but the data folder is not marked as a complete copy." \
            "Never use the folder of the official application itself. Stop that application, copy its whole folder," \
            "create an empty file $COPY_FILE in the finished copy, and start the container with the copy."
elif [ "$adopt" = true ]; then
    stop "MULTIFILE_ADOPT_DATABASE is true, but the data folder contains no database of $APP_NAME." \
        "Check that the right folder is mounted. For a new installation, set it to false."
elif [ -n "$content" ]; then
    stop "the data folder is not empty, but it contains no database of $APP_NAME." \
        "Check that the right folder is mounted. A new installation needs an empty folder."
fi

exec /init "$@"
