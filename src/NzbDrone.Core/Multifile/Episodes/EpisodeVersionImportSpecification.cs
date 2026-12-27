using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Compare a downloaded file with the existing versions of its episodes. This
    /// check takes the place of the official upgrade checks for imports.
    /// </summary>
    public class EpisodeVersionImportSpecification : IImportDecisionEngineSpecification
    {
        private readonly IEpisodeVersionDecisions _decisions;
        private readonly IHistoryRepository _historyRepository;

        public EpisodeVersionImportSpecification(IEpisodeVersionDecisions decisions, IHistoryRepository historyRepository)
        {
            _decisions = decisions;
            _historyRepository = historyRepository;
        }

        public ImportSpecDecision IsSatisfiedBy(LocalEpisode localEpisode, DownloadClientItem downloadClientItem)
        {
            if (IsAlreadyImported(localEpisode, downloadClientItem))
            {
                return ImportSpecDecision.Reject(ImportRejectionReason.EpisodeAlreadyImported, "This file of the download was already imported");
            }

            var decision = _decisions.DecideImport(localEpisode);

            return decision.IsRefused
                ? ImportSpecDecision.Reject(GetReason(decision.Reason), decision.Message)
                : ImportSpecDecision.Accept();
        }

        private static ImportRejectionReason GetReason(RefusalReason reason)
        {
            return reason switch
            {
                RefusalReason.NotAnUpgrade => ImportRejectionReason.NotQualityUpgrade,
                RefusalReason.PartialCoverage => ImportRejectionReason.ExistingFileHasMoreEpisodes,
                _ => ImportRejectionReason.Unknown
            };
        }

        /// <summary>
        /// Return whether this source file was imported after the last time its
        /// release was grabbed. A person can delete or move the result, and the
        /// download must not come back.
        /// </summary>
        private bool IsAlreadyImported(LocalEpisode localEpisode, DownloadClientItem downloadClientItem)
        {
            if (downloadClientItem?.DownloadId.IsNullOrWhiteSpace() != false)
            {
                return false;
            }

            var history = _historyRepository.FindByDownloadId(downloadClientItem.DownloadId)
                .Where(h => h.SeriesId == localEpisode.Series.Id)
                .ToList();

            var lastImport = history
                .Where(h => h.EventType == EpisodeHistoryEventType.DownloadFolderImported && h.Data.GetValueOrDefault("droppedPath") == localEpisode.Path)
                .MaxBy(h => h.Date);

            var lastGrab = history.Where(h => h.EventType == EpisodeHistoryEventType.Grabbed).MaxBy(h => h.Date);

            return lastImport != null && (lastGrab == null || lastImport.Date >= lastGrab.Date);
        }
    }
}
