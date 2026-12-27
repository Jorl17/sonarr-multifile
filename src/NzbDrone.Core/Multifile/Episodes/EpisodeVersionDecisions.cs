using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.History;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeVersionDecisions
    {
        /// <summary>Decide about a release before we send it to the download client.</summary>
        ReplacementDecision DecideGrab(RemoteEpisode remoteEpisode, SearchCriteriaBase searchCriteria);

        /// <summary>Decide about a file on disk, from the rows and files at this moment.</summary>
        ReplacementDecision DecideImport(LocalEpisode localEpisode);

        VersionSource GetSource(LocalEpisode localEpisode);
    }

    public class EpisodeVersionDecisions : IEpisodeVersionDecisions
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IEpisodeVersionComparerFactory _comparerFactory;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IHistoryRepository _historyRepository;
        private readonly IVideoFileInfoReader _videoFileInfoReader;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IFirstScan _firstScan;
        private readonly IFileIdentities _identities;
        private readonly ICopyRepository _copyRepository;

        public EpisodeVersionDecisions(ISeriesRepository seriesRepository,
                                       IEpisodeVersionReader versionReader,
                                       IEpisodeVersionComparerFactory comparerFactory,
                                       IMultifileStateRepository stateRepository,
                                       IHistoryRepository historyRepository,
                                       IVideoFileInfoReader videoFileInfoReader,
                                       IRecycleBinPaths recycleBinPaths,
                                       IFirstScan firstScan,
                                       IFileIdentities identities,
                                       ICopyRepository copyRepository)
        {
            _seriesRepository = seriesRepository;
            _versionReader = versionReader;
            _comparerFactory = comparerFactory;
            _stateRepository = stateRepository;
            _historyRepository = historyRepository;
            _videoFileInfoReader = videoFileInfoReader;
            _recycleBinPaths = recycleBinPaths;
            _firstScan = firstScan;
            _identities = identities;
            _copyRepository = copyRepository;
        }

        public ReplacementDecision DecideGrab(RemoteEpisode remoteEpisode, SearchCriteriaBase searchCriteria)
        {
            var isPicked = searchCriteria is { InteractiveSearch: true };
            var copyId = _copyRepository.GetList().GetCopyId(remoteEpisode.ParsedEpisodeInfo.Quality);

            if (isPicked && copyId == null)
            {
                // The picture size decides at the import. Until then we can only add the file.
                return ReplacementDecision.Add(ReplacementOutcome.Extra, false);
            }

            if (!isPicked && _firstScan.BlocksAutomaticGrab(remoteEpisode.Series.Id))
            {
                return ReplacementDecision.Refuse(RefusalReason.FirstScan, "The folder was not scanned yet, so it can contain files that are not in the library");
            }

            var source = isPicked ? VersionSource.PickedRelease : VersionSource.Automatic;
            var request = CreateRequest(remoteEpisode.Series, remoteEpisode.Episodes, source, copyId);

            return Decide(request, _comparerFactory.ForGrab(remoteEpisode, searchCriteria));
        }

        public ReplacementDecision DecideImport(LocalEpisode localEpisode)
        {
            var source = GetSource(localEpisode);
            var request = CreateRequest(localEpisode.Series, localEpisode.Episodes, source, GetCopyId(localEpisode));

            if (source == VersionSource.AlreadyInFolder)
            {
                var ownPath = localEpisode.Series.Path.GetRelativePath(GetPathInSeries(localEpisode));

                request.Existing.RemoveAll(e => RelativePaths.AreSame(e.RelativePath, ownPath));
            }

            foreach (var version in request.Existing)
            {
                var path = Path.Combine(localEpisode.Series.Path, version.RelativePath);

                version.IsFromSameCommand = localEpisode.ManualImportBatch?.ImportedPaths.Contains(path) == true;
            }

            return Decide(request, _comparerFactory.ForImport(localEpisode));
        }

        public VersionSource GetSource(LocalEpisode localEpisode)
        {
            if (localEpisode.Series.Path.IsParentPath(GetPathInSeries(localEpisode)))
            {
                return VersionSource.AlreadyInFolder;
            }

            if (localEpisode.ManualImportBatch != null)
            {
                return VersionSource.ManualImport;
            }

            var downloadId = localEpisode.DownloadItem?.DownloadId;

            if (downloadId.IsNullOrWhiteSpace())
            {
                return VersionSource.Automatic;
            }

            var lastGrab = _historyRepository.FindByDownloadId(downloadId)
                .Where(h => h.EventType == EpisodeHistoryEventType.Grabbed)
                .MaxBy(h => h.Date);

            return lastGrab?.Data.GetValueOrDefault(EpisodeHistory.RELEASE_SOURCE) == nameof(ReleaseSourceType.InteractiveSearch)
                ? VersionSource.PickedRelease
                : VersionSource.Automatic;
        }

        private ReplacementDecision Decide(ReplacementRequest request, IVersionComparer comparer)
        {
            var decision = ReplacementPolicy.Decide(request, comparer);

            if (decision.Replaces.Any() && _recycleBinPaths.Find() == null)
            {
                return ReplacementDecision.Refuse(RefusalReason.NoRecycleBin, "The new file would replace an existing one, and no recycle bin is available. Set one in the media management settings. When one is set, check that its disk is mounted. To use an emptied folder, remove its path, save, and enter it again");
            }

            return decision;
        }

        private ReplacementRequest CreateRequest(Series series, List<Episode> episodes, VersionSource source, int? copyId)
        {
            // The series of a decision can be older than the last import.
            var currentSeries = _seriesRepository.Get(series.Id);
            var versions = _versionReader.GetVersions(currentSeries);
            var episodeIds = episodes.Select(e => e.Id).ToHashSet();
            var seasonNumbers = episodes.Select(e => e.SeasonNumber).ToHashSet();

            return new ReplacementRequest
            {
                Items = episodeIds,
                CopyId = copyId,
                Source = source,
                HasVanishedFile = HasVanishedFile(series.Id, episodes),
                HasUnknownVideo = source == VersionSource.Automatic && _versionReader.GetUnknownVideos(currentSeries, versions, seasonNumbers).Any(),
                Existing = versions.Cast<ExistingVersion>().ToList()
            };
        }

        private bool HasVanishedFile(int seriesId, List<Episode> episodes)
        {
            var requested = new SeriesEpisodes(episodes);

            return _stateRepository.GetVanishedFiles(seriesId).Values.Any(f => f.BlocksAutomatic && requested.Find(f.Episodes).Any());
        }

        private string GetPathInSeries(LocalEpisode localEpisode)
        {
            return _identities.GetPathBelow(localEpisode.Series.Path, localEpisode.Path);
        }

        private int? GetCopyId(LocalEpisode localEpisode)
        {
            localEpisode.MediaInfo ??= _videoFileInfoReader.GetMediaInfo(localEpisode.Path);

            return _copyRepository.GetList().GetCopyId(localEpisode.MediaInfo);
        }
    }
}
