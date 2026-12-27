#!/bin/bash
# Stop after the merge of an official release that a person has to approve.
# Usage: approve-release.sh
#
# Run it on the commit from merge-official-release.sh. A release needs approval
# when it changes the database, or a function that deletes, moves or overwrites
# files. Set APPROVED_RELEASE to the version to approve it.
. "$(dirname "$0")/common.sh"
load_settings
cd "$REPOSITORY_DIR" || exit

previous_commit=$(git show HEAD^:docker/multifile/settings.env | sed -n "s/^OFFICIAL_COMMIT=//p")
[ -n "$previous_commit" ] || fail "The previous official version is unknown."

# Calls that delete, move or overwrite a file, or start such an action for a
# movie or series.
file_calls='(Delete|Move|Copy|Clone|Rename|Transfer|Mirror|Empty|Remove|Replace)[A-Za-z]*(File|Folder|Directory|Subfolder)[A-Za-z]*\('
file_calls+='|(File|Directory)\.(Delete|Move|Copy|Replace|Create|OpenWrite|WriteAll[A-Za-z]*|AppendAll[A-Za-z]*)\(|\.MoveTo\('
file_calls+='|FileMode\.|OpenWriteStream|SaveStream|WriteAllText|[Uu]nlink|Syscall\.rename|[Rr]ecycleBinProvider\.|[Dd]eleteFiles|Delete(Movie|Series)[A-Za-z]*\('

# With --function-context, each part of the output contains the complete
# functions around a change, so we also find a new condition before a delete.
attributes=$(mktemp)
trap 'rm -f "$attributes"' EXIT
echo '*.cs diff=csharp' > "$attributes"
changes=$(git -c "core.attributesFile=$attributes" diff --no-color --no-ext-diff --no-renames --function-context \
    "$previous_commit" "$OFFICIAL_COMMIT" -- 'src/*.cs' ':(exclude)src/*Test*') \
    || fail "The official versions could not be compared."
changed_files=$(FILE_CALLS=$file_calls awk '
    BEGIN { calls = ENVIRON["FILE_CALLS"] }
    /^diff --git / { file = $NF; sub(/^b\//, "", file); next }
    /^(---|\+\+\+) [ab\/]/ { next }
    # All other code calls the functions in these classes.
    /^@@/ { if (file ~ /\/(I?DiskProvider|DiskProviderBase|DiskTransferService|RecycleBinProvider)\.cs$/) print file; next }
    # The name of a constructor can look like one of the calls.
    /^.[ \t]*(public|internal|protected|private) [A-Za-z]+\(/ { next }
    $0 ~ calls { print file }
' <<< "$changes" | sort -u)

reasons=()
previous_number=$(database_version "$previous_commit")
new_number=$(database_version "$OFFICIAL_COMMIT")
if [ "$new_number" -gt "$previous_number" ]; then
    reasons+=("It changes the database from number $previous_number to $new_number. After the first start of the new image, older images and older official versions cannot open the database any more.")
fi
if [ -n "$changed_files" ]; then
    reasons+=("It changes functions that delete, move or overwrite files, in:" "$changed_files")
fi

if [ "${#reasons[@]}" = 0 ]; then
    echo "$APP_NAME $OFFICIAL_VERSION needs no approval."
    add_summary "$APP_NAME $OFFICIAL_VERSION changes neither the database nor a function that deletes, moves or overwrites files."
    exit 0
fi

if [ "${APPROVED_RELEASE:-}" = "$OFFICIAL_VERSION" ]; then
    echo "$APP_NAME $OFFICIAL_VERSION was approved."
    add_summary "$APP_NAME $OFFICIAL_VERSION was approved by a person." "" '```text' "${reasons[@]}" '```'
    exit 0
fi

fail "$APP_NAME $OFFICIAL_VERSION needs approval." "${reasons[@]}" \
    "Compare the versions: https://github.com/$OFFICIAL_REPOSITORY/compare/$previous_commit...$OFFICIAL_COMMIT" \
    "To approve it, run this workflow by hand with approve-release set to $OFFICIAL_VERSION."
