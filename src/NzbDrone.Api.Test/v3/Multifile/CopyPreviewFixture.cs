using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;
using Sonarr.Api.V3.Multifile;

namespace NzbDrone.Api.Test.v3.Multifile
{
    [TestFixture]
    public class CopyPreviewFixture : TestBase<MultifileCopyController>
    {
        private readonly CopyList _oldList = new (new[] { new MultifileCopy { Id = 1, Name = "Everything", Start = CopyStart.Lowest } });
        private readonly CopyList _newList = new (new[]
        {
            new MultifileCopy { Id = -1, Name = "1080p", Start = CopyStart.From1080p },
            new MultifileCopy { Id = 1, Name = "Lower", Start = CopyStart.Lowest }
        });

        private readonly CopyListResource _request = new () { Copies = new List<CopyResource>() };

        [SetUp]
        public void SetUp()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetAllSeries()).Returns(new List<Series>
            {
                new () { Id = 1, Title = "Winter Lights" },
                new () { Id = 2, Title = "Amber Coast" }
            });
        }

        [Test]
        public void should_sort_by_title_season_and_episode()
        {
            GivenFiles(File(1, 1, 1), File(2, 2, 1), File(2, 1, 10), File(2, 1, 2, 3));

            var files = Subject.Preview(_request).ChangesCopy;

            files.Select(f => f.Title).Should().Equal("Amber Coast", "Amber Coast", "Amber Coast", "Winter Lights");
            files.Select(f => f.SeasonNumber).Should().Equal(1, 1, 2, 1);
            files.First().EpisodeNumbers.Should().Equal(2, 3);
            files.First().FromCopyId.Should().Be(1);
            files.First().ToName.Should().Be("1080p");
        }

        [Test]
        public void should_sort_the_files_of_an_episode_by_picture_size()
        {
            var smaller = File(1, 1, 1);
            var larger = File(1, 1, 1);
            smaller.RelativePath = "a.mkv";
            smaller.MediaInfo.Height = 800;
            larger.RelativePath = "b.mkv";
            GivenFiles(smaller, larger);

            var files = Subject.Preview(_request).ChangesCopy;

            files.Select(f => f.RelativePath).Should().Equal("b.mkv", "a.mkv");
        }

        [Test]
        public void should_return_the_first_200_files_and_the_complete_total()
        {
            GivenFiles(Enumerable.Range(1, 201).Reverse().Select(number => File(1, 1, number)).ToArray());

            var preview = Subject.Preview(_request);

            preview.TotalChangesCopy.Should().Be(201);
            preview.ChangesCopy.Should().HaveCount(200);
            preview.ChangesCopy.First().EpisodeNumbers.Should().Equal(1);
            preview.ChangesCopy.Last().EpisodeNumbers.Should().Equal(200);
        }

        private void GivenFiles(params CopyFile[] files)
        {
            Mocker.GetMock<ICopyListService>()
                  .Setup(s => s.Preview(It.IsAny<List<MultifileCopy>>()))
                  .Returns(new CopyListChange(_oldList, _newList, files.ToList()));
        }

        private static CopyFile File(int seriesId, int season, params int[] episodeNumbers)
        {
            return new EpisodeCopyFile
            {
                OwnerId = seriesId,
                RelativePath = $"{season}x{episodeNumbers.First()}.mkv",
                MediaInfo = new MediaInfoModel { Width = 1920, Height = 1080 },
                Episodes = episodeNumbers.Select(number => new StoredEpisode { SeasonNumber = season, EpisodeNumber = number }).ToList()
            };
        }
    }
}
