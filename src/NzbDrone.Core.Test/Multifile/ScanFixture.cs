using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class ScanFixture : TestBase
    {
        private const int UhdCopy = 1;
        private const int HdCopy = 2;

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
        public void should_not_change_known_files()
        {
            ImportBoth();
            var before = _app.GetVersions(_series).Select(v => (v.RelativePath, v.IsMain, v.IsReplaceable, v.CopyId)).ToList();

            _app.Scan(_series);
            _app.Scan(_series);

            _app.GetVersions(_series).Select(v => (v.RelativePath, v.IsMain, v.IsReplaceable, v.CopyId)).Should().BeEquivalentTo(before);
            LibraryState.ShouldBeConsistent(_app, _series, "after two scans");
        }

        [Test]
        public void should_make_the_extra_version_the_main_file_when_the_main_file_is_missing()
        {
            var (hdPath, uhdPath) = ImportBoth();

            File.Move(hdPath, Path.Combine(TempFolder, "away.mkv"));
            _app.Scan(_series);

            var version = _app.GetVersions(_series).Single();
            _app.PathOf(_series, version.RelativePath).Should().Be(uhdPath);
            version.IsMain.Should().BeTrue();
            version.IsReplaceable.Should().BeTrue();
            LibraryState.ShouldBeConsistent(_app, _series, "after the main file disappeared");
        }

        [Test]
        public void should_refuse_automatic_grabs_until_a_missing_file_is_back()
        {
            var release = TestRelease.Create("1080p.WEB-DL");
            _app.ImportDownload(_series, release, ReleaseSourceType.Rss);
            var path = _app.PathOf(_series, _app.GetVersions(_series).Single().RelativePath);
            var away = Path.Combine(TempFolder, "away.mkv");

            File.Move(path, away);
            _app.Scan(_series);
            _app.GetRejections(TestRelease.Create("1080p.BluRay")).Should().Contain(r => r.Contains("disappeared"));
            _app.GetRejections(TestRelease.Create("1080p.BluRay"), true).Should().BeEmpty();

            File.Move(away, path);
            _app.Scan(_series);
            _app.GetRejections(TestRelease.Create("1080p.BluRay")).Should().Contain(r => !r.Contains("disappeared"), "the returned file is kept");
            _app.Get<IMultifileStateRepository>().GetVanishedFiles(_series.Id).Should().BeEmpty();
            _app.GetVersions(_series).Single().IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_not_change_known_files_with_the_name_of_an_extra()
        {
            _app.ManualImport(_series, ImportMode.Move, TestRelease.Create("1080p.WEB-DL", "Other").CreateIn(_app.DownloadFolder));
            _app.ManualImport(_series, ImportMode.Move, TestRelease.Create("2160p.WEB-DL", "SCENE").CreateIn(_app.DownloadFolder));
            var before = _app.GetVersions(_series).Select(v => (v.RelativePath, v.IsMain, v.IsReplaceable, v.CopyId)).ToList();

            _app.Scan(_series);

            _app.GetVersions(_series).Select(v => (v.RelativePath, v.IsMain, v.IsReplaceable, v.CopyId)).Should().BeEquivalentTo(before).And.HaveCount(2);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_a_file_with_the_name_of_an_extra_when_it_returns(bool isSameSize)
        {
            _app.ManualImport(_series, ImportMode.Move, TestRelease.Create("1080p.WEB-DL", "OTHER").CreateIn(_app.DownloadFolder));
            var path = _app.PathOf(_series, _app.GetVersions(_series).Single().RelativePath);
            var content = File.ReadAllText(path) + (isSameSize ? string.Empty : "+");
            File.Delete(path);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().BeEmpty();

            File.WriteAllText(path, content);
            _app.Scan(_series);
            _app.Scan(_series);

            _app.GetVersions(_series).Single().IsReplaceable.Should().BeFalse();
            LibraryState.ShouldBeConsistent(_app, _series, "after the file returned");
        }

        [Test]
        public void should_give_returned_files_their_episodes_again()
        {
            var naming = _app.Get<INamingConfigService>().GetConfig();
            naming.RenameEpisodes = false;
            _app.Get<INamingConfigService>().Save(naming);

            var chosenPath = TestRelease.Create("1080p.WEB-DL", "OTHER").WriteTo(Path.Combine(_app.DownloadFolder, "Last evening-OTHER.mkv"));
            _app.ManualImport(_series, ImportMode.Move, TestRelease.Create("1080p.WEB-DL", "OTHER").CreateIn(_app.DownloadFolder));
            _app.ManualImport(_series, ImportMode.Move, TestRelease.Create("1080p.WEB-DL", "OTHER", "Quiet.Harbour.S01E02E03").CreateIn(_app.DownloadFolder));
            _app.ManualImport(_series, ImportMode.Move, _ => new List<Episode> { _app.GetEpisodes(_series)[3] }, chosenPath);
            var before = ReadEpisodes();
            before.Should().HaveCount(3);

            var away = Path.Combine(TempFolder, "away");
            Directory.Move(_series.Path, away);
            Directory.CreateDirectory(_series.Path);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().BeEmpty();

            // One of the episodes of a file with two episodes is not there when the files return.
            _app.Refresh(_series, new[] { 1, 2, 4 });
            Directory.Delete(_series.Path);
            Directory.Move(away, _series.Path);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().HaveCount(3).And.OnlyContain(v => !v.IsReplaceable);

            _app.Refresh(_series, new[] { 1, 2, 3, 4 });
            _app.Scan(_series);

            ReadEpisodes().Should().BeEquivalentTo(before);
            _app.GetVersions(_series).Should().OnlyContain(v => v.IsMain && !v.IsReplaceable && v.HasEveryEpisode);
        }

        [Test]
        public void should_change_no_entry_when_a_folder_cannot_be_read()
        {
            var (hdPath, _) = ImportBoth();
            var before = _app.GetVersions(_series).Select(v => v.RelativePath).ToList();
            var folder = Directory.CreateDirectory(_app.PathOf(_series, "Closed")).FullName;
            File.Delete(hdPath);

            using (new LockedFolder(folder))
            {
                _app.Scan(_series);
            }

            _app.GetVersions(_series).Select(v => v.RelativePath).Should().BeEquivalentTo(before);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_find_a_file_in_a_folder_that_is_created_while_the_scan_waits()
        {
            // The scan stops when the library folder is empty.
            var otherSeries = _app.AddSeries(_app.Get<IQualityProfileRepository>().All().First(), "Second Lake");
            TestRelease.Create("1080p.HDTV", "GROUP", "Second.Lake.S01E01").WriteTo(_app.PathOf(otherSeries, "Second Lake - S01E01.mkv"));
            var series = _app.GetSeries(_series.Id);

            if (Directory.Exists(series.Path))
            {
                Directory.Delete(series.Path, true);
            }

            var scan = new Thread(() => _app.Get<IDiskScanService>().Scan(series));

            using (_app.Get<IOwnerLocks>().Enter(series.Id))
            {
                scan.Start();

                // The scan has nothing to do before the lock that takes this long.
                scan.Join(TimeSpan.FromSeconds(1)).Should().BeFalse();
                TestRelease.Create("1080p.WEB-DL").WriteTo(_app.PathOf(series, "Quiet Harbour - S01E01.mkv"));
            }

            scan.Join();

            _app.GetVersions(series).Should().ContainSingle();
        }

        /// <summary>This can fail only when the second disk ignores upper and lower case.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void should_have_one_entry_after_a_rename_of_only_upper_and_lower_case(bool isFolder)
        {
            using var disk = new SecondDisk();
            using var app = new MultifileTestApp(disk.Folder);
            var series = app.AddSeries(app.Configure());
            var releases = new[] { "S01E01", "S01E02E03" }.Select(e => TestRelease.Create("1080p.HDTV", name: $"Quiet.Harbour.{e}")).ToList();
            releases.ForEach(r => app.ImportDownload(series, r, ReleaseSourceType.Rss));
            var paths = app.GetVersions(series).Select(v => app.PathOf(series, v.RelativePath)).ToList();

            foreach (var path in isFolder ? paths.Select(Path.GetDirectoryName).Distinct() : paths)
            {
                var newPath = Path.Combine(Path.GetDirectoryName(path), Path.GetFileName(path).ToLowerInvariant());

                // A disk that ignores upper and lower case can ignore a direct rename.
                Directory.Move(path, path + ".tmp");
                Directory.Move(path + ".tmp", newPath);
            }

            app.Scan(series);

            app.GetVersions(series).Should().HaveCount(2).And.OnlyContain(v => !v.IsReplaceable);
            app.ImportDownload(series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss).Single().Errors.Should().NotBeEmpty();
            LibraryState.ReadVideos(series.Path).Should().BeEquivalentTo(releases.Select(r => r.Content));
        }

        [Test]
        public void should_not_note_missing_files_when_the_library_disk_is_missing()
        {
            ImportBoth();
            var hidden = _app.LibraryFolder + "-hidden";

            Directory.Move(_app.LibraryFolder, hidden);
            _app.Scan(_series);
            Directory.CreateDirectory(_app.LibraryFolder);
            _app.Scan(_series);

            // The empty folder of a mount can also contain other files.
            Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "Other"));
            File.WriteAllText(Path.Combine(_app.LibraryFolder, "Other", "readme.txt"), "not mounted");
            _app.Scan(_series);
            Directory.Delete(_app.LibraryFolder, true);
            Directory.Move(hidden, _app.LibraryFolder);

            _app.GetVersions(_series).Should().HaveCount(2);
            _app.GetVersions(_series).Should().OnlyContain(v => v.IsReplaceable);
            _app.Get<IMultifileStateRepository>().GetVanishedFiles(_series.Id).Should().BeEmpty();
        }

        [Test]
        public void should_keep_a_file_that_another_program_changed()
        {
            var (hdPath, uhdPath) = ImportBoth();

            File.AppendAllText(hdPath, " changed by a person");
            File.AppendAllText(uhdPath, " changed by a person");
            _app.Scan(_series);

            _app.GetVersions(_series).Should().HaveCount(2);
            _app.GetVersions(_series).Should().OnlyContain(v => !v.IsReplaceable);
        }

        [Test]
        public void should_keep_a_new_file_that_a_person_put_in_the_folder()
        {
            ImportBoth();
            var own = TestRelease.Create("1080p.BluRay", "OWN");

            own.WriteTo(_app.PathOf(_series, own.Title + ".mkv"));
            _app.Scan(_series);

            var version = _app.GetVersions(_series).Single(v => v.RelativePath.Contains("OWN"));
            version.IsMain.Should().BeFalse();
            version.IsReplaceable.Should().BeFalse();
            version.CopyId.Should().Be(HdCopy);
            LibraryState.ShouldBeConsistent(_app, _series, "after a scan with a new file");
        }

        [Test]
        public void should_make_a_deleted_main_file_an_extra_version_again_only_when_it_returns()
        {
            var (hdPath, uhdPath) = ImportBoth();
            var content = File.ReadAllText(uhdPath);

            _app.DeleteMainFile(_series);

            File.Exists(hdPath).Should().BeFalse();
            File.ReadAllText(uhdPath).Should().Be(content);
            _app.GetVersions(_series).Single().IsMain.Should().BeTrue();
            LibraryState.ShouldBeConsistent(_app, _series, "after a person deleted the main file");
            _app.Get<IMultifileStateRepository>().GetVanishedFiles(_series.Id).Should().BeEmpty();
        }

        [TestCase("1080p.BluRay")]
        [TestCase("2160p.BluRay")]
        public void should_recognise_a_file_with_a_number_after_its_row_is_removed(string quality)
        {
            var first = TestRelease.Create(quality, "FIRST");
            var second = TestRelease.Create(quality, "FIRST");
            _app.ImportDownload(_series, first, ReleaseSourceType.InteractiveSearch);
            _app.Editor.SetKeep(_series.Id, _app.GetVersions(_series).Single().RelativePath, true);
            _app.ImportDownload(_series, second, ReleaseSourceType.InteractiveSearch);
            var numbered = _app.GetVersions(_series).Single(v => v.RelativePath.Contains("[2]"));

            _app.Get<IMultifileFileRepository>().Purge();
            _app.Scan(_series);

            var found = _app.GetVersions(_series).Single(v => RelativePaths.AreSame(v.RelativePath, numbered.RelativePath));
            found.IsReplaceable.Should().BeFalse();
            found.StoredFile.Quality.Quality.Should().Be(numbered.StoredFile.Quality.Quality);
            found.StoredFile.ReleaseGroup.Should().Be("FIRST");
        }

        [Test]
        public void should_write_a_new_database_id_when_a_scan_removes_a_mark()
        {
            var (hdPath, uhdPath) = ImportBoth();
            var firstId = _app.Get<IDatabaseIdentity>().CurrentId;

            File.AppendAllText(uhdPath, " changed by a person");
            _app.Scan(_series);
            var secondId = _app.Get<IDatabaseIdentity>().CurrentId;
            File.Move(hdPath, Path.Combine(TempFolder, "away.mkv"));
            _app.Scan(_series);

            secondId.Should().NotBe(firstId);
            _app.Get<IDatabaseIdentity>().CurrentId.Should().NotBe(secondId);
        }

        private List<string> ReadEpisodes()
        {
            return _app.GetVersions(_series).Select(v => $"{v.RelativePath}: {string.Join(", ", v.Episodes.Select(e => e.EpisodeNumber))}").ToList();
        }

        private (string HdPath, string UhdPath) ImportBoth()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
            _app.ImportDownload(_series, TestRelease.Create("2160p.WEB-DL"), ReleaseSourceType.InteractiveSearch).Single().Errors.Should().BeEmpty();

            var versions = _app.GetVersions(_series);

            return (_app.PathOf(_series, versions.Single(v => v.CopyId == HdCopy).RelativePath),
                    _app.PathOf(_series, versions.Single(v => v.CopyId == UhdCopy).RelativePath));
        }
    }
}
