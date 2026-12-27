using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Compare a release with the existing versions of its episodes. This check takes
    /// the place of the official checks that only look at the main files.
    /// </summary>
    public class EpisodeVersionGrabSpecification : IDownloadDecisionEngineSpecification
    {
        private readonly IEpisodeVersionDecisions _decisions;

        public EpisodeVersionGrabSpecification(IEpisodeVersionDecisions decisions)
        {
            _decisions = decisions;
        }

        public SpecificationPriority Priority => SpecificationPriority.Disk;
        public RejectionType Type => RejectionType.Permanent;

        public DownloadSpecDecision IsSatisfiedBy(RemoteEpisode subject, SearchCriteriaBase searchCriteria)
        {
            var decision = _decisions.DecideGrab(subject, searchCriteria);

            return decision.IsRefused
                ? DownloadSpecDecision.Reject(GetReason(decision.Reason), decision.Message)
                : DownloadSpecDecision.Accept();
        }

        private static DownloadRejectionReason GetReason(RefusalReason reason)
        {
            return reason switch
            {
                RefusalReason.UnknownCopy => DownloadRejectionReason.QualityNotWanted,
                RefusalReason.NotAnUpgrade => DownloadRejectionReason.DiskHigherPreference,
                RefusalReason.PartialCoverage => DownloadRejectionReason.ExistingFileHasMoreEpisodes,
                _ => DownloadRejectionReason.DiskUpgradesNotAllowed
            };
        }
    }
}
