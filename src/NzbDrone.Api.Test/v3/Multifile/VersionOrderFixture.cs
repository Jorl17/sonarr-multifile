using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;
using Sonarr.Api.V3.Multifile;

namespace NzbDrone.Api.Test.v3.Multifile
{
    [TestFixture]
    public class VersionOrderFixture : TestBase<MultifileVersionController>
    {
        private readonly Series _series = new () { Id = 1, Path = "/tv/Quiet Harbour", QualityProfile = new QualityProfile() };

        [SetUp]
        public void SetUp()
        {
            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(1)).Returns(_series);
            Mocker.GetMock<IEpisodeService>().Setup(s => s.GetEpisodeBySeries(1)).Returns(new List<Episode>());
            Mocker.GetMock<ICustomFormatCalculationService>()
                .Setup(s => s.ParseCustomFormat(It.IsAny<EpisodeFile>(), It.IsAny<Series>()))
                .Returns(new List<CustomFormat>());
            Mocker.GetMock<ICopyListService>().Setup(s => s.Get()).Returns(new CopyList(new[]
            {
                new MultifileCopy { Id = 1, Name = "4K", Start = CopyStart.From2160p },
                new MultifileCopy { Id = 2, Name = "1080p and lower", Start = CopyStart.Lowest }
            }));
        }

        [Test]
        public void should_sort_by_copy_episode_picture_size_and_path_but_not_by_main_file()
        {
            Mocker.GetMock<IEpisodeVersionReader>().Setup(r => r.GetVersions(_series)).Returns(new List<EpisodeVersion>
            {
                Version("unknown", 2, 1, null, true),
                Version("second episode", 2, 2, 1080, false),
                Version("720p main", 2, 1, 720, true),
                Version("1080p b", 2, 1, 1080, false),
                Version("1080p a", 2, 1, 1080, false),
                Version("4K", 1, 2, 2160, false)
            });

            Subject.GetVersions(1).Select(v => v.RelativePath)
                .Should().Equal("4K", "1080p a", "1080p b", "720p main", "unknown", "second episode");
        }

        private static EpisodeVersion Version(string path, int copyId, int episode, int? height, bool isMain)
        {
            var mediaInfo = height.HasValue ? CreateMediaInfo(height.Value) : null;

            return new EpisodeVersion
            {
                RelativePath = path,
                CopyId = copyId,
                IsMain = isMain,
                Episodes = new List<StoredEpisode> { new () { Id = episode, SeasonNumber = 1, EpisodeNumber = episode } },
                OfficialFile = isMain ? new EpisodeFile { RelativePath = path, Quality = new QualityModel(Quality.Unknown), MediaInfo = mediaInfo } : null,
                StoredFile = isMain ? null : new MultifileFile { RelativePath = path, Quality = new QualityModel(Quality.Unknown), MediaInfo = mediaInfo }
            };
        }

        private static MediaInfoModel CreateMediaInfo(int height)
        {
            return new MediaInfoModel
            {
                Width = height * 16 / 9,
                Height = height,
                AudioLanguages = new List<string>(),
                Subtitles = new List<string>()
            };
        }
    }
}
