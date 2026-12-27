using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Multifile;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>A person deletes files or series while the library changes.</summary>
    [TestFixture]
    [NonParallelizable]
    public class DeletionFixture : TestBase
    {
        private FaultInjector _faults;
        private MultifileTestApp _app;
        private QualityProfile _profile;
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            _faults = new FaultInjector();
            _app = new MultifileTestApp(TempFolder, _faults);
            _profile = _app.Configure();
            _series = _app.AddSeries(_profile);
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_not_delete_a_new_file_with_the_name_of_the_old_one()
        {
            _app.SetNaming(MultifileTestApp.NamingFormats[1]);
            var oldFile = Import(_series, "1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay");
            _app.ImportDownload(_series, better, ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
            _app.GetVersions(_series).Single().RelativePath.Should().Be(oldFile.RelativePath);

            Assert.Throws<MultifileConflictException>(() => Delete(_series, oldFile));

            LibraryState.ReadVideos(_series.Path).Should().Equal(better.Content);
            LibraryState.ShouldBeConsistent(_app, _series, "after a refused delete");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_delete_a_file_when_its_row_has_another_path_or_size(bool hasOtherPath)
        {
            var episodeFile = Import(_series, "1080p.WEB-DL");
            var row = _app.Get<IMediaFileRepository>().Get(episodeFile.Id);
            row.RelativePath = hasOtherPath ? "Renamed.mkv" : row.RelativePath;
            row.Size += hasOtherPath ? 0 : 1;
            _app.Get<IMediaFileRepository>().Update(row);

            Assert.Throws<MultifileConflictException>(() => Delete(_series, episodeFile));

            File.Exists(_app.PathOf(_series, episodeFile.RelativePath)).Should().BeTrue();
        }

        [Test]
        public void should_keep_a_folder_that_another_series_uses_through_a_second_path()
        {
            var episodeFile = Import(_series, "1080p.WEB-DL");
            using var otherPath = new OtherPath(_app.LibraryFolder, Path.Combine(TempFolder, "other-library"));
            var other = _app.AddSeries(_profile, "Winter Lights");
            other.Path = Path.Combine(otherPath.Path, Path.GetFileName(_series.Path));
            _app.Get<ISeriesService>().UpdatePath(other);

            DeleteSeries(_series);

            File.Exists(_app.PathOf(_series, episodeFile.RelativePath)).Should().BeTrue();
            ExceptionVerification.IgnoreErrors();
        }

        [Test]
        public void should_not_delete_a_file_that_another_program_changed()
        {
            var episodeFile = Import(_series, "1080p.WEB-DL");
            File.WriteAllText(_app.PathOf(_series, episodeFile.RelativePath), "made smaller by another program");

            Assert.Throws<MultifileConflictException>(() => Delete(_series, episodeFile));

            LibraryState.ReadVideos(_series.Path).Should().Equal("made smaller by another program");
        }

        [Test]
        public void should_not_delete_a_file_in_the_folder_of_another_series()
        {
            var episodeFile = Import(_series, "1080p.WEB-DL");
            var other = _app.AddSeries(_profile, "Winter Lights");
            var path = _app.PathOf(other, episodeFile.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.Copy(_app.PathOf(_series, episodeFile.RelativePath), path);

            Assert.Throws<MultifileConflictException>(() => Delete(other, episodeFile));

            File.Exists(path).Should().BeTrue();
            _app.GetVersions(_series).Should().ContainSingle();
        }

        [Test]
        public void should_not_move_the_folder_of_a_series_that_was_added_again()
        {
            Import(_series, "1080p.WEB-DL");
            var second = _app.AddSeries(_profile, "Winter Lights");
            var kept = TestRelease.Create("1080p.WEB-DL", name: "Winter.Lights.S01E01");
            _app.ImportDownload(second, kept, ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();

            _faults.RunBeforeCall(nameof(IExclusiveRename.TryRename), 1, () => _app.AddSeries(_profile, "Winter Lights"));
            _faults.IsActive = true;
            DeleteSeries(_series, second);

            _app.GetOwners().Should().ContainSingle("the series is added during the move of the first folder").Which.Path.Should().Be(second.Path);
            Directory.Exists(_series.Path).Should().BeFalse();
            LibraryState.ReadVideos(second.Path).Should().Equal(kept.Content);
        }

        [Test]
        public void should_leave_the_folder_of_a_deleted_series_when_the_recycle_bin_is_away()
        {
            Import(_series, "1080p.WEB-DL");
            Directory.Move(_app.RecycleBin, _app.RecycleBin + "-disk");
            Directory.CreateDirectory(_app.RecycleBin);

            DeleteSeries(_series);

            LibraryState.ReadVideos(_series.Path).Should().ContainSingle();
            LibraryState.ReadVideos(_app.RecycleBin).Should().BeEmpty();
        }

        [Test]
        public void should_not_delete_an_old_folder_below_the_mount_of_a_deleted_series([Values] bool hasRecycleBin, [Values] bool hasKnownName)
        {
            var known = Import(_series, "1080p.WEB-DL");
            var (other, oldFile) = UnmountAboveOldFolder(hasRecycleBin, hasKnownName ? known.RelativePath : null);

            DeleteSeries(_series);

            LibraryState.ReadVideos(_app.LibraryFolder).Should().Equal(oldFile.Content);
            LibraryState.ReadVideos(_app.RecycleBin).Should().BeEmpty();
            ExceptionVerification.ExpectedErrors(1);

            Directory.Delete(_app.LibraryFolder, true);
            Directory.Move(_app.LibraryFolder + "-disk", _app.LibraryFolder);
            LibraryState.ReadVideos(_series.Path).Should().ContainSingle();
            DeleteSeries(other);
            Directory.Exists(other.Path).Should().BeFalse();
        }

        [Test]
        public void should_not_delete_an_old_folder_below_the_mount_when_every_file_of_a_season_is_deleted([Values] bool hasRecycleBin)
        {
            _app.Get<IConfigService>().DeleteEmptyFolders = true;
            Import(_series, "1080p.WEB-DL");
            var second = TestRelease.Create("1080p.WEB-DL", name: "Quiet.Harbour.S01E02");
            _app.ImportDownload(_series, second, ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
            var (_, oldFile) = UnmountAboveOldFolder(hasRecycleBin);
            var files = _app.Get<IMediaFileService>().GetFilesBySeries(_series.Id);
            files.Should().HaveCount(2);

            files.ForEach(file => Delete(_series, file));

            LibraryState.ReadVideos(_app.LibraryFolder).Should().Equal(oldFile.Content);
            LibraryState.ReadVideos(_app.RecycleBin).Should().BeEmpty();
            LibraryState.ReadVideos(_app.LibraryFolder + "-disk").Should().HaveCount(3);
        }

        /// <summary>
        /// Import a file for another series. Then replace the library with
        /// a folder that contains only an old file of the series, as when the disk is not mounted.
        /// </summary>
        private (Series Other, TestRelease OldFile) UnmountAboveOldFolder(bool hasRecycleBin, string relativePath = null)
        {
            var other = _app.AddSeries(_profile, "Winter Lights");
            var otherFile = TestRelease.Create("1080p.WEB-DL", name: "Winter.Lights.S01E01");
            _app.ImportDownload(other, otherFile, ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();

            if (!hasRecycleBin)
            {
                _app.Get<IConfigService>().RecycleBin = string.Empty;
            }

            Directory.Move(_app.LibraryFolder, _app.LibraryFolder + "-disk");
            var oldFile = TestRelease.Create("720p.HDTV", "OLD");
            oldFile.WriteTo(Path.Combine(_series.Path, relativePath ?? Path.Combine("Season 01", oldFile.Title + ".mkv")));

            return (other, oldFile);
        }

        private EpisodeFile Import(Series series, string quality)
        {
            _app.ImportDownload(series, TestRelease.Create(quality), ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();

            return _app.GetVersions(series).Single().OfficialFile;
        }

        private void Delete(Series series, EpisodeFile episodeFile)
        {
            _app.Get<IDeleteMediaFiles>().DeleteEpisodeFile(_app.GetSeries(series.Id), episodeFile);
        }

        private void DeleteSeries(params Series[] series)
        {
            _app.Get<ISeriesService>().DeleteSeries(series.Select(s => s.Id).ToList(), true, false);
            _app.WaitUntilIdle();
        }
    }
}
