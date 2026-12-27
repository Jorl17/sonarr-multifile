using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;
using Sonarr.Api.V3.Multifile;

namespace NzbDrone.Api.Test.v3.Multifile
{
    [TestFixture]
    public class ReleasePreviewFixture : TestBase<ReleasePreview>
    {
        [SetUp]
        public void SetUp()
        {
            Mocker.GetMock<ICopyListService>().Setup(s => s.Get()).Returns(new CopyList(new[] { new MultifileCopy { Id = 2, Start = CopyStart.Lowest } }));
        }

        [Test]
        public void should_list_the_files_that_a_season_pack_replaces_in_each_episode()
        {
            GivenDecision(1, ReplacementDecision.Replace(ReplacementOutcome.Main, new List<ExistingVersion> { new () { RelativePath = "S01E01.mkv" } }));
            GivenDecision(2, ReplacementDecision.Add(ReplacementOutcome.Main, true));
            GivenDecision(3, ReplacementDecision.Refuse(RefusalReason.NotAnUpgrade, "Not better"));

            var preview = Subject.GetPreview(CreateRelease(true, 1, 2, 3));

            preview.Outcome.Should().Be(ReleaseOutcome.Replace);
            preview.Replaces.Should().Equal("S01E01.mkv");
            preview.CopyId.Should().Be(2);
            preview.Message.Should().BeNull();
        }

        [Test]
        public void should_refuse_a_season_pack_when_every_episode_is_refused()
        {
            GivenDecision(1, ReplacementDecision.Refuse(RefusalReason.NotAnUpgrade, "Not better"));
            GivenDecision(2, ReplacementDecision.Refuse(RefusalReason.NotAnUpgrade, "Not better"));

            var preview = Subject.GetPreview(CreateRelease(true, 1, 2));

            preview.Outcome.Should().Be(ReleaseOutcome.Refuse);
            preview.Message.Should().Be("Not better");
        }

        [Test]
        public void should_decide_once_for_a_file_with_two_episodes()
        {
            GivenDecision(1, ReplacementDecision.Add(ReplacementOutcome.Main, true));

            Subject.GetPreview(CreateRelease(false, 1, 2)).Outcome.Should().Be(ReleaseOutcome.Add);

            Mocker.GetMock<IEpisodeVersionDecisions>()
                  .Verify(d => d.DecideGrab(It.Is<RemoteEpisode>(r => r.Episodes.Count == 2), It.IsAny<SearchCriteriaBase>()), Times.Once());
        }

        private void GivenDecision(int firstEpisodeId, ReplacementDecision decision)
        {
            Mocker.GetMock<IEpisodeVersionDecisions>()
                  .Setup(d => d.DecideGrab(It.Is<RemoteEpisode>(r => r.Episodes.First().Id == firstEpisodeId), It.IsAny<SearchCriteriaBase>()))
                  .Returns(decision);
        }

        private static RemoteEpisode CreateRelease(bool isFullSeason, params int[] episodeIds)
        {
            return new RemoteEpisode
            {
                Series = new Series(),
                Episodes = episodeIds.Select(id => new Episode { Id = id }).ToList(),
                ParsedEpisodeInfo = new ParsedEpisodeInfo { FullSeason = isFullSeason, Quality = new QualityModel(Quality.WEBDL1080p) }
            };
        }
    }
}
