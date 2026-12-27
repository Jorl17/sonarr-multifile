using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// The official build works on the database for a while, and then this build
    /// starts again. We make the changes of the official build in its own tables and files.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class OfficialBuildFixture : TestBase
    {
        private readonly TestRelease _uhd = TestRelease.Create("2160p.WEB-DL");
        private readonly TestRelease _upgrade = TestRelease.Create("1080p.BluRay", "OFFICIAL");

        [Test]
        public void should_keep_a_file_that_the_official_build_imported()
        {
            using var app = CreateLibrary(out var series);
            var main = app.GetVersions(series).Single(v => v.IsMain);

            UpgradeAsOfficialBuild(app, series, main.OfficialFile);
            app.Scan(series);

            var versions = app.GetVersions(series);
            versions.Should().HaveCount(2);
            versions.Single(v => v.IsMain).IsReplaceable.Should().BeFalse();
            versions.Single(v => !v.IsMain).IsReplaceable.Should().BeTrue();
            LibraryState.ReadVideos(series.Path).Should().BeEquivalentTo(_uhd.Content, _upgrade.Content);
            LibraryState.ShouldBeConsistent(app, series, "after the official build");
        }

        [Test]
        public void should_keep_the_extra_version_when_the_official_build_made_it_the_main_file()
        {
            using var app = CreateLibrary(out var series);
            var main = app.GetVersions(series).Single(v => v.IsMain);
            var extra = app.GetVersions(series).Single(v => !v.IsMain);

            // The official scan removes the row of a missing file and imports the other video of the folder.
            File.Delete(app.PathOf(series, main.RelativePath));
            app.Get<IMediaFileRepository>().Delete(main.OfficialFile.Id);
            AddAsOfficialBuild(app, series, extra.RelativePath, _uhd, Quality.WEBDL2160p);
            app.Scan(series);

            app.GetVersions(series).Should().ContainSingle().Which.IsMain.Should().BeTrue();
            LibraryState.ReadVideos(series.Path).Should().BeEquivalentTo(_uhd.Content);
            LibraryState.ShouldBeConsistent(app, series, "after the official build");
        }

        private MultifileTestApp CreateLibrary(out Series series)
        {
            var app = new MultifileTestApp(TempFolder);

            series = app.AddSeries(app.Configure());
            app.ImportDownload(series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            app.ImportDownload(series, _uhd, ReleaseSourceType.InteractiveSearch);
            app.GetVersions(series).Should().HaveCount(2);

            return app;
        }

        private void UpgradeAsOfficialBuild(MultifileTestApp app, Series series, EpisodeFile oldFile)
        {
            var relativePath = Path.Combine("Season 1", "Quiet Harbour - S01E01 - Bluray-1080p-OFFICIAL.mkv");

            File.Delete(app.PathOf(series, oldFile.RelativePath));
            app.Get<IMediaFileRepository>().Delete(oldFile.Id);
            _upgrade.WriteTo(app.PathOf(series, relativePath));
            AddAsOfficialBuild(app, series, relativePath, _upgrade, Quality.Bluray1080p);
        }

        private static void AddAsOfficialBuild(MultifileTestApp app, Series series, string relativePath, TestRelease release, Quality quality)
        {
            var file = app.Get<IMediaFileRepository>().Insert(new EpisodeFile
            {
                SeriesId = series.Id,
                SeasonNumber = 1,
                RelativePath = relativePath,
                Size = release.Content.Length,
                DateAdded = System.DateTime.UtcNow,
                Quality = new QualityModel(quality),
                Languages = new () { Language.English }
            });
            var episode = app.GetEpisodes(series).First();

            app.Get<IEpisodeRepository>().SetFileId(episode, file.Id);
        }
    }
}
