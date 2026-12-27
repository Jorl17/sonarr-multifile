using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Extras.Metadata;
using NzbDrone.Core.Extras.Metadata.Consumers.Xbmc;
using NzbDrone.Core.Extras.Metadata.Files;
using NzbDrone.Core.Extras.Others;
using NzbDrone.Core.Extras.Subtitles;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class ExtraFilesFixture : TestBase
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
        public void should_import_the_subtitles_of_each_version_under_its_own_name()
        {
            ImportBothWithSubtitles();

            _app.GetVersions(_series).Should().HaveCount(2);

            foreach (var version in _app.GetVersions(_series))
            {
                File.Exists(SubtitleOf(version)).Should().BeTrue();
            }

            LinkedSubtitles().Should().Equal(Path.GetRelativePath(_series.Path, SubtitleOf(Main())));
        }

        [Test]
        public void should_recycle_only_the_subtitles_of_the_replaced_file()
        {
            ImportBothWithSubtitles();
            var main = Main();
            var extra = Extra();
            var oldSubtitle = File.ReadAllText(SubtitleOf(main));
            var otherSubtitle = File.ReadAllText(SubtitleOf(extra));

            ImportWithSubtitle("1080p.BluRay", ReleaseSourceType.Rss);

            File.Exists(SubtitleOf(main)).Should().BeFalse();
            File.ReadAllText(SubtitleOf(extra)).Should().Be(otherSubtitle);
            BinTexts().Should().Contain(oldSubtitle);
            BinTexts().Should().NotContain(otherSubtitle);
            File.Exists(SubtitleOf(Main())).Should().BeTrue();
        }

        [Test]
        public void should_not_overwrite_a_subtitle_of_a_person()
        {
            var release = TestRelease.Create("1080p.BluRay");
            var finalName = "Quiet Harbour (2019) Bluray-1080p-GROUP";
            var own = _app.PathOf(_series, finalName + ".en.srt");
            Directory.CreateDirectory(_series.Path);
            File.WriteAllText(own, "written by a person");

            ImportWithSubtitle(release, ReleaseSourceType.InteractiveSearch);

            File.ReadAllText(own).Should().Be("written by a person");
        }

        [Test]
        public void should_correct_wrong_links_and_never_move_the_subtitle_of_another_version()
        {
            ImportBothWithSubtitles();
            var service = _app.Get<ISubtitleFileService>();
            var rows = service.GetFilesBySeries(_series.Id);
            rows.ForEach(r => r.EpisodeFileId = Main().OfficialFile.Id);
            service.Upsert(rows);
            var extra = Extra();

            RenameTo("Renamed {Series Title} S{season:00}E{episode:00} {Quality Full}");

            Path.GetFileName(Main().RelativePath).Should().StartWith("Renamed");
            File.Exists(SubtitleOf(Main())).Should().BeTrue();
            Extra().RelativePath.Should().Be(extra.RelativePath);
            File.Exists(SubtitleOf(extra)).Should().BeTrue();
            LibraryState.ShouldBeConsistent(_app, _series, "after a rename");
        }

        [Test]
        public void should_not_touch_a_subtitle_that_belongs_to_two_videos()
        {
            // Both videos have the same name with another extension.
            var release = TestRelease.Create("1080p.BluRay");
            release.WriteTo(_app.PathOf(_series, "Copy S01E01.mkv"));
            TestRelease.Create("1080p.WEB-DL").WriteTo(_app.PathOf(_series, "Copy S01E01.mp4"));
            var subtitle = _app.PathOf(_series, "Copy S01E01.en.srt");
            File.WriteAllText(subtitle, "for both");
            _app.Scan(_series);
            _app.GetVersions(_series).Should().HaveCount(2);

            RenameTo("Renamed {Series Title} S{season:00}E{episode:00} {Quality Full}");
            _app.DeleteMainFile(_series);

            File.ReadAllText(subtitle).Should().Be("for both");
        }

        [Test]
        public void should_not_write_metadata_again_when_two_videos_have_the_same_name()
        {
            var paths = CreateExtraFilesOfTwoVideos();
            var before = ReadExtraFiles(paths);

            for (var i = 0; i < 3; i++)
            {
                _app.Scan(_series);
            }

            ReadExtraFiles(paths).Should().BeEquivalentTo(before);
            _app.Get<IMetadataFileService>().GetFilesBySeries(_series.Id).Should().ContainSingle();
            _app.Get<ISubtitleFileService>().GetFilesBySeries(_series.Id).Should().ContainSingle();
            _app.Get<IOtherExtraFileService>().GetFilesBySeries(_series.Id).Should().ContainSingle();
        }

        [TestCase("delete main")]
        [TestCase("delete extra")]
        [TestCase("replace main")]
        public void should_keep_the_extra_files_when_one_of_two_videos_with_the_same_name_is_removed(string action)
        {
            var paths = CreateExtraFilesOfTwoVideos();
            var subtitleAndOther = paths.Skip(1).ToList();
            var before = ReadExtraFiles(subtitleAndOther);
            var removedVideo = _app.PathOf(_series, (action == "delete extra" ? Extra() : Main()).RelativePath);

            switch (action)
            {
                case "delete main":
                    _app.DeleteMainFile(_series);
                    break;
                case "delete extra":
                    _app.Editor.Delete(_series.Id, Extra());
                    break;
                default:
                    _app.Editor.SetKeep(_series.Id, Main().RelativePath, false);
                    _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
                    break;
            }

            _app.Scan(_series);
            _app.Scan(_series);

            File.Exists(removedVideo).Should().BeFalse();
            ReadExtraFiles(subtitleAndOther).Should().BeEquivalentTo(before);
            paths.Should().OnlyContain(path => File.Exists(path));
        }

        [Test]
        public void should_leave_subtitles_in_place_when_the_video_is_missing()
        {
            ImportBothWithSubtitles();
            var main = Main();

            File.Delete(_app.PathOf(_series, main.RelativePath));
            _app.Scan(_series);
            _app.Scan(_series);

            File.Exists(SubtitleOf(main)).Should().BeTrue();
        }

        [Test]
        public void should_recycle_the_subtitles_with_a_file_that_a_person_deletes()
        {
            ImportBothWithSubtitles();
            var main = Main();
            var extra = Extra();

            _app.DeleteMainFile(_series);

            File.Exists(SubtitleOf(main)).Should().BeFalse();
            BinTexts().Should().Contain(t => t.StartsWith("subtitle"));
            File.Exists(SubtitleOf(extra)).Should().BeTrue();
            Main().RelativePath.Should().Be(extra.RelativePath);
        }

        [Test]
        public void should_not_delete_metadata_with_two_rows()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.Rss);
            var service = _app.Get<IMetadataFileService>();
            var paths = new List<string> { "one.nfo", "two.nfo" };

            foreach (var path in paths)
            {
                File.WriteAllText(_app.PathOf(_series, path), path);
                service.Upsert(new MetadataFile { SeriesId = _series.Id, EpisodeFileId = Main().OfficialFile.Id, RelativePath = path, Extension = ".nfo", Consumer = "XbmcMetadata", Type = MetadataType.EpisodeMetadata });
            }

            var episodeFiles = _app.Get<IMediaFileService>().GetFilesBySeries(_series.Id);
            _app.Get<MetadataService>().CreateAfterSeriesScan(_app.GetSeries(_series.Id), episodeFiles);

            paths.Should().OnlyContain(path => File.Exists(_app.PathOf(_series, path)));
        }

        [Test]
        public void should_not_overwrite_an_existing_backup_of_an_extra_file()
        {
            Directory.CreateDirectory(_series.Path);
            var path = _app.PathOf(_series, "series.nfo");
            File.WriteAllText(path, "newer");
            File.WriteAllText(path + "-orig", "older");
            _app.Get<IOtherExtraFileService>().Upsert(new OtherExtraFile { SeriesId = _series.Id, SeasonNumber = 1, EpisodeFileId = EpisodeExtraFiles.NoMainFile, RelativePath = "series.nfo", Extension = ".nfo" });

            _app.Get<IOtherExtraFileRenamer>().RenameOtherExtraFile(_app.GetSeries(_series.Id), path);

            Directory.GetFiles(_series.Path).Select(File.ReadAllText).Should().BeEquivalentTo("newer", "older");
        }

        [Test]
        public void should_add_a_number_when_a_rename_would_use_the_name_of_another_version()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            _app.ImportDownload(_series, TestRelease.Create("2160p.WEB-DL"), ReleaseSourceType.InteractiveSearch);
            var contents = LibraryState.ReadVideos(_series.Path);
            var other = Extra();
            var otherName = Path.GetFileNameWithoutExtension(other.RelativePath);

            RenameTo(otherName);

            Path.GetFileName(Main().RelativePath).Should().Be(otherName + " [2].mkv");
            Extra().RelativePath.Should().Be(other.RelativePath);
            Main().IsReplaceable.Should().BeTrue();
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, _series, "after a rename to a name in use");
        }

        [Test]
        public void should_show_the_same_name_in_the_preview_as_after_the_rename()
        {
            ImportBothWithSubtitles();
            SetNamingFormat(Path.GetFileNameWithoutExtension(Extra().RelativePath));

            var preview = _app.Get<IRenameEpisodeFileService>().GetRenamePreviews(_series.Id).Single();
            Rename();

            Main().RelativePath.Should().Be(preview.NewPath);
        }

        private void RenameTo(string format)
        {
            SetNamingFormat(format);
            Rename();
        }

        private void SetNamingFormat(string format)
        {
            var naming = _app.Get<INamingConfigService>().GetConfig();
            naming.StandardEpisodeFormat = format;
            _app.Get<INamingConfigService>().Save(naming);
        }

        private void Rename()
        {
            _app.Get<IExecute<RenameSeriesCommand>>().Execute(new RenameSeriesCommand { SeriesIds = new List<int> { _series.Id } });
        }

        private void ImportBothWithSubtitles()
        {
            ImportWithSubtitle("1080p.WEB-DL", ReleaseSourceType.Rss);
            ImportWithSubtitle("2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);
        }

        private void ImportWithSubtitle(string quality, ReleaseSourceType source)
        {
            ImportWithSubtitle(TestRelease.Create(quality), source);
        }

        private void ImportWithSubtitle(TestRelease release, ReleaseSourceType source)
        {
            var path = release.CreateIn(_app.DownloadFolder);

            File.WriteAllText(Path.ChangeExtension(path, ".en.srt"), "subtitle of " + release.Content);
            _app.ImportExistingDownload(_series, release, path, _app.Grab(_series, release, source)).Single().Errors.Should().BeEmpty();
        }

        /// <summary>Return the paths of metadata, a subtitle and another file that belong to two videos.</summary>
        private List<string> CreateExtraFilesOfTwoVideos()
        {
            const string name = "Copy S01E01";

            _app.Get<IMetadataFactory>().Create(new MetadataDefinition
            {
                Name = "Kodi",
                Enable = true,
                Implementation = nameof(XbmcMetadata),
                ConfigContract = nameof(XbmcMetadataSettings),
                Settings = new XbmcMetadataSettings { SeriesMetadata = false, SeriesImages = false, SeasonImages = false, EpisodeImages = false, EpisodeMetadata = true }
            });

            TestRelease.Create("1080p.WEB-DL").WriteTo(_app.PathOf(_series, name + ".mkv"));
            TestRelease.Create("720p.WEB-DL").WriteTo(_app.PathOf(_series, name + ".avi"));
            File.WriteAllText(_app.PathOf(_series, name + ".en.srt"), "subtitle");
            File.WriteAllText(_app.PathOf(_series, name + ".pdf"), "other");
            _app.Scan(_series);
            _app.GetVersions(_series).Should().HaveCount(2);

            var paths = new[] { ".nfo", ".en.srt", ".pdf" }.Select(end => _app.PathOf(_series, name + end)).ToList();
            paths.Should().OnlyContain(path => File.Exists(path));

            return paths;
        }

        private static List<string> ReadExtraFiles(List<string> paths)
        {
            return paths.Select(path => $"{path} {File.GetLastWriteTimeUtc(path):O} {File.ReadAllText(path)}").ToList();
        }

        private EpisodeVersion Main() => _app.GetVersions(_series).Single(v => v.IsMain);

        private EpisodeVersion Extra() => _app.GetVersions(_series).Single(v => !v.IsMain);

        private string SubtitleOf(EpisodeVersion version)
        {
            return _app.PathOf(_series, RelativePaths.WithoutExtension(version.RelativePath) + ".en.srt");
        }

        private List<string> LinkedSubtitles()
        {
            var episodeFileId = Main().OfficialFile.Id;

            return _app.Get<ISubtitleFileService>().GetFilesBySeries(_series.Id).Where(f => f.EpisodeFileId == episodeFileId).Select(f => f.RelativePath).ToList();
        }

        private List<string> BinTexts()
        {
            return Directory.GetFiles(_app.RecycleBin, "*", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
        }
    }
}
