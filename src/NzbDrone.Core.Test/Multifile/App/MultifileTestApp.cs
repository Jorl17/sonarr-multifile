using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.EpisodeImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;

namespace NzbDrone.Core.Test.Multifile
{
    public sealed partial class MultifileTestApp
    {
        public const string DatabaseName = "sonarr.db";
        public const string RestoreName = "sonarr.restore";

        /// <summary>How many episodes a new series has.</summary>
        public const int EpisodeCount = 4;

        /// <summary>Formats for the names of video files. In the second one, every file of an episode has the same name.</summary>
        public static readonly string[] NamingFormats = { "{Series Title} - S{season:00}E{episode:00} - {Quality Full}{-Release Group}", "{Series Title} - S{season:00}E{episode:00}", "{Series Title} - S{season:00}E{episode:00} - {Quality Title}" };

        public IEpisodeVersionEditor Editor => Get<IEpisodeVersionEditor>();

        /// <summary>Remove the series and add it again with another id, while an import is open.</summary>
        public static string GetSqlToAddOwnerAgain(Owner owner, int newId)
        {
            return $@"DELETE FROM ""EpisodeFiles"";
                      UPDATE ""Series"" SET ""Id"" = {newId} WHERE ""Id"" = {owner.Id};
                      UPDATE ""Episodes"" SET ""SeriesId"" = {newId}, ""EpisodeFileId"" = 0 WHERE ""SeriesId"" = {owner.Id}";
        }

        public static string GetSqlToGiveMainFileTo(Owner owner, Owner otherOwner)
        {
            return $@"UPDATE ""EpisodeFiles"" SET ""SeriesId"" = {otherOwner.Id} WHERE ""SeriesId"" = {owner.Id};
                      UPDATE ""Episodes"" SET ""EpisodeFileId"" = 0 WHERE ""SeriesId"" = {owner.Id}";
        }

        public void SetNaming(string format)
        {
            var naming = Get<INamingConfigService>().GetConfig();

            naming.RenameEpisodes = true;
            naming.StandardEpisodeFormat = format;
            Get<INamingConfigService>().Save(naming);
        }

        public Owner AddOwner(QualityProfile profile, string title = "Quiet Harbour")
        {
            return AddSeries(profile, title);
        }

        /// <summary>
        /// Return whether we keep the file until a person changes that. A file with an
        /// episode that is missing at the moment can become replaceable again.
        /// </summary>
        public bool IsKept(OwnerVersion version)
        {
            return !version.IsReplaceable && version.HasEveryEpisode;
        }

        public List<int> GetMainFileOwnerIds()
        {
            return Get<IMediaFileRepository>().All().Select(f => f.SeriesId).ToList();
        }

        /// <summary>Return the main files and the links to them, one line each.</summary>
        public List<string> GetOfficialRows()
        {
            var files = Get<IMediaFileRepository>().All().OrderBy(f => f.Id).Select(f => $"File {f.Id} of {f.SeriesId}: {f.RelativePath}, {f.Size}");
            var episodes = Get<IEpisodeRepository>().All().OrderBy(e => e.Id).Select(e => $"Episode {e.Id}: {e.EpisodeFileId}");

            return files.Concat(episodes).ToList();
        }

        public void Rename(Owner owner)
        {
            Get<IExecute<RenameSeriesCommand>>().Execute(new RenameSeriesCommand { SeriesIds = new List<int> { owner.Id } });
        }

