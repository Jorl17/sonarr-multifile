using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Events;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>Remove our rows of a series that was removed from the library.</summary>
    public class SeriesDeletedHandler : IHandle<SeriesDeletedEvent>
    {
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IFirstScan _firstScan;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public SeriesDeletedHandler(IMultifileFileRepository multifileFileRepository,
                                   IMultifileStateRepository stateRepository,
                                   IFirstScan firstScan,
                                   IOwnerLocks ownerLocks,
                                   Logger logger)
        {
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _firstScan = firstScan;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public void Handle(SeriesDeletedEvent message)
        {
            using var sharedLock = _ownerLocks.EnterShared();
            var seriesIds = message.Series.Select(m => m.Id).ToList();

            message.Series.ForEach(WarnAboutOpenMove);
            _multifileFileRepository.DeleteForOwners(seriesIds);
            _stateRepository.DeleteForOwners(seriesIds);
            seriesIds.ForEach(_firstScan.MarkScanned);
        }

        /// <summary>We forget an unfinished move with its series, so a person must be able to find the files.</summary>
        private void WarnAboutOpenMove(Series series)
        {
            foreach (var (_, move) in _stateRepository.GetFolderMoves().Where(m => m.OwnerId == series.Id))
            {
                _logger.Warn("'{0}' was removed while its folder was moving from '{1}' to '{2}'. Its files can be in both folders", series, move.Source, move.Destination);

                if (Directory.Exists(move.TemporaryPath))
                {
                    _logger.Warn("Copies from this move can also be in '{0}'", move.TemporaryPath);
                }
            }
        }
    }
}
