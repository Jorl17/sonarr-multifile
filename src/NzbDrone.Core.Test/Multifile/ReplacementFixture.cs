using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    public class ReplacementFixture : TestBase
    {
        private MultifileTestApp _app;
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            _app = new MultifileTestApp(TempFolder);
            _series = _app.AddSeries(_app.Configure());
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_import_the_first_file_as_a_replaceable_main_file()
        {
            var release = TestRelease.Create("1080p.BluRay");

            var results = _app.ImportDownload(_series, release, ReleaseSourceType.Rss);

            results.Single().Errors.Should().BeEmpty();
            var version = _app.GetVersions(_series).Single();
            version.IsMain.Should().BeTrue();
            version.IsReplaceable.Should().BeTrue();
            File.ReadAllText(_app.PathOf(_series, version.RelativePath)).Should().Be(release.Content);
            _app.GetEpisodes(_series).First().EpisodeFileId.Should().Be(version.OfficialFile.Id);
        }

        [Test]
        public void should_add_a_picked_uhd_release_next_to_the_hd_file()
        {
            var hd = TestRelease.Create("1080p.BluRay");
            var uhd = TestRelease.Create("2160p.BluRay");

            _app.ImportDownload(_series, hd, ReleaseSourceType.Rss);
            var results = _app.ImportDownload(_series, uhd, ReleaseSourceType.InteractiveSearch);

            results.Single().Errors.Should().BeEmpty();
            var versions = _app.GetVersions(_series);
            versions.Should().HaveCount(2);
            versions.Should().OnlyContain(v => v.IsReplaceable);
            versions.Single(v => v.IsMain).RelativePath.Should().Contain("1080p");
            versions.Select(v => File.ReadAllText(_app.PathOf(_series, v.RelativePath))).Should().BeEquivalentTo(hd.Content, uhd.Content);
        }

        [Test]
        public void should_replace_only_the_file_in_the_same_copy()
        {
            var hd = TestRelease.Create("1080p.WEB-DL");
            var uhd = TestRelease.Create("2160p.BluRay");
            var betterHd = TestRelease.Create("1080p.BluRay");

            _app.ImportDownload(_series, hd, ReleaseSourceType.Rss);
            _app.ImportDownload(_series, uhd, ReleaseSourceType.InteractiveSearch);
            var results = _app.ImportDownload(_series, betterHd, ReleaseSourceType.Rss);

            results.Single().Errors.Should().BeEmpty();
            _app.GetVersions(_series).Select(v => File.ReadAllText(_app.PathOf(_series, v.RelativePath))).Should().BeEquivalentTo(betterHd.Content, uhd.Content);
            Directory.GetFiles(_app.RecycleBin, "*.mkv", SearchOption.AllDirectories).Select(File.ReadAllText).Should().BeEquivalentTo(hd.Content);
        }

        [Test]
        public void should_refuse_an_automatic_uhd_download_when_there_is_an_hd_file()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);

            var results = _app.ImportDownload(_series, TestRelease.Create("2160p.BluRay"), ReleaseSourceType.Rss);

            results.Single().Result.Should().Be(ImportResultType.Rejected);
            _app.GetVideosOnDisk(_series).Should().HaveCount(1);
        }

        [Test]
        public void should_refuse_a_picked_release_of_lower_quality()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);

            var results = _app.ImportDownload(_series, TestRelease.Create("720p.WEB-DL"), ReleaseSourceType.InteractiveSearch);

            results.Single().Errors.Single().Should().StartWith("Not an upgrade");
            _app.GetVideosOnDisk(_series).Should().HaveCount(1);
        }

        [Test]
        public void should_refuse_a_replacement_without_a_recycle_bin()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            Directory.Delete(_app.RecycleBin, true);

            var results = _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);

            results.Single().Errors.Single().Should().Contain("no recycle bin");
            _app.GetVideosOnDisk(_series).Should().HaveCount(1);
            Directory.Exists(_app.RecycleBin).Should().BeFalse();
        }

        [Test]
        public void should_add_a_lower_file_from_a_manual_import_as_kept()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);
            var lower = TestRelease.Create("720p.WEB-DL");

            _app.ManualImport(_series, ImportMode.Copy, lower.CreateIn(_app.DownloadFolder));

            var versions = _app.GetVersions(_series);
            versions.Should().HaveCount(2);
            versions.Single(v => !v.IsMain).IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_not_replace_a_file_of_the_same_manual_import()
        {
            var first = TestRelease.Create("1080p.WEB-DL", "ONE");
            var second = TestRelease.Create("1080p.WEB-DL", "TWO");

            _app.ManualImport(_series, ImportMode.Copy, first.CreateIn(_app.DownloadFolder), second.CreateIn(_app.DownloadFolder));

            _app.GetVersions(_series).Should().HaveCount(2);
            _app.GetVersions(_series).Count(v => v.IsReplaceable).Should().Be(1);
        }

        [Test]
        public void should_still_keep_a_file_that_a_person_moves_to_another_series()
        {
            var kept = TestRelease.Create("1080p.WEB-DL", name: "Winter.Lights.S01E01");
            var other = AddKeptFile(kept, out var path);

            _app.ManualImport(_series, ImportMode.Auto, path);
            var results = _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);

            results.Single().Result.Should().Be(ImportResultType.Rejected);
            LibraryState.ReadVideos(_series.Path).Should().Equal(kept.Content);
            LibraryState.ReadVideos(other.Path).Should().BeEmpty();
            _app.GetVersions(_series).Single().IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_not_take_a_file_out_of_the_library_when_the_download_folder_is_a_link()
        {
            var kept = TestRelease.Create("1080p.WEB-DL", name: "Winter.Lights.S01E01");
            var other = AddKeptFile(kept, out var path);
            var link = Path.Combine(_app.DownloadFolder, kept.Title);
            Directory.CreateSymbolicLink(link, Path.GetDirectoryName(path));

            var results = _app.ImportExistingDownload(_series, kept, Path.Combine(link, Path.GetFileName(path)), _app.Grab(_series, kept, ReleaseSourceType.InteractiveSearch));

            results.Single().Errors.Should().BeEmpty();
            LibraryState.ReadVideos(other.Path).Should().Equal(kept.Content);
            _app.GetVersions(other).Single().IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_keep_another_file_with_the_same_size_and_another_picture()
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            _app.ImportDownload(_series, old, ReleaseSourceType.Rss);
            var path = _app.PathOf(_series, _app.GetVersions(_series).Single().RelativePath);
            File.WriteAllText(path, old.Content.Replace("1920x1080", "3840x2160"));

            _app.ManualImport(_series, ImportMode.Auto, path);

            var version = _app.GetVersions(_series).Single();
            version.IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_add_a_number_to_a_name_that_is_in_use()
        {
            var kept = TestRelease.Create("1080p.WEB-DL");
            var picked = TestRelease.Create("1080p.WEB-DL");
            _app.ManualImport(_series, ImportMode.Copy, kept.CreateIn(_app.DownloadFolder));
            _app.Get<NzbDrone.Core.Multifile.Storage.IMultifileFileRepository>().DeleteForOwners(new () { _series.Id });

            _app.ImportDownload(_series, picked, ReleaseSourceType.InteractiveSearch);

            _app.GetVideosOnDisk(_series).Should().HaveCount(2);
            _app.GetVideosOnDisk(_series).Should().Contain(name => name.EndsWith(" [2].mkv"));
            _app.GetVideosOnDisk(_series).Select(v => File.ReadAllText(_app.PathOf(_series, v))).Should().BeEquivalentTo(kept.Content, picked.Content);
        }

        [Test]
        public void should_refuse_an_automatic_download_that_finishes_after_a_person_added_a_file()
        {
            var own = TestRelease.Create("1080p.WEB-DL", "OWN");
            var better = TestRelease.Create("1080p.BluRay");
            var downloadId = _app.Grab(_series, better, ReleaseSourceType.Rss);
            _app.ManualImport(_series, ImportMode.Copy, own.CreateIn(_app.DownloadFolder));
            _app.Editor.SetKeep(_series.Id, _app.GetVersions(_series).Single().RelativePath, true);

            var results = _app.ImportExistingDownload(_series, better, better.CreateIn(_app.DownloadFolder), downloadId);

            results.Single().Result.Should().Be(ImportResultType.Rejected);
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(own.Content);
            LibraryState.ReadVideos(_app.DownloadFolder).Should().Contain(better.Content);
        }

        [Test]
        public void should_remember_after_a_restart_that_a_person_picked_the_release()
        {
            var uhd = TestRelease.Create("2160p.BluRay");
            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);
            var downloadId = _app.Grab(_series, uhd, ReleaseSourceType.InteractiveSearch);

            _app.Dispose();
            _app = new MultifileTestApp(TempFolder);
            var results = _app.ImportExistingDownload(_series, uhd, uhd.CreateIn(_app.DownloadFolder), downloadId);

            results.Single().Errors.Should().BeEmpty();
            _app.GetVersions(_series).Should().HaveCount(2).And.OnlyContain(v => v.IsReplaceable);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_take_a_proper_automatically_only_when_upgrades_are_on(bool upgradesOn)
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            var profile = _app.Get<IQualityProfileService>().Get(_series.QualityProfileId);
            profile.UpgradeAllowed = upgradesOn;
            _app.Get<IQualityProfileService>().Update(profile);

            var rejections = _app.GetRejections(TestRelease.Create("PROPER.1080p.WEB-DL"));

            rejections.Any().Should().Be(!upgradesOn, string.Join(", ", rejections));
        }

        private Series AddKeptFile(TestRelease release, out string path)
        {
            var series = _app.AddSeries(_app.Get<IQualityProfileRepository>().All().First(), "Winter Lights");
            _app.ImportDownload(series, release, ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
            var version = _app.GetVersions(series).Single();
            _app.Editor.SetKeep(series.Id, version.RelativePath, true);
            path = _app.PathOf(series, version.RelativePath);

            return series;
        }
    }
}