        /// <summary>Add a series with one season.</summary>
        public Series AddSeries(QualityProfile profile, string title = "Quiet Harbour", int episodeCount = EpisodeCount)
        {
            var tvdbId = Get<ISeriesRepository>().All().Select(s => s.TvdbId).DefaultIfEmpty().Max() + 1;
            var series = Get<ISeriesRepository>().Insert(new Series
            {
                TvdbId = tvdbId,
                Title = title,
                CleanTitle = title.CleanSeriesTitle(),
                SortTitle = title.ToLowerInvariant(),
                TitleSlug = $"{title.ToLowerInvariant().Replace(' ', '-')}-{tvdbId}",
                Path = Path.Combine(LibraryFolder, title),
                QualityProfileId = profile.Id,
                SeriesType = SeriesTypes.Standard,
                SeasonFolder = true,
                Monitored = true,
                Runtime = 45,
                Seasons = new List<Season> { new Season { SeasonNumber = 1, Monitored = true } }
            });

            for (var number = 1; number <= episodeCount; number++)
            {
                AddEpisode(series, number);
            }

            return GetSeries(series.Id);
        }

        public Episode AddEpisode(Series series, int number, int season = 1)
        {
            return Get<IEpisodeRepository>().Insert(CreateEpisode(series, number, season));
        }

        public Series GetSeries(int id)
        {
            return Get<ISeriesService>().GetSeries(id);
        }

        public List<Episode> GetEpisodes(Series series)
        {
            return Get<IEpisodeRepository>().GetEpisodes(series.Id).OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).ToList();
        }

        public List<EpisodeVersion> GetVersions(Series series)
        {
            return Get<IEpisodeVersionReader>().GetVersions(GetSeries(series.Id));
        }

        /// <summary>Return the episodes that the name of the release or file contains.</summary>
        public List<Episode> FindEpisodes(Series series, string name)
        {
            var parsed = Parser.Parser.ParseTitle(name);

            return GetEpisodes(series)
                .Where(e => e.SeasonNumber == parsed.SeasonNumber && (parsed.FullSeason || parsed.EpisodeNumbers.Contains(e.EpisodeNumber)))
                .ToList();
        }

        public string Grab(Series series, TestRelease release, ReleaseSourceType source)
        {
            var downloadId = Guid.NewGuid().ToString("N").ToUpperInvariant();

            foreach (var episode in FindEpisodes(series, release.Title))
            {
                var history = new EpisodeHistory
                {
                    EventType = EpisodeHistoryEventType.Grabbed,
                    Date = DateTime.UtcNow,
                    SeriesId = series.Id,
                    EpisodeId = episode.Id,
                    SourceTitle = release.Title,
                    Quality = QualityParser.ParseQuality(release.Title),
                    Languages = new List<Language> { Language.English },
                    DownloadId = downloadId
                };

                history.Data.Add(EpisodeHistory.RELEASE_SOURCE, source.ToString());
                Get<IHistoryRepository>().Insert(history);
            }

            return downloadId;
        }

        public void ManualImport(Series series, ImportMode mode, params string[] paths)
        {
            ManualImport(series, mode, path => FindEpisodes(series, Path.GetFileNameWithoutExtension(path)), paths);
        }

        public void ManualImport(Series series, ImportMode mode, Func<string, List<Episode>> chooseEpisodes, params string[] paths)
        {
            Get<IExecute<ManualImportCommand>>().Execute(new ManualImportCommand
            {
                ImportMode = mode,
                Files = paths.Select(path => new ManualImportFile
                {
                    Path = path,
                    SeriesId = series.Id,
                    EpisodeIds = chooseEpisodes(path).Select(e => e.Id).ToList(),
                    Quality = QualityParser.ParseQuality(Path.GetFileNameWithoutExtension(path)),
                    Languages = new List<Language> { Language.English },
                    ReleaseGroup = Parser.Parser.ParseReleaseGroup(path)
                }).ToList()
            });
        }

        public void Scan(Series series)
        {
            Get<IDiskScanService>().Scan(GetSeries(series.Id));
        }

        public List<Owner> GetOwners()
        {
            return Get<ISeriesService>().GetAllSeries().OrderBy(s => s.Id).ToList();
        }

        public void MoveOwner(Owner owner, string destination)
        {
            Get<IExecute<MoveSeriesCommand>>().Execute(new MoveSeriesCommand { SeriesId = owner.Id, SourcePath = GetSeries(owner.Id).Path, DestinationPath = destination });
        }

