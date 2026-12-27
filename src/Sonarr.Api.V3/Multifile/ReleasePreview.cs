using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace Sonarr.Api.V3.Multifile
{
    public enum ReleaseOutcome
    {
        Refuse,
        Add,
        Replace
    }

    public class ReleaseMultifileResource
    {
        public ReleaseOutcome Outcome { get; set; }

        /// <summary>Null when the quality is unknown.</summary>
        public int? CopyId { get; set; }

        /// <summary>The relative paths of the files that the release would replace.</summary>
        public List<string> Replaces { get; set; }

        /// <summary>The reason when the outcome is Refuse.</summary>
        public string Message { get; set; }
    }

    public interface IReleasePreview
    {
        /// <summary>
        /// Return what happens to the existing files when a person picks the release.
        /// The copy comes from the release name, and we decide again at the import,
        /// with the picture size of the file.
        /// </summary>
        ReleaseMultifileResource GetPreview(RemoteEpisode remoteEpisode);
    }

    public class ReleasePreview : IReleasePreview
    {
        private readonly IEpisodeVersionDecisions _decisions;
        private readonly ICopyListService _copyListService;

        public ReleasePreview(IEpisodeVersionDecisions decisions, ICopyListService copyListService)
        {
            _decisions = decisions;
            _copyListService = copyListService;
        }

        public ReleaseMultifileResource GetPreview(RemoteEpisode remoteEpisode)
        {
            if (remoteEpisode.Series == null || remoteEpisode.Episodes.Empty() || remoteEpisode.ParsedEpisodeInfo?.Quality == null)
            {
                return null;
            }

            var decisions = GetFiles(remoteEpisode).Select(Decide).ToList();
            var accepted = decisions.Where(d => !d.IsRefused).ToList();
            var replaces = accepted.SelectMany(d => d.Replaces).Select(r => r.RelativePath).Distinct().ToList();

            return new ReleaseMultifileResource
            {
                Outcome = GetOutcome(accepted, replaces),
                CopyId = _copyListService.Get().GetCopyId(remoteEpisode.ParsedEpisodeInfo.Quality),
                Replaces = replaces,
                Message = accepted.Any() ? null : decisions.First().Message
            };
        }

        /// <summary>
        /// A season pack normally has one file per episode, and the import decides for
        /// each file. So we also decide for each episode here.
        /// </summary>
        private static IEnumerable<RemoteEpisode> GetFiles(RemoteEpisode remoteEpisode)
        {
            if (!remoteEpisode.ParsedEpisodeInfo.FullSeason)
            {
                return new[] { remoteEpisode };
            }

            return remoteEpisode.Episodes.Select(episode => new RemoteEpisode
            {
                Release = remoteEpisode.Release,
                ParsedEpisodeInfo = remoteEpisode.ParsedEpisodeInfo,
                Series = remoteEpisode.Series,
                Episodes = new List<Episode> { episode },
                CustomFormats = remoteEpisode.CustomFormats,
                CustomFormatScore = remoteEpisode.CustomFormatScore,
                Languages = remoteEpisode.Languages,
                ReleaseSource = remoteEpisode.ReleaseSource
            });
        }

        private ReplacementDecision Decide(RemoteEpisode remoteEpisode)
        {
            var criteria = new SeasonSearchCriteria { Series = remoteEpisode.Series, Episodes = remoteEpisode.Episodes, InteractiveSearch = true, UserInvokedSearch = true };

            return _decisions.DecideGrab(remoteEpisode, criteria);
        }

        private static ReleaseOutcome GetOutcome(List<ReplacementDecision> accepted, List<string> replaces)
        {
            if (accepted.Empty())
            {
                return ReleaseOutcome.Refuse;
            }

            return replaces.Any() ? ReleaseOutcome.Replace : ReleaseOutcome.Add;
        }
    }
}
