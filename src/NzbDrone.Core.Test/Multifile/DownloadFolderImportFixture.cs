using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.MediaFiles.EpisodeImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Downloads with short videos, which count as samples when we decide about the download folder.</summary>
    [TestFixture]
    [NonParallelizable]
    public class DownloadFolderImportFixture : TestBase
    {
        private TestRelease _first;
        private TestRelease _second;
        private FaultInjector _faults;
        private MultifileTestApp _app;
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            _first = TestRelease.Create("1080p.WEB-DL", TestVideoReader.ShortGroup);
            _second = TestRelease.Create("1080p.WEB-DL", TestVideoReader.ShortGroup, "Quiet.Harbour.S01E02");
            _faults = new FaultInjector();
            _app = new MultifileTestApp(TempFolder, _faults);
            _series = _app.AddSeries(_app.Configure());
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_delete_the_folder_only_when_every_video_was_imported(bool isDiskFull)
        {
            var pack = TestRelease.Create("1080p.WEB-DL", TestVideoReader.ShortGroup, "Quiet.Harbour.S01");
            var folder = Path.Combine(_app.DownloadFolder, pack.Title);
            var path = _first.WriteTo(Path.Combine(folder, _first.Title + ".mkv"));
            _second.WriteTo(Path.Combine(folder, _second.Title + ".mkv"));
            var downloadId = _app.Grab(_series, pack, ReleaseSourceType.InteractiveSearch);

            if (isDiskFull)
            {
                _faults.FillDisk(nameof(IVersionFiles.LinkOrCopy), 2, 1000);
                _faults.IsActive = true;
            }

            _app.ImportExistingDownload(_series, pack, path, downloadId);

            LibraryState.ReadVideos(_series.Path).Should().Contain(_first.Content);
            LibraryState.ReadVideos(isDiskFull ? _app.DownloadFolder : _series.Path).Should().Contain(_second.Content);
            Directory.Exists(folder).Should().Be(isDiskFull);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_delete_the_folder_only_when_the_manual_import_succeeded(bool isDiskFull)
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var download = Track(path);

            if (isDiskFull)
            {
                _faults.FillDisk(nameof(IVersionFiles.LinkOrCopy), 1, 1000);
                _faults.IsActive = true;
            }

            ImportByHand(path, download);

            LibraryState.ReadVideos(isDiskFull ? _app.DownloadFolder : _series.Path).Should().Equal(_first.Content);
            Directory.Exists(Path.GetDirectoryName(path)).Should().Be(isDiskFull);
        }

        [Test]
        public void should_not_delete_a_video_that_the_person_did_not_select()
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var otherPath = _second.WriteTo(Path.Combine(Path.GetDirectoryName(path), _second.Title + ".mkv"));

            ImportByHand(path, Track(path));

            LibraryState.ReadVideos(_series.Path).Should().Equal(_first.Content);
            File.Exists(otherPath).Should().BeTrue();
        }

        [Test]
        public void should_not_delete_a_video_that_the_import_left_out()
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var otherPath = _second.WriteTo(Path.Combine(Path.GetDirectoryName(path), "Extras", _second.Title + ".mkv"));

            _app.ImportExistingDownload(_series, _first, path, _app.Grab(_series, _first, ReleaseSourceType.InteractiveSearch));

            LibraryState.ReadVideos(_series.Path).Should().Equal(_first.Content);
            File.Exists(otherPath).Should().BeTrue();
        }

        [TestCase("Sample", true, false)]
        [TestCase("Samples", true, false)]
        [TestCase("sample", true, true)]
        [TestCase("SAMPLES", true, true)]
        [TestCase("Sample", false, false)]
        [TestCase("Samples", false, false)]
        [TestCase("Sample", false, true)]
        [TestCase("Samples", false, true)]
        public void should_delete_the_folder_only_when_the_video_in_the_sample_folder_is_short(string subfolder, bool isShort, bool byHand)
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var folder = Path.GetDirectoryName(path);
            var other = TestRelease.Create("1080p.WEB-DL", isShort ? TestVideoReader.ShortGroup : "GROUP");
            other.WriteTo(Path.Combine(folder, subfolder, other.Title + ".mkv"));

            if (byHand)
            {
                ImportByHand(path, Track(path));
            }
            else
            {
                _app.ImportExistingDownload(_series, _first, path, _app.Grab(_series, _first, ReleaseSourceType.InteractiveSearch));
            }

            LibraryState.ReadVideos(_series.Path).Should().Contain(_first.Content);
            Directory.Exists(folder).Should().Be(!isShort);
        }

        [Test]
        public void should_not_count_the_name_of_the_download_folder()
        {
            var folder = Path.Combine(_app.DownloadFolder, "Sample");
            var path = _first.WriteTo(Path.Combine(folder, _first.Title + ".mkv"));
            var otherPath = _second.WriteTo(Path.Combine(folder, _second.Title + ".mkv"));

            ImportByHand(path, Track(path));

            LibraryState.ReadVideos(_series.Path).Should().Equal(_first.Content);
            File.Exists(otherPath).Should().BeTrue();
        }

        [Test]
        public void should_delete_the_folder_when_a_sample_was_refused()
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var folder = Path.GetDirectoryName(path);
            var sample = TestRelease.Create("1080p.WEB-DL", TestVideoReader.SampleGroup);
            sample.WriteTo(Path.Combine(folder, sample.Title + ".mkv"));

            _app.ImportExistingDownload(_series, _first, path, _app.Grab(_series, _first, ReleaseSourceType.InteractiveSearch));

            LibraryState.ReadVideos(_series.Path).Should().Equal(_first.Content);
            Directory.Exists(folder).Should().BeFalse();
        }

        [Test]
        public void should_not_delete_a_video_when_the_person_also_selects_one_outside_of_the_folder()
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var otherPath = _second.WriteTo(Path.Combine(Path.GetDirectoryName(path), _second.Title + ".mkv"));
            var outside = TestRelease.Create("1080p.WEB-DL", TestVideoReader.ShortGroup, "Quiet.Harbour.S01E03");

            ImportByHand(new[] { path, outside.CreateIn(_app.DownloadFolder) }, Track(path));

            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(new[] { _first.Content, outside.Content });
            File.Exists(otherPath).Should().BeTrue();
        }

        [Test]
        public void should_not_delete_a_video_when_the_person_copies_another_one_twice()
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var folder = Path.GetDirectoryName(path);
            var otherPath = _second.WriteTo(Path.Combine(folder, _second.Title + ".mkv"));

            ImportByHand(new[] { path, Path.Combine(folder, ".", Path.GetFileName(path)) }, Track(path), ImportMode.Copy);

            LibraryState.ReadVideos(_series.Path).Should().Contain(_first.Content);
            File.Exists(otherPath).Should().BeTrue();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_delete_a_video_that_arrives_during_the_import(bool hasNameOfImportedFile)
        {
            var path = _first.CreateIn(_app.DownloadFolder);
            var folder = Path.GetDirectoryName(path);
            var otherPath = _second.WriteTo(Path.Combine(folder, _second.Title + ".mkv"));
            var download = Track(path);
            var newVideo = TestRelease.Create("1080p.WEB-DL", TestVideoReader.ShortGroup, "Quiet.Harbour.S01E03");
            var newPath = hasNameOfImportedFile ? path : Path.Combine(folder, newVideo.Title + ".mkv");

            _faults.RunBeforeCall(nameof(IVersionFiles.LinkOrCopy), 2, () =>
            {
                File.Exists(path).Should().BeFalse();
                newVideo.WriteTo(newPath);
            });
            _faults.IsActive = true;
            ImportByHand(new[] { path, otherPath }, download);

            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(new[] { _first.Content, _second.Content });
            File.ReadAllText(newPath).Should().Be(newVideo.Content);
        }

        private void ImportByHand(string path, TrackedDownload download)
        {
            ImportByHand(new[] { path }, download);
        }

        private void ImportByHand(string[] paths, TrackedDownload download, ImportMode mode = ImportMode.Auto)
        {
            _app.Get<IExecute<ManualImportCommand>>().Execute(new ManualImportCommand
            {
                ImportMode = mode,
                Files = paths.Select(path => new ManualImportFile
                {
                    Path = path,
                    SeriesId = _series.Id,
                    EpisodeIds = _app.FindEpisodes(_series, Path.GetFileNameWithoutExtension(path)).Select(e => e.Id).ToList(),
                    Quality = QualityParser.ParseQuality(Path.GetFileNameWithoutExtension(path)),
                    Languages = new List<Language> { Language.English },
                    DownloadId = download.DownloadItem.DownloadId
                }).ToList()
            });
        }

        private TrackedDownload Track(string path)
        {
            var item = new DownloadClientItem
            {
                DownloadId = _app.Grab(_series, _first, ReleaseSourceType.InteractiveSearch),
                Title = _first.Title,
                OutputPath = new OsPath(Path.GetDirectoryName(path)),
                CanMoveFiles = true,
                Status = DownloadItemStatus.Completed,
                DownloadClientInfo = new DownloadClientItemClientInfo { Name = "Test", Type = "Test" }
            };

            var download = _app.Get<ITrackedDownloadService>().TrackDownload(new DownloadClientDefinition { Id = 1 }, item);

            download.ImportItem = item;

            return download;
        }
    }
}