        public void RemoveOwner(Owner owner, bool deleteFiles)
        {
            Get<ISeriesService>().DeleteSeries(new List<int> { owner.Id }, deleteFiles, false);
            WaitUntilIdle();
        }

        /// <summary>Refresh the series from a list of episode numbers of the first season.</summary>
        public void Refresh(Series series, IEnumerable<int> episodeNumbers)
        {
            var episodes = episodeNumbers.Select(number => CreateEpisode(series, number, 1)).ToList();

            Get<IRefreshEpisodeService>().RefreshEpisodeInfo(GetSeries(series.Id), episodes);
        }

        /// <summary>Delete a main file as the official API does for a person. The default is the main file of the first episode.</summary>
        public void DeleteMainFile(Series series, EpisodeVersion version = null)
        {
            var episodeFileId = version?.OfficialFile.Id ?? GetEpisodes(series).First().EpisodeFileId;

            Get<IDeleteMediaFiles>().DeleteEpisodeFile(GetSeries(series.Id), Get<IMediaFileService>().Get(episodeFileId));
        }

        /// <summary>Return the reasons why a release is rejected. The list is empty for a release that would be grabbed.</summary>
        public List<string> GetRejections(TestRelease release, bool isPicked = false)
        {
            var report = new ReleaseInfo
            {
                Title = release.Title,
                Size = 1_500_000_000,
                PublishDate = DateTime.UtcNow.AddDays(-1),
                Guid = Guid.NewGuid().ToString(),
                DownloadProtocol = NzbDrone.Core.Indexers.DownloadProtocol.Torrent,
                IndexerId = 0
            };

            var series = Get<ISeriesService>().GetAllSeries().First(m => release.Title.StartsWith(m.Title.Replace(' ', '.')));
            var episodes = FindEpisodes(series, release.Title);
            SearchCriteriaBase criteria = Regex.IsMatch(release.Title, @"S\d+E\d+")
                ? new SingleEpisodeSearchCriteria { SeasonNumber = episodes.First().SeasonNumber, EpisodeNumber = episodes.First().EpisodeNumber }
                : new SeasonSearchCriteria { SeasonNumber = episodes.First().SeasonNumber };

            criteria.Series = series;
            criteria.Episodes = episodes;
            criteria.InteractiveSearch = isPicked;
            criteria.UserInvokedSearch = isPicked;
            criteria.SceneTitles = new List<string> { series.Title };

            var decision = Get<IMakeDownloadDecision>().GetSearchDecision(new List<ReleaseInfo> { report }, criteria).Single();

            return decision.Rejections.Select(r => r.Message).ToList();
        }

        private static Episode CreateEpisode(Series series, int number, int season)
        {
            return new Episode
            {
                SeriesId = series.Id,
                TvdbId = (series.Id * 10000) + (season * 100) + number,
                SeasonNumber = season,
                EpisodeNumber = number,
                Title = $"Chapter {number}",
                AirDate = "2019-01-01",
                AirDateUtc = new DateTime(2019, 1, number, 0, 0, 0, DateTimeKind.Utc),
                Monitored = true
            };
        }

        private static void PrepareProfile(QualityProfile profile)
        {
            // The profiles of this app need nothing more.
        }

        private void Start()
        {
            Publish<SeriesStartupService, ApplicationStartingEvent>(new ApplicationStartingEvent());
        }

        private void DecorateOfficialRepositories(FaultInjector faults)
        {
            Decorate<IMediaFileRepository>(faults);
            Decorate<IMainEpisodeFileRepository>(faults);
            Decorate<IEpisodeRepository>(faults);
        }

        private List<ImportResult> ProcessDownload(string folder, Owner owner, DownloadClientItem item)
        {
            return Get<IDownloadedEpisodesImportService>().ProcessPath(folder, ImportMode.Auto, GetSeries(owner.Id), item);
        }
    }
}
