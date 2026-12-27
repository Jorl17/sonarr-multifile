using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Finish interrupted imports and moves of folders, and repair the roles of the
    /// files at startup. This event comes before the scheduler and the queued commands
    /// start.
    /// </summary>
    public class SeriesStartupService : IHandle<ApplicationStartingEvent>
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeRepository _episodeRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IReplacementOperations _operations;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly ISeriesFolderMoves _folderMoves;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public SeriesStartupService(ISeriesRepository seriesRepository,
                                   IEpisodeRepository episodeRepository,
                                   IMediaFileRepository mediaFileRepository,
                                   IMultifileFileRepository multifileFileRepository,
                                   IReplacementOperations operations,
                                   IEpisodeReconciler reconciler,
                                   IRecycleBinPaths recycleBinPaths,
                                   ISeriesFolderMoves folderMoves,
                                   IOwnerLocks ownerLocks,
                                   Logger logger)
        {
            _seriesRepository = seriesRepository;
            _episodeRepository = episodeRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _operations = operations;
            _reconciler = reconciler;
            _recycleBinPaths = recycleBinPaths;
            _folderMoves = folderMoves;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public void Handle(ApplicationStartingEvent message)
        {
            _logger.Info("This is {0}, a modified build of Sonarr {1}", ModifiedBuild.Name, BuildInfo.Version);

            FindRecycleBin();
            var seriesWithOpenMove = RecoverFolderMoves();

            var allSeries = _seriesRepository.All().ToList();
            var linkedFileIds = _episodeRepository.All().Select(e => e.EpisodeFileId).ToHashSet();

            var seriesWithUnlinkedFile = _mediaFileRepository.All().Where(f => !linkedFileIds.Contains(f.Id)).Select(f => f.SeriesId).ToHashSet();
            var seriesWithStoredFile = _multifileFileRepository.All().Select(f => f.OwnerId).ToHashSet();

            foreach (var series in allSeries)
            {
                if (seriesWithOpenMove.Contains(series.Id) || seriesWithStoredFile.Contains(series.Id) || seriesWithUnlinkedFile.Contains(series.Id) || HasUnfinishedImport(series))
                {
                    Reconcile(series);
                }
            }
        }

        /// <summary>Write the id file into a recycle bin that was set before the first start of this build.</summary>
        private void FindRecycleBin()
        {
            try
            {
                if (_recycleBinPaths.IsUnavailable)
                {
                    _logger.Warn("The recycle bin is not available, so no file can be replaced. Check that its disk is mounted");
                }
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to check the recycle bin");
            }
        }

        private List<int> RecoverFolderMoves()
        {
            try
            {
                return _folderMoves.RecoverAll();
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to finish the moves of folders that were running when the app ended. We try again before the next scan or import");
                return new List<int>();
            }
        }

        private bool HasUnfinishedImport(Series series)
        {
            try
            {
                return _operations.HasUnfinished(series.Path);
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to look for unfinished imports in '{0}'", series.Path);
                return false;
            }
        }

        private void Reconcile(Series series)
        {
            try
            {
                using (_ownerLocks.Enter(series.Id))
                {
                    _reconciler.Reconcile(series.Id);
                }
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to repair the files of '{0}'. We try again before the next import", series);
            }
        }
    }
}
