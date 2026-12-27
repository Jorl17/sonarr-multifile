#!/bin/bash
# Compile the commit that is checked out and run the unit tests in a container:
# first the official tests, then our own tests in parts that run side by side.
# Usage: unit-tests.sh [--quick | --official-only]
#
# With --quick we run only our own tests, without the slowest ones. This is for
# use during work and does not replace the complete run. With --official-only
# we run only the official tests, for a source that has no tests of ours.
. "$(dirname "$0")/common.sh"
load_settings

mode=${1:-}
case $mode in ''|--quick|--official-only) ;; *) fail "Usage: unit-tests.sh [--quick | --official-only]";; esac
require_shared_code
shared_commit=$(shared_code_commit)
image=$(test_tools_image)
log=$(mktemp)
trap 'rm -f "$log"' EXIT

# The files of a submodule are not in the archive of the repository, so we add
# them as a second archive.
source_archives() {
    git -C "$REPOSITORY_DIR" archive HEAD
    if [ -n "$shared_commit" ]; then
        git -C "$REPOSITORY_DIR/$SHARED_CODE" archive --prefix="$SHARED_CODE/" "$shared_commit"
    fi
}

# Some tests of ours move files between two file systems. In these tests,
# MULTIFILE_TEST_SECOND_DISK is the folder on the second one. Other tests need
# folders that cannot be read, so we remove the capabilities with which root can
# read and change every file.
#
# The filter of each part comes from test-parts.sh in the submodule. Each part
# has its own copy of the compiled tests, because the tests create their
# temporary folders there, and its own second file system.
source_archives | docker run --rm --interactive --name "multifile-unit-tests-$APP-$$" \
    --cap-drop DAC_OVERRIDE --cap-drop DAC_READ_SEARCH \
    --tmpfs /second-disk-1:size=1g --tmpfs /second-disk-2:size=1g --tmpfs /second-disk-3:size=1g \
    ${NUGET_VOLUME:+--volume "$NUGET_VOLUME:/root/.nuget"} "$image" bash -c '
    set -e
    case $(uname -m) in
        x86_64) runtime=linux-x64;;
        aarch64) runtime=linux-arm64;;
        *) echo "ERROR: There are no tests for the processor $(uname -m)."; exit 1;;
    esac
    mkdir /work && cd /work && tar x --ignore-zeros
    if ! ./build.sh --backend -r "$runtime" -f "$0" > /tmp/build.log 2>&1; then
        grep -E "error|warning" /tmp/build.log | sort -u | tail -40
        echo "ERROR: The source does not compile."
        exit 1
    fi
    tests=/work/_tests/$0/$runtime
    parts_script=/work/$1/Tests/test-parts.sh

    # We add a filter to a copy of the official script, so that its own filters
    # and its list of projects also apply to each part.
    sed "s/^WHERE=\"Category!=ManualTest\"/WHERE=\"Category!=ManualTest\&\$EXTRA_FILTER\"/" "$tests/publish/test.sh" > /tmp/test.sh
    grep -q EXTRA_FILTER /tmp/test.sh || { echo "ERROR: The filter in test.sh has changed. Correct unit-tests.sh."; exit 1; }

    # Run the tests that match the filter in a folder. Print the class, the name
    # and the result of each test in a Multifile namespace. The totals of a project
    # do not include tests that ended without a result, for example because a
    # public website for tests could not be reached, so we print these too.
    run_tests() {
        cd "$1"
        EXTRA_FILTER=$2 bash /tmp/test.sh Linux Unit Test
        sed -nE "s/.*<test-case .* fullname=\"[A-Za-z0-9_.]*\.Multifile\.([A-Za-z0-9_]+\.[A-Za-z0-9_]+).* result=\"([^\"]*)\".*/Test of ours: \1 \2/p" TestResult*.xml
        sed -nE "s/.*<test-case .* fullname=\"([^\"]*)\" methodname=.* result=\"Inconclusive\".*/Test without a result: \1/p" TestResult*.xml
    }

    if [ "$2" != --quick ]; then
        echo "== Official tests"
        (run_tests "$tests/publish" "FullyQualifiedName!~Test.Multifile.")
    fi
    [ "$2" != --official-only ] || exit 0

    for part in 1 2 3; do
        filter=$(sh "$parts_script" "$part" ${2:+quick})
        cp -r "$tests/publish" "$tests/part-$part"
        (MULTIFILE_TEST_SECOND_DISK=/second-disk-$part run_tests "$tests/part-$part" "$filter" > "/tmp/part-$part.log" 2>&1) &
    done
    wait
    for part in 1 2 3; do
        echo "== Part $part of our tests"
        cat "/tmp/part-$part.log"
        grep -qE "^(Passed|Failed)! " "/tmp/part-$part.log" || { echo "ERROR: There is no test result for part $part of our tests."; exit 1; }
    done
' "$FRAMEWORK" "$SHARED_CODE" "$mode" 2>&1 | tee "$log" || fail "The tests could not be run."

# test.sh also ends without an error when tests fail, so we read the results.
if grep -qE '^Failed!|^Test Run Aborted|test host process crashed' "$log"; then
    fail "Unit tests failed:" "$(grep -E '^ +Failed ' "$log" | sort -u)"
fi
if [ "$mode" != --quick ]; then
    for project in Api Common Core Host Libraries Mono Update; do
        grep -qE "^Passed! .*$APP_NAME\.$project\.Test\.dll" "$log" \
            || fail "There is no test result for $APP_NAME.$project.Test.dll."
    done
fi

# Each source file with tests of ours must have a test that passed. This also
# shows when the files of the submodule are not compiled into the test project,
# or when a class is in none of the parts.
has_tests='^ *\[(Test|TestCase|TestCaseSource)[](,]'
test_files=$(
    git -C "$REPOSITORY_DIR" grep -lE "$has_tests" HEAD -- 'src/*.Test/*Multifile/*.cs' || true
    if [ -n "$shared_commit" ]; then
        git -C "$REPOSITORY_DIR/$SHARED_CODE" grep -lE "$has_tests" "$shared_commit" || true
    fi
)
if [ "$mode" = "" ]; then
    [ -n "$test_files" ] || fail "There are no tests of ours in this source."
    missing=$(for file in $test_files; do
        class=$(basename "$file" .cs)
        grep -qE "^Test of ours: $class\.[^ ]+ Passed" "$log" || echo "$class"
    done)
    [ -z "$missing" ] || fail "No test passed in these classes of ours:" "$missing"
    # The test with new seeds runs only when someone sets a number of seeds. The
    # one with a real reflink runs only on a disk that supports reflinks. The other
    # tests of its class run on every disk.
    skipped=$(grep -E '^Test of ours: .* (Skipped|Inconclusive)$' "$log" \
        | grep -vF -e 'RandomSequenceFixture.should_never_lose_a_kept_file_with_new_seeds ' \
            -e 'ReflinkDiskFixture.should_copy_with_a_reflink_on_a_disk_that_supports_it ' | sort -u) || skipped=
    [ -z "$skipped" ] || fail "These tests of ours were skipped, for example because something they need is missing:" "$skipped"
fi
our_tests=$(grep -cE '^Test of ours: .* Passed' "$log") || our_tests=0

add_summary "### Unit tests" "" '```text' "$(grep '^Passed!' "$log")" "Passed tests of ours, included in the last three lines: $our_tests" \
    "$(grep '^Test of ours: ReflinkDiskFixture.* Skipped$' "$log" || true)" \
    "$(grep '^Test without a result: ' "$log" | grep -vF '.Windows.' || true)" '```'
