using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeRefreshes
    {
        /// <summary>Lock the series before its episodes are updated, and note which file each episode has.</summary>
        EpisodeRefresh Start(int seriesId);
    }

    public class EpisodeRefreshes : IEpisodeRefreshes
    {
        private readonly IEpisodeRepository _episodeRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public EpisodeRefreshes(IEpisodeRepository episodeRepository,
                                IMediaFileRepository mediaFileRepository,
                                IMultifileFileRepository multifileFileRepository,
                                IEpisodeReconciler reconciler,
                                IOwnerLocks ownerLocks,
                                Logger logger)
        {
            _episodeRepository = episodeRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _reconciler = reconciler;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public EpisodeRefresh Start(int seriesId)
        {
            var ownerLock = _ownerLocks.Enter(seriesId);

            try
            {
                var previousEpisodes = new SeriesEpisodes(_episodeRepository.GetEpisodes(seriesId));

                return new EpisodeRefresh(() => Complete(seriesId, previousEpisodes), ownerLock);
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        private void Complete(int seriesId, SeriesEpisodes previousEpisodes)
        {
            try
            {
                StoreLostEpisodes(seriesId, previousEpisodes);
                _reconciler.Reconcile(seriesId);
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to update the files of the series after a refresh. We try again before the next import");
            }
        }

        /// <summary>
        /// Write all episodes of a file to our table when the refresh removed some of
        /// them. When an episode is added again with a new id, we link it to the file
        /// again.
        /// </summary>
        private void StoreLostEpisodes(int seriesId, SeriesEpisodes previousEpisodes)
        {
            var currentEpisodes = new SeriesEpisodes(_episodeRepository.GetEpisodes(seriesId));
            var storedFiles = _multifileFileRepository.GetByOwner(seriesId);

            foreach (var officialFile in _mediaFileRepository.GetFilesBySeries(seriesId))
            {
                var previous = previousEpisodes.LinkedTo(officialFile.Id).Select(SeriesEpisodes.ToStored).ToList();

                if (previous.All(e => currentEpisodes.Contains(e.Id)))
                {
                    continue;
                }

                var storedFile = storedFiles.FirstOrDefault(s => s.Size == officialFile.Size && RelativePaths.AreSame(s.RelativePath, officialFile.RelativePath)) ??
                                 EpisodeFileMapper.ToStoredFile(officialFile, new List<StoredEpisode>(), false);

                storedFile.Episodes = storedFile.Episodes.Concat(previous).DistinctBy(e => e.Id).ToList();
                _multifileFileRepository.Save(storedFile);
            }
        }
    }

    /// <summary>One refresh of the episodes of a series. Dispose it to release the lock of the series.</summary>
    public sealed class EpisodeRefresh : IDisposable
    {
        private readonly Action _complete;
        private readonly IDisposable _ownerLock;
        private bool _isCompleted;

        public EpisodeRefresh(Action complete, IDisposable ownerLock)
        {
            _complete = complete;
            _ownerLock = ownerLock;
        }

        /// <summary>
        /// Link files to episodes that have a new id. Call this before other code can
        /// start a search for the episodes.
        /// </summary>
        public void Complete()
        {
            _isCompleted = true;
            _complete();
        }

        public void Dispose()
        {
            try
            {
                if (!_isCompleted)
                {
                    Complete();
                }
            }
            finally
            {
                _ownerLock.Dispose();
            }
        }
    }
}
