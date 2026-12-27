using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    [NonParallelizable]
    public class EditorFixture : TestBase
    {
        private const int UhdCopy = 1;
        private const int HdCopy = 2;

        private FaultInjector _faults;
        private MultifileTestApp _app;
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            _faults = new FaultInjector();
            _app = new MultifileTestApp(TempFolder, _faults);
            _series = _app.AddSeries(_app.Configure());
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
        }

        [Test]
        public void should_store_keep_for_a_file_that_is_missing_at_the_moment()
        {
            ImportBoth();
            var relativePath = _app.GetVersions(_series).Single(v => !v.IsMain).RelativePath;
            var path = _app.PathOf(_series, relativePath);
            File.Move(path, path + ".away");

            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetCopy(_series.Id, relativePath, UhdCopy));
            _app.Editor.SetKeep(_series.Id, relativePath, true);
            File.Move(path + ".away", path);

            _app.GetVersions(_series).Single(v => v.RelativePath == relativePath).IsReplaceable.Should().BeFalse();
        }

        [TestCase("1080p")]
        [TestCase("2160p")]
        public void should_add_a_picked_release_next_to_a_file_that_a_person_keeps(string resolution)
        {
            ImportBoth();
            var kept = PathOf(resolution + ".WEB-DL");
            var content = File.ReadAllText(_app.PathOf(_series, kept));

            _app.Editor.SetKeep(_series.Id, kept, true);
            _app.ImportDownload(_series, TestRelease.Create(resolution + ".BluRay"), ReleaseSourceType.InteractiveSearch).Single().Errors.Should().BeEmpty();

            File.ReadAllText(_app.PathOf(_series, kept)).Should().Be(content);
            _app.GetVersions(_series).Should().HaveCount(3);
            LibraryState.ShouldBeConsistent(_app, _series, "after Keep and a pick");
        }

        [Test]
        public void should_not_allow_two_replaceable_files_in_one_copy()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            var kept = PathOf("1080p.WEB-DL");
            _app.Editor.SetKeep(_series.Id, kept, true);
            _app.ImportDownload(_series, TestRelease.Create("1080p.BluRay"), ReleaseSourceType.InteractiveSearch);

            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_series.Id, kept, false));

            _app.Editor.SetKeep(_series.Id, PathOf("1080p.BluRay"), true);
            _app.Editor.SetKeep(_series.Id, kept, false);
            _app.GetVersions(_series).Single(v => v.IsReplaceable).RelativePath.Should().Be(kept);
        }

        [Test]
        public void should_refuse_a_place_that_already_has_a_replaceable_file()
        {
            ImportBoth();

            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetCopy(_series.Id, PathOf("2160p"), HdCopy));

            LibraryState.ShouldBeConsistent(_app, _series, "after a refused change");
        }

        [Test]
        public void should_use_the_place_that_a_person_set()
        {
            ImportBoth();
            var uhd = PathOf("2160p");
            _app.Editor.SetKeep(_series.Id, uhd, true);

            _app.Editor.SetCopy(_series.Id, uhd, HdCopy);

            Version("2160p").CopyId.Should().Be(HdCopy);
            Version("2160p").IsReplaceable.Should().BeFalse();
            _app.Scan(_series);
            Version("2160p").CopyId.Should().Be(HdCopy);
            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_series.Id, uhd, false));

            _app.Editor.SetCopy(_series.Id, uhd, null);
            Version("2160p").CopyId.Should().Be(UhdCopy);
            Version("2160p").IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_remember_the_place_of_a_kept_main_file()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);
            var path = PathOf("1080p");
            _app.Editor.SetKeep(_series.Id, path, true);

            _app.Editor.SetCopy(_series.Id, path, UhdCopy);
            _app.Scan(_series);

            _app.GetVersions(_series).Single().CopyId.Should().Be(UhdCopy);
            _app.GetVersions(_series).Single().IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_keep_a_file_with_an_unknown_place_until_a_person_sets_it()
        {
            var unreadable = TestRelease.CreateUnreadable("DVDRip");
            unreadable.WriteTo(_app.PathOf(_series, unreadable.Title + ".mkv"));
            _app.Scan(_series);
            var path = PathOf("");

            _app.GetVersions(_series).Single().CopyId.Should().BeNull();
            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_series.Id, path, false));
            _app.Editor.SetCopy(_series.Id, path, HdCopy);
            _app.Editor.SetKeep(_series.Id, path, false);

            _app.GetVersions(_series).Single().IsReplaceable.Should().BeTrue();
            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetCopy(_series.Id, path, null));
        }

        [Test]
        public void should_delete_only_the_chosen_extra_version()
        {
            ImportBoth();
            var uhd = Version("2160p");

            _app.Editor.Delete(_series.Id, uhd);

            _app.GetVideosOnDisk(_series).Should().Equal(PathOf("1080p"));
            LibraryState.ReadVideos(_app.RecycleBin).Should().HaveCount(1);
            Assert.Throws<MultifileConflictException>(() => _app.Editor.Delete(_series.Id, Version("1080p")));
            LibraryState.ShouldBeConsistent(_app, _series, "after a delete");
        }

        [Test]
        public void should_not_delete_another_extra_version_with_the_same_path()
        {
            ImportBoth();
            var chosen = Version("2160p");
            File.WriteAllText(_app.PathOf(_series, chosen.RelativePath), "another file");
            var storedFile = _app.Get<IMultifileFileRepository>().GetByOwner(_series.Id).Single(f => f.RelativePath == chosen.RelativePath);
            storedFile.Size = "another file".Length;
            _app.Get<IMultifileFileRepository>().Update(storedFile);

            Assert.Throws<MultifileConflictException>(() => _app.Editor.Delete(_series.Id, chosen));

            File.ReadAllText(_app.PathOf(_series, chosen.RelativePath)).Should().Be("another file");
        }

        [Test]
        public void should_keep_every_file()
        {
            ImportBoth();
            var id = _app.Get<IDatabaseIdentity>().CurrentId;

            _app.Editor.KeepAll().Should().Be(2);

            _app.GetVersions(_series).Should().OnlyContain(v => !v.IsReplaceable);
            _app.Get<IDatabaseIdentity>().CurrentId.Should().NotBe(id);
        }

        [Test]
        public void should_prepare_the_settings_for_the_official_build()
        {
            ImportBoth();
            var config = _app.Get<IConfigService>();
            config.DownloadPropersAndRepacks = ProperDownloadTypes.PreferAndUpgrade;

            var result = _app.Get<IPrepareForOfficialService>().Prepare();

            result.Changes.Should().HaveCount(2);
            result.ExtraFiles.Should().Equal(_app.PathOf(_series, PathOf("2160p")));
            config.DownloadPropersAndRepacks.Should().Be(ProperDownloadTypes.DoNotPrefer);
            _app.Get<IQualityProfileService>().All().Should().OnlyContain(p => !p.UpgradeAllowed);
        }

        [Test]
        public void should_refuse_to_prepare_without_a_recycle_bin()
        {
            _app.Get<IConfigService>().RecycleBin = "";

            Assert.Throws<MultifileConflictException>(() => _app.Get<IPrepareForOfficialService>().Prepare());

            _app.Get<IQualityProfileService>().All().Should().OnlyContain(p => p.UpgradeAllowed);
        }

        [Test]
        public void should_refuse_a_change_while_another_thread_works_on_the_series()
        {
            ImportBoth();
            using var isLocked = new ManualResetEventSlim();
            using var canRelease = new ManualResetEventSlim();

            var other = Task.Run(() =>
            {
                using (_app.Get<IOwnerLocks>().Enter(_series.Id))
                {
                    isLocked.Set();
                    canRelease.Wait(TimeSpan.FromMinutes(1));
                }
            });

            isLocked.Wait();
            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_series.Id, PathOf("1080p"), true));
            canRelease.Set();
            other.Wait();
            _app.Editor.SetKeep(_series.Id, PathOf("1080p"), true);
            Version("1080p").IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_not_turn_keep_off_for_another_file()
        {
            ImportBoth();
            var version = Version("1080p");
            _app.Editor.SetKeep(_series.Id, version.RelativePath, true);

            Assert.Throws<MultifileConflictException>(() => _app.Editor.SetKeep(_series.Id, version.RelativePath, false, version.Size + 1));

            Version("1080p").IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_not_replace_a_file_that_a_person_keeps_before_the_copy_ends()
        {
            var old = TestRelease.Create("1080p.WEB-DL");
            var better = TestRelease.Create("1080p.BluRay");
            _app.ImportDownload(_series, old, ReleaseSourceType.Rss);
            var path = PathOf("1080p");
            var wasKept = false;

            _faults.RunBeforeCall(nameof(IVersionFiles.LinkOrCopy), 1, () =>
            {
                _app.Editor.SetKeep(_series.Id, path, true);
                wasKept = true;
            });
            _faults.IsActive = true;
            _app.ImportDownload(_series, better, ReleaseSourceType.InteractiveSearch);

            wasKept.Should().BeTrue();
            LibraryState.ReadVideos(_series.Path).Should().BeEquivalentTo(old.Content, better.Content);
            LibraryState.ShouldBeConsistent(_app, _series, "after Keep during the copy");
        }

        [Test]
        public void should_not_replace_a_file_that_a_person_keeps_during_the_copy()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss);

            for (var i = 0; i < 10; i++)
            {
                var better = TestRelease.Create("1080p.BluRay", "GROUP" + i);
                var before = _app.GetVersions(_series).Single(v => v.IsReplaceable);
                var content = File.ReadAllText(_app.PathOf(_series, before.RelativePath));
                var wasKept = false;

                var tasks = new[]
                {
                    Task.Run(() => _app.ImportDownload(_series, better, ReleaseSourceType.InteractiveSearch)),
                    Task.Run(() => _app.Scan(_series)),
                    Task.Run(() =>
                    {
                        try
                        {
                            _app.Editor.SetKeep(_series.Id, before.RelativePath, true);
                            wasKept = true;
                        }
                        catch (MultifileConflictException)
                        {
                            // The import was first, so the file is in the recycle bin.
                        }
                    })
                };

                Task.WaitAll(tasks);

                if (wasKept)
                {
                    LibraryState.ReadVideos(_series.Path).Should().Contain(content);
                }
                else
                {
                    LibraryState.ReadVideos(_series.Path).Concat(LibraryState.ReadVideos(_app.RecycleBin)).Should().Contain(content);
                }

                LibraryState.ShouldBeConsistent(_app, _series, $"after round {i}");
            }
        }

        private void ImportBoth()
        {
            _app.ImportDownload(_series, TestRelease.Create("1080p.WEB-DL"), ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();
            _app.ImportDownload(_series, TestRelease.Create("2160p.WEB-DL"), ReleaseSourceType.InteractiveSearch).Single().Errors.Should().BeEmpty();
        }

        private EpisodeVersion Version(string name)
        {
            var words = name.Split('.');

            return _app.GetVersions(_series).Single(v => words.All(w => v.RelativePath.Contains(w.Replace("WEB-DL", "WEB").Replace("BluRay", "Bluray"))));
        }

        private string PathOf(string name)
        {
            return Version(name).RelativePath;
        }
    }
}
