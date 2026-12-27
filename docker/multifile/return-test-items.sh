# shellcheck shell=bash
# A series for return-test.sh. The first two episodes are in one file, the
# third has a file of its own, and the fourth has no file. The third episode
# also gets a second copy that is kept.

owner_parameter=seriesId
rescan_command='{"name": "RescanSeries", "seriesId": 1}'

# Commands that create the files. The size of each file is in the rows below.
item_files='
season="/library/items/Test Series/Season 01"
mkdir -p "$season"
head -c 1000 /dev/urandom > "$season/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv"
head -c 1000 /dev/urandom > "$season/Test Series - S01E03 - Third WEBDL-1080p.mkv"'
second_copy_file='head -c 2000 /dev/urandom > "/library/items/Test Series/Season 01/Test Series - S01E03 - Third WEBDL-2160p.mkv"'

item_rows=$(cat <<'SQL'
INSERT INTO Series (Id, TvdbId, TvRageId, Title, TitleSlug, CleanTitle, SortTitle, Status, Images, Path, Monitored, SeasonFolder, LastInfoSync, Runtime, SeriesType, UseSceneNumbering, FirstAired, Year, Seasons, Actors, Ratings, Genres, QualityProfileId, Tags, Added, TvMazeId, OriginalLanguage)
VALUES (1, 999999901, 0, 'Test Series', 'test-series', 'testseries', 'test series', 1, '[]', '/library/items/Test Series', 1, 1, '2026-01-01 00:00:00Z', 45, 0, 0, '2001-01-01 00:00:00Z', 2001, '[{"seasonNumber": 1, "monitored": true, "images": []}]', '[]', '{}', '[]', 1, '[1]', '2026-01-01 00:00:00Z', 0, 1);
INSERT INTO EpisodeFiles (Id, SeriesId, SeasonNumber, Quality, Size, DateAdded, RelativePath, Languages)
VALUES (1, 1, 1, '{"quality": 3, "revision": {"version": 1, "real": 0, "isRepack": false}}', 1000, '2026-01-01 00:00:00Z', 'Season 01/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv', '[1]'),
       (2, 1, 1, '{"quality": 3, "revision": {"version": 1, "real": 0, "isRepack": false}}', 1000, '2026-01-01 00:00:00Z', 'Season 01/Test Series - S01E03 - Third WEBDL-1080p.mkv', '[1]');
INSERT INTO Episodes (Id, SeriesId, SeasonNumber, EpisodeNumber, Title, EpisodeFileId, Monitored, AirDateUtc, AirDate, Ratings, Images, UnverifiedSceneNumbering, TvdbId, Runtime)
VALUES (1, 1, 1, 1, 'Pilot', 1, 1, '2001-01-01 00:00:00Z', '2001-01-01', '{}', '[]', 0, 999999911, 45),
       (2, 1, 1, 2, 'Pilot 2', 1, 1, '2001-01-01 00:00:00Z', '2001-01-01', '{}', '[]', 0, 999999912, 45),
       (3, 1, 1, 3, 'Third', 2, 1, '2001-01-08 00:00:00Z', '2001-01-08', '{}', '[]', 0, 999999913, 45),
       (4, 1, 1, 4, 'Fourth', 0, 1, '2001-01-15 00:00:00Z', '2001-01-15', '{}', '[]', 0, 999999914, 45);
SQL
)

second_copy_rows=$(cat <<'SQL'
INSERT INTO MultifileFiles (OwnerId, Episodes, RelativePath, Size, Replaceable, Quality, Languages, IndexerFlags, ReleaseType, DateAdded)
VALUES (1, '[{"id": 3, "seasonNumber": 1, "episodeNumber": 3}]', 'Season 01/Test Series - S01E03 - Third WEBDL-2160p.mkv', 2000, 0, '{"quality": 18, "revision": {"version": 1, "real": 0, "isRepack": false}}', '[1]', 0, 1, '2026-01-01 00:00:00Z');
SQL
)
versions_with_second_copy='extra kept Season 01/Test Series - S01E03 - Third WEBDL-2160p.mkv
main kept Season 01/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv
main kept Season 01/Test Series - S01E03 - Third WEBDL-1080p.mkv'

# In the last part of the test, we delete this main file.
replaced_main_file='Season 01/Test Series - S01E03 - Third WEBDL-1080p.mkv'
versions_after_promotion='main kept Season 01/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv
main kept Season 01/Test Series - S01E03 - Third WEBDL-2160p.mkv'

expect_items() {
    local items
    items=$(api GET 'episode?seriesId=1&includeEpisodeFile=true' \
        | jq -r '.[] | "\(.episodeNumber) \(.hasFile) \(.episodeFile.relativePath)"' | sort)
    [ "$items" = "1 true Season 01/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv
2 true Season 01/Test Series - S01E01-E02 - Pilot WEBDL-1080p.mkv
3 true Season 01/Test Series - S01E03 - Third WEBDL-1080p.mkv
4 false null" ] || fail "The episodes are not complete:" "$items"
}

expect_promoted_file() {
    local file
    file=$(api GET 'episode?seriesId=1&includeEpisodeFile=true' | jq -r '.[] | select(.episodeNumber == 3) | .episodeFile.relativePath')
    [ "$file" = "Season 01/Test Series - S01E03 - Third WEBDL-2160p.mkv" ] || fail "The main file of the third episode is \"$file\"."
}
