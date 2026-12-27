using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.AutoTagging.Specifications;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class FolderFixture : TestBase
    {
        private MultifileTestApp _app;
        private Series _series;
        private string _newPath;
        private FaultInjector _faults;
        private SecondDisk _otherDisk;

        [SetUp]
        public void SetUp()
        {
            _otherDisk = null;
            _faults = new FaultInjector();
            _app = new MultifileTestApp(TempFolder, _faults);
            _series = _app.AddSeries(_app.Configure());
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            _app.ImportDownload(_series, TestRelease.Create("2160p.WEB-DL"), ReleaseSourceType.InteractiveSearch);
            _newPath = Path.Combine(_app.LibraryFolder, "Another folder");
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
            _otherDisk?.Dispose();
        }

        [Test]
        public void should_move_every_version_with_the_folder()
        {
            var contents = LibraryState.ReadVideos(_series.Path);

            Move();

            var moved = _app.GetSeries(_series.Id);
            moved.Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, moved, "after a move");
            _app.GetVersions(_series).Should().OnlyContain(v => v.IsReplaceable);
        }

        [Test]
        public void should_move_every_file_to_another_disk()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var subtitle = Path.Combine(_series.Path, "Subs", "English.srt");
            Directory.CreateDirectory(Path.GetDirectoryName(subtitle));
            File.WriteAllText(subtitle, "subtitle");
            var date = File.GetLastWriteTimeUtc(subtitle);
            UseOtherDisk();

            Move();

            Directory.Exists(_series.Path).Should().BeFalse();
            _app.GetSeries(_series.Id).Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            File.GetLastWriteTimeUtc(Path.Combine(_newPath, "Subs", "English.srt")).Should().BeCloseTo(date, TimeSpan.FromMilliseconds(10));
            Directory.GetFileSystemEntries(_otherDisk.Folder).Should().ContainSingle();
            LibraryState.ShouldBeConsistent(_app, _app.GetSeries(_series.Id), "after a move");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_keep_files_that_another_program_adds_or_changes_during_the_move(bool isDestinationPresent)
        {
            var added = TestRelease.Create("1080p.HDTV", "ADDED");
            var changed = TestRelease.Create("1080p.HDTV", "CHANGED");
            var contents = LibraryState.ReadVideos(_series.Path);
            var changedPath = _app.PathOf(_series, _app.GetVersions(_series).First().RelativePath);
            UseOtherDisk();

            if (isDestinationPresent)
            {
                Directory.CreateDirectory(_newPath);
            }

            _faults.RunBeforeCall(nameof(IDiskProvider.DeleteFile), 1, () =>
            {
                added.WriteTo(Path.Combine(_series.Path, "New", "Added.mkv"));
                File.Delete(changedPath);
                changed.WriteTo(changedPath);
            });
            _faults.IsActive = true;
            Move();
            _faults.IsActive = false;

            _app.GetSeries(_series.Id).Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            LibraryState.ReadVideos(_series.Path).Should().Contain(new[] { added.Content, changed.Content });
            _app.Get<IMultifileStateRepository>().GetWarnings().Should().ContainSingle(w => w.OwnerId == _series.Id);
        }

        [Test]
        public void should_not_overwrite_a_file_that_appears_at_the_destination_during_the_move()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var path = _app.GetVersions(_series).First().RelativePath;
            var foreign = TestRelease.Create("1080p.HDTV", "FOREIGN");
            UseOtherDisk();
            Directory.CreateDirectory(_newPath);

            _faults.RunBeforeCall(nameof(IDiskProvider.CopyPermissions), 1, () => foreign.WriteTo(Path.Combine(_newPath, path)));
            _faults.IsActive = true;
            Move();
            _faults.IsActive = false;

            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
            LibraryState.ReadVideos(_otherDisk.Folder).Should().BeEquivalentTo(foreign.Content);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_lose_a_file_when_the_process_ends_during_a_move(bool isOtherDisk)
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var destination = isOtherDisk ? null : _newPath;

            for (var call = 1; call < 100; call++)
            {
                _otherDisk?.Dispose();
                _otherDisk = new SecondDisk();
                _newPath = destination ?? Path.Combine(_otherDisk.Folder, "Series");

                var hasEnded = MoveUntilCrash(call);
                var series = _app.GetSeries(_series.Id);

                LibraryState.ReadVideos(series.Path).Should().BeEquivalentTo(contents, "every file is there after the end at call {0}", call);
                LibraryState.ShouldBeConsistent(_app, series, $"after the end at call {call}");
                Directory.GetDirectories(Path.GetDirectoryName(_newPath), ".*").Should().BeEmpty();

                if (!hasEnded)
                {
                    call.Should().BeGreaterThan(4);
                    series.Path.Should().Be(_newPath);
                    return;
                }

                RestoreFolder(series.Path, contents);
            }

            Assert.Fail("The move never finished");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_enter_a_link_to_a_folder(bool isMove)
        {
            var other = Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "Other")).FullName;
            var video = TestRelease.Create("1080p.HDTV").WriteTo(Path.Combine(other, "Kept.mkv"));
            var date = File.GetLastWriteTimeUtc(video);
            Directory.CreateSymbolicLink(Path.Combine(_series.Path, "Extras"), "../Other");

            UseOtherDisk();

            if (isMove)
            {
                Move();
                File.Exists(Path.Combine(_newPath, "Extras", "Kept.mkv")).Should().BeTrue();
            }
            else
            {
                _app.Get<IConfigService>().RecycleBin = _otherDisk.Folder;
                _app.Get<IRecycleBinProvider>().DeleteFolder(_series.Path);
            }

            Directory.Exists(_series.Path).Should().BeFalse();
            File.GetLastWriteTimeUtc(video).Should().Be(date);
            LibraryState.ReadVideos(other).Should().ContainSingle();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_not_delete_the_target_of_a_link(bool isLinkItself)
        {
            var other = Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "Other")).FullName;
            var video = TestRelease.Create("1080p.HDTV").WriteTo(Path.Combine(other, "Kept.mkv"));
            File.SetAttributes(video, FileAttributes.ReadOnly);
            var link = Path.Combine(_series.Path, "Extras");
            Directory.CreateSymbolicLink(link, other);

            _app.Get<IConfigService>().RecycleBin = string.Empty;
            _app.Get<IRecycleBinProvider>().DeleteFolder(isLinkItself ? link : _series.Path);

            File.Exists(link).Should().BeFalse();
            LibraryState.ReadVideos(other).Should().ContainSingle();
            File.GetAttributes(video).Should().HaveFlag(FileAttributes.ReadOnly);
        }

        [TestCase("")]
        [TestCase("/")]
        public void should_delete_only_the_link_when_a_download_folder_is_one(string end)
        {
            var other = Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "Other")).FullName;
            TestRelease.Create("1080p.HDTV").WriteTo(Path.Combine(other, "Kept.mkv"));
            var link = Path.Combine(_app.DownloadFolder, "Release");
            Directory.CreateSymbolicLink(link, other);

            _app.Get<IDiskProvider>().DeleteFolder(link + end, true);

            LibraryState.ReadVideos(other).Should().ContainSingle();
        }

        [Test]
        public void should_not_clean_up_the_target_of_a_link_in_the_recycle_bin()
        {
            var other = Directory.CreateDirectory(Path.Combine(_app.LibraryFolder, "Other")).FullName;
            var video = TestRelease.Create("1080p.HDTV").WriteTo(Path.Combine(other, "Kept.mkv"));
            File.SetLastWriteTimeUtc(video, DateTime.UtcNow.AddYears(-1));
            Directory.CreateSymbolicLink(Path.Combine(_app.RecycleBin, "Extras"), other);

            _app.Get<IRecycleBinProvider>().Cleanup();
            File.Exists(video).Should().BeTrue();

            _app.Get<IRecycleBinProvider>().Empty();
            File.Exists(video).Should().BeTrue();
        }

        [Test]
        public void should_refuse_a_destination_whose_library_folder_does_not_exist()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var library = Path.Combine(TempFolder, "not-mounted");
            _app.Get<IRootFolderRepository>().Insert(new RootFolder { Path = library });
            _newPath = Path.Combine(library, "Series");

            Move();

            Directory.Exists(library).Should().BeFalse();
            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
        }

        [Test]
        public void should_refuse_a_destination_with_a_file_of_the_same_name()
        {
            var name = _app.GetVersions(_series).First().RelativePath;
            var contents = LibraryState.ReadVideos(_series.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_newPath, name)));
            File.WriteAllText(Path.Combine(_newPath, name), "of a person");

            Move();

            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            File.ReadAllText(Path.Combine(_newPath, name)).Should().Be("of a person");
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
        }

        [TestCase("")]
        [TestCase("Season 1")]
        [TestCase("New")]
        public void should_refuse_a_destination_that_leads_to_the_source_through_another_path(string subfolder)
        {
            using var otherPath = new OtherPath(_app.LibraryFolder, Path.Combine(TempFolder, "other-path"));
            var contents = LibraryState.ReadVideos(_series.Path);
            _app.Get<IRootFolderRepository>().Insert(new RootFolder { Path = otherPath.Path });
            _newPath = Path.Combine(otherPath.Path, Path.GetFileName(_series.Path), subfolder).TrimEnd(Path.DirectorySeparatorChar);

            Move();

            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, _series, "after the refused move");
        }

        [TestCase(FolderMoveStep.Renaming)]
        [TestCase(FolderMoveStep.InPlace)]
        public void should_find_a_moved_folder_when_its_disk_is_back(FolderMoveStep step)
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var hidden = _newPath + "-hidden";
            Directory.Move(_series.Path, hidden);
            SaveOpenMove(_series, _newPath, step);
            _app.Dispose();
            _app = new MultifileTestApp(TempFolder);
            _app.Get<IEpisodeReconciler>().GetBlockedSeriesIds().Should().Contain(_series.Id);

            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay", "NEW"), ReleaseSourceType.Rss);
            Directory.Exists(_series.Path).Should().BeFalse("an import does not create the folder at the old path");

            Directory.Move(hidden, _newPath);
            _app.Scan(_app.GetSeries(_series.Id));

            _app.GetSeries(_series.Id).Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, _app.GetSeries(_series.Id), "after the disk is back");
        }

        [Test]
        public void should_find_a_moved_folder_when_the_recovery_of_another_series_fails()
        {
            const FolderMoveStep unknownStep = (FolderMoveStep)99;
            var other = _app.AddSeries(_app.Get<IQualityProfileRepository>().All().First(), "Other Harbour");
            var contents = LibraryState.ReadVideos(_series.Path);
            SaveOpenMove(other, _newPath + "-other", unknownStep);
            Directory.Move(_series.Path, _newPath);
            SaveOpenMove(_series, _newPath, FolderMoveStep.Renaming);

            _app.Dispose();
            _app = new MultifileTestApp(TempFolder);

            _app.GetSeries(_series.Id).Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, _app.GetSeries(_series.Id), "after the restart");
        }

        [Test]
        public void should_restore_the_path_when_the_folder_is_not_available()
        {
            var hidden = _series.Path + "-hidden";
            Directory.Move(_series.Path, hidden);

            Move();

            Directory.Move(hidden, _series.Path);
            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            LibraryState.ShouldBeConsistent(_app, _series, "after the folder is back");
        }

        [Test]
        public void should_not_save_a_new_path_without_known_files_when_the_library_is_not_mounted()
        {
            var other = _app.AddSeries(_series.QualityProfile.Value, "Second Lake");
            var release = TestRelease.Create("1080p.WEB-DL");
            var disk = _app.LibraryFolder + "-disk";
            release.WriteTo(_app.PathOf(other, release.Title + ".mkv"));
            Directory.Move(_app.LibraryFolder, disk);
            Directory.CreateDirectory(_app.LibraryFolder);

            _app.MoveOwner(other, _newPath);

            Directory.Delete(_app.LibraryFolder, true);
            Directory.Move(disk, _app.LibraryFolder);
            _app.GetSeries(other.Id).Path.Should().Be(other.Path);
            _app.Scan(other);
            _app.GetVersions(other).Should().ContainSingle();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_move_an_old_folder_when_the_library_is_not_mounted()
        {
            var other = _app.AddSeries(_series.QualityProfile.Value, "Second Lake");
            var oldRelease = TestRelease.Create("720p.WEB-DL");
            var oldFile = _app.PathOf(_series, oldRelease.Title + ".mkv");
            var disk = _app.LibraryFolder + "-disk";
            _app.ImportDownload(other, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            var contents = LibraryState.ReadVideos(_series.Path);
            UseOtherDisk();
            Directory.Move(_app.LibraryFolder, disk);
            oldRelease.WriteTo(oldFile);

            Move();

            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            File.Exists(oldFile).Should().BeTrue();
            Directory.Exists(_newPath).Should().BeFalse();

            Directory.Delete(_app.LibraryFolder, true);
            Directory.Move(disk, _app.LibraryFolder);
            Move();
            _app.GetSeries(_series.Id).Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
        }

        [Test]
        public void should_not_save_a_new_path_when_the_files_are_stored_as_missing()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var hidden = _series.Path + "-hidden";
            _app.ImportDownload(_app.AddSeries(_series.QualityProfile.Value, "Second Lake"), TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            Directory.Move(_series.Path, hidden);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().BeEmpty();

            Move();

            Directory.Move(hidden, _series.Path);
            _app.GetSeries(_series.Id).Path.Should().Be(_series.Path);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().HaveCount(contents.Count).And.OnlyContain(v => !v.IsReplaceable);
            ExceptionVerification.IgnoreWarns();
        }

        [TestCase(true, 2)]
        [TestCase(false, 1)]
        public void should_warn_about_the_folders_when_a_series_is_removed_during_a_move(bool hasTemporaryFolder, int warnings)
        {
            SaveOpenMove(_series, _newPath, FolderMoveStep.Renaming);

            if (hasTemporaryFolder)
            {
                Directory.CreateDirectory(_newPath + "-temporary");
            }

            _app.RemoveOwner(_series, false);

            _app.GetOwners().Should().BeEmpty();
            ExceptionVerification.ExpectedWarns(warnings);
        }

        [Test]
        public void should_keep_every_file_of_a_renamed_library_when_the_series_are_added_again()
        {
            var profile = _series.QualityProfile.Value;
            var other = _app.AddSeries(profile, "Second Lake");
            _app.ImportDownload(other, TestRelease.Create("1080p.WEB-DL", name: "Quiet.Harbour.S01E02E03"), ReleaseSourceType.Rss);
            var allSeries = new[] { _series, other };
            var contents = LibraryState.ReadVideos(_app.LibraryFolder);

            foreach (var path in Directory.GetFiles(_app.LibraryFolder, "*.mkv", SearchOption.AllDirectories))
            {
                File.Move(path, Path.Combine(Path.GetDirectoryName(path), $"{Path.GetFileNameWithoutExtension(path)} renamed.mkv"));
            }

            var names = Directory.GetFiles(_app.LibraryFolder, "*.mkv", SearchOption.AllDirectories);
            _app.Scan(_series);
            _app.GetVersions(_series).Should().NotContain(v => v.RelativePath.Contains("renamed"));

            foreach (var series in allSeries)
            {
                _app.RemoveOwner(series, false);
            }

            // The page Library Import shows these folders.
            _app.Get<IRootFolderService>().AllWithUnmappedFolders().Single().UnmappedFolders.Select(f => f.Path)
                .Should().BeEquivalentTo(allSeries.Select(s => s.Path));

            var addedAgain = allSeries.Select(s => _app.AddSeries(profile, s.Title)).ToList();
            addedAgain.ForEach(_app.Scan);

            addedAgain.SelectMany(s => _app.GetVersions(s).Select(v => _app.PathOf(s, v.RelativePath))).Should().BeEquivalentTo(names);
            addedAgain.SelectMany(_app.GetVersions).Should().OnlyContain(v => !v.IsReplaceable);
            _app.GetVersions(addedAgain[1]).Single().Episodes.Select(e => e.EpisodeNumber).Should().BeEquivalentTo(new[] { 2, 3 });
            LibraryState.ReadVideos(_app.LibraryFolder).Should().BeEquivalentTo(contents);
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_not_mix_two_deleted_folders_in_the_recycle_bin()
        {
            var name = _app.GetVersions(_series).First().RelativePath;
            var older = Path.Combine(_app.RecycleBin, Path.GetFileName(_series.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(older, name)));
            File.WriteAllText(Path.Combine(older, name), "deleted before");

            _app.Get<IRecycleBinProvider>().DeleteFolder(_series.Path);

            File.ReadAllText(Path.Combine(older, name)).Should().Be("deleted before");
            LibraryState.ReadVideos(_app.RecycleBin).Should().HaveCount(3);
        }

        [Test]
        public void should_find_every_file_when_a_scan_waits_during_a_move()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var added = TestRelease.Create("1080p.HDTV", "ADDED");
            var loadedSeries = _app.GetSeries(_series.Id);
            var scan = new Thread(() => _app.Get<IDiskScanService>().Scan(loadedSeries));
            UseOtherDisk();

            _faults.RunBeforeCall(nameof(IDiskProvider.DeleteFile), 1, () =>
            {
                added.WriteTo(Path.Combine(_series.Path, "Added.mkv"));
                scan.Start();
            });
            _faults.IsActive = true;
            Move();
            _faults.IsActive = false;
            scan.Join();

            ShouldHaveMoved(contents);
        }

        [Test]
        public void should_find_every_file_when_a_scan_of_all_series_loaded_the_old_path()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var other = _app.AddSeries(_app.Get<IQualityProfileRepository>().All().First(), "Other Harbour");
            _app.ImportDownload(other, TestRelease.Create("1080p.WEB-DL", name: "Other.Harbour.S01E01"), ReleaseSourceType.Rss);
            var loadedSeries = _app.GetSeries(_series.Id);
            Move();

            _app.Get<IDiskScanService>().Scan(loadedSeries);

            ShouldHaveMoved(contents);
        }

        [Test]
        public void should_not_save_an_old_path_with_a_list_of_series_and_automatic_tags()
        {
            _app.Get<IAutoTaggingRepository>().Insert(new AutoTag { Name = "Every series", Specifications = new List<IAutoTaggingSpecification>(), Tags = new HashSet<int> { 3 } });
            var contents = LibraryState.ReadVideos(_series.Path);
            var loadedSeries = _app.GetOwners();
            Move();

            _app.Get<ISeriesService>().UpdateSeries(loadedSeries, true);

            ShouldHaveMoved(contents);
        }

        [Test]
        public void should_not_save_an_old_path_after_a_move()
        {
            var contents = LibraryState.ReadVideos(_series.Path);
            var loadedSeries = _app.GetSeries(_series.Id);
            loadedSeries.Tags = new HashSet<int> { 7 };
            Move();

            _app.Get<ISeriesService>().UpdateSeries(loadedSeries);
            loadedSeries.Path = _series.Path;
            _app.Get<ISeriesService>().UpdateSeries(new List<Series> { loadedSeries }, true);
            _app.Get<ISeriesRepository>().Update(loadedSeries);

            _app.GetSeries(_series.Id).Tags.Should().BeEquivalentTo(new[] { 7 });
            _app.Scan(_series);
            ShouldHaveMoved(contents);
        }

        private void ShouldHaveMoved(List<string> contents)
        {
            var moved = _app.GetSeries(_series.Id);

            moved.Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().BeEquivalentTo(contents);
            LibraryState.ShouldBeConsistent(_app, moved, "after the move");
            _app.GetVersions(moved).Should().HaveCount(contents.Count).And.OnlyContain(v => v.IsReplaceable);
        }

        private void UseOtherDisk()
        {
            _otherDisk = new SecondDisk();
            _newPath = Path.Combine(_otherDisk.Folder, "Series");
        }

        /// <summary>End the process at this call of a move, start the app again, and return whether the process has ended.</summary>
        private bool MoveUntilCrash(int call)
        {
            _app.Dispose();
            _faults = new FaultInjector(call, FaultMoment.AfterCall);
            _app = new MultifileTestApp(TempFolder, _faults);
            _faults.IsActive = true;

            try
            {
                Move();
            }
            catch (ProcessEndedException)
            {
            }

            _app.Dispose();
            _app = new MultifileTestApp(TempFolder);

            return _faults.HasFailed;
        }

        /// <summary>Put the files back into the first folder, without copies from an earlier try.</summary>
        private void RestoreFolder(string currentPath, List<string> contents)
        {
            if (currentPath != _series.Path)
            {
                if (Directory.Exists(_series.Path))
                {
                    Directory.Delete(_series.Path, true);
                }

                foreach (var file in Directory.GetFiles(currentPath, "*", SearchOption.AllDirectories))
                {
                    var path = Path.Combine(_series.Path, Path.GetRelativePath(currentPath, file));

                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.Copy(file, path);
                }

                var series = _app.GetSeries(_series.Id);
                series.Path = _series.Path;
                _app.Get<ISeriesService>().UpdatePath(series);
            }

            if (Directory.Exists(_newPath))
            {
                Directory.Delete(_newPath, true);
            }

            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(contents);
        }

        /// <summary>Save the record of a move that the end of the process interrupted.</summary>
        private void SaveOpenMove(Series series, string destination, FolderMoveStep step)
        {
            _app.Get<IMultifileStateRepository>().SaveFolderMove(series.Id, new FolderMove
            {
                Source = series.Path,
                Destination = destination,
                TemporaryPath = destination + "-temporary",
                Step = step
            });
        }

        private void Move()
        {
            _app.Get<IExecute<MoveSeriesCommand>>().Execute(new MoveSeriesCommand
            {
                SeriesId = _series.Id,
                SourcePath = _series.Path,
                DestinationPath = _newPath
            });
        }
    }
}
