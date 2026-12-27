using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Files with several episodes, season packs and episodes that get a new id.</summary>
    [TestFixture]
    [NonParallelizable]
    public class EpisodesFixture : TestBase
    {
        private readonly (int, string, CopyStart) _uhd = (1, "4K", CopyStart.From2160p);
        private readonly (int, string, CopyStart) _lower = (2, "1080p and lower", CopyStart.Lowest);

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

        [TestCase(ReleaseSourceType.Rss)]
        [TestCase(ReleaseSourceType.InteractiveSearch)]
        public void should_replace_single_episodes_with_a_better_double_episode(ReleaseSourceType source)
        {
            var first = Import("S01E01", "1080p.WEB-DL");
            var second = Import("S01E02", "1080p.WEB-DL");
            var both = Import("S01E01E02", "1080p.BluRay", source);

            Library().Should().Equal(both);
            Bin().Should().BeEquivalentTo(first, second);
            EpisodesOf(Version(both)).Should().Equal(1, 2);
            ShouldBeConsistent();
        }

        [Test]
        public void should_not_replace_anything_when_one_of_the_episodes_is_kept()
        {
            var first = Import("S01E01", "1080p.WEB-DL");
            var second = Import("S01E02", "1080p.WEB-DL");
            _app.Editor.SetKeep(_series.Id, Version(second).RelativePath, true);

            TryImport("S01E01E02", "1080p.BluRay", ReleaseSourceType.Rss).Should().BeFalse();
            Library().Should().BeEquivalentTo(first, second);

            var both = Import("S01E01E02", "1080p.BluRay", ReleaseSourceType.InteractiveSearch);
            Library().Should().BeEquivalentTo(first, second, both);
            Bin().Should().BeEmpty();
            Version(both).IsMain.Should().BeFalse();
            ShouldBeConsistent();
        }

        [Test]
        public void should_not_replace_a_double_episode_with_one_of_its_episodes()
        {
            var both = Import("S01E01E02", "1080p.WEB-DL");

            Rejections("S01E01", "1080p.BluRay").Should().NotBeEmpty();
            TryImport("S01E01", "1080p.BluRay", ReleaseSourceType.Rss).Should().BeFalse();
            Library().Should().Equal(both);

            var single = Import("S01E01", "1080p.BluRay", ReleaseSourceType.InteractiveSearch);
            Library().Should().BeEquivalentTo(both, single);
            Version(single).IsMain.Should().BeFalse();
            Version(single).IsReplaceable.Should().BeFalse("the episode already has a replaceable file in this copy");
            ShouldBeConsistent();
        }

        [Test]
        public void should_make_single_episodes_the_main_files_when_a_person_deletes_the_double_episode()
        {
            Import("S01E01E02", "1080p.WEB-DL");
            var first = Import("S01E01", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            var second = Import("S01E02", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);

            _app.DeleteMainFile(_series);

            Library().Should().BeEquivalentTo(first, second);
            _app.GetVersions(_series).Should().OnlyContain(v => v.IsMain);
            ShouldBeConsistent();
        }

        [Test]
        public void should_not_make_a_double_episode_the_main_file_when_another_episode_has_one()
        {
            Import("S01E01", "1080p.WEB-DL");
            var second = Import("S01E02", "1080p.WEB-DL");
            var both = Import("S01E01E02", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);

            _app.DeleteMainFile(_series);

            Library().Should().BeEquivalentTo(second, both);
            Version(both).IsMain.Should().BeFalse();
            Rejections("S01E01", "2160p.BluRay").Should().NotBeEmpty();
            ShouldBeConsistent();
        }

        [Test]
        public void should_keep_versions_of_other_episodes_when_one_is_replaced()
        {
            var firstHd = Import("S01E01", "1080p.WEB-DL");
            var firstUhd = Import("S01E01", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            var secondHd = Import("S01E02", "1080p.WEB-DL");
            var secondUhd = Import("S01E02", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);

            var better = Import("S01E02", "2160p.BluRay", ReleaseSourceType.InteractiveSearch);

            Library().Should().BeEquivalentTo(firstHd, firstUhd, secondHd, better);
            Bin().Should().Equal(secondUhd);
            ShouldBeConsistent();
        }

        [Test]
        public void should_import_the_rest_of_a_season_pack_in_a_second_try()
        {
            var kept = Import("S01E02", "1080p.WEB-DL");
            _app.Editor.SetKeep(_series.Id, Version(kept).RelativePath, true);

            var pack = TestRelease.Create("1080p.BluRay", name: "Quiet.Harbour.S01");
            var folder = Path.Combine(_app.DownloadFolder, pack.Title);
            var releases = Enumerable.Range(1, 4).Select(number => TestRelease.Create("1080p.BluRay", name: $"Quiet.Harbour.S01E0{number}")).ToList();
            var paths = releases.Select(r => r.WriteTo(Path.Combine(folder, r.Title + ".mkv"))).ToList();
            var downloadId = _app.Grab(_series, pack, ReleaseSourceType.Rss);

            // The third file is not complete yet.
            File.Move(paths[2], paths[2] + ".part");
            _app.ImportExistingDownload(_series, pack, paths[0], downloadId, false);
            Library().Should().BeEquivalentTo(kept, releases[0].Content, releases[3].Content);

            File.Move(paths[2] + ".part", paths[2]);
            _app.ImportExistingDownload(_series, pack, paths[0], downloadId, false);

            Library().Should().BeEquivalentTo(kept, releases[0].Content, releases[2].Content, releases[3].Content);
            Bin().Should().BeEmpty("a file of the pack never replaces the same file");
            ShouldBeConsistent();
        }

        [Test]
        public void should_refuse_an_automatic_season_pack_when_one_episode_is_kept()
        {
            var kept = Import("S01E02", "1080p.WEB-DL");
            _app.Editor.SetKeep(_series.Id, Version(kept).RelativePath, true);

            Rejections("S01", "1080p.BluRay").Should().NotBeEmpty();
            _app.GetRejections(Release("S01", "1080p.BluRay"), true).Should().BeEmpty();
        }

        [Test]
        public void should_link_every_version_again_when_an_episode_gets_a_new_id()
        {
            var hd = Import("S01E01", "1080p.WEB-DL");
            var uhd = Import("S01E01", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            var oldId = _app.GetEpisodes(_series).First().Id;

            _app.Refresh(_series, new[] { 2, 3, 4 });
            Library().Should().BeEquivalentTo(hd, uhd);
            _app.GetVersions(_series).Should().HaveCount(2).And.OnlyContain(v => !v.IsReplaceable);

            _app.Refresh(_series, new[] { 1, 2, 3, 4 });

            _app.GetEpisodes(_series).First().Id.Should().NotBe(oldId);
            _app.GetVersions(_series).Should().HaveCount(2).And.OnlyContain(v => EpisodesOf(v).Single() == 1);
            Library().Should().BeEquivalentTo(hd, uhd);
            Rejections("S01E01", "720p.WEB-DL").Should().NotBeEmpty();
            ShouldBeConsistent();
        }

        [Test]
        public void should_not_replace_a_double_episode_while_one_of_its_episodes_is_removed()
        {
            var both = Import("S01E01E02", "1080p.WEB-DL");

            _app.Refresh(_series, new[] { 1, 3, 4 });
            TryImport("S01E01", "1080p.BluRay", ReleaseSourceType.Rss).Should().BeFalse();
            Library().Should().Equal(both);
            Assert.Throws<MultifileConflictException>(() => ToggleKeep(both));

            _app.Refresh(_series, new[] { 1, 2, 3, 4 });
            EpisodesOf(Version(both)).Should().Equal(1, 2);
            ShouldBeConsistent();
        }

        [TestCase("1080p.BluRay", false)]
        [TestCase("2160p.WEB-DL", true)]
        public void should_have_one_replaceable_file_when_a_removed_episode_returns(string quality, bool isReplaceable)
        {
            var both = Import("S01E01E02", "1080p.WEB-DL");
            _app.Refresh(_series, new[] { 2, 3, 4 });

            var picked = Import("S01E02", quality, ReleaseSourceType.InteractiveSearch);

            Version(picked).IsReplaceable.Should().Be(isReplaceable);

            if (!isReplaceable)
            {
                Assert.Throws<MultifileConflictException>(() => ToggleKeep(picked));
            }

            _app.Refresh(_series, new[] { 1, 2, 3, 4 });
            Version(both).IsReplaceable.Should().BeTrue();
            Library().Should().BeEquivalentTo(both, picked);
            ShouldBeConsistent();
        }

        [Test]
        public void should_keep_a_double_episode_and_its_episodes_that_come_into_one_copy()
        {
            SplitCopies();
            var both = Import("S01E01E02", "1080p.WEB-DL");
            var first = Import("S01E01", "720p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            var third = Import("S01E03", "720p.WEB-DL");
            _app.GetVersions(_series).Should().HaveCount(3).And.OnlyContain(v => v.IsReplaceable);

            _app.SaveCopies(_uhd, _lower);

            Version(both).IsReplaceable.Should().BeFalse();
            Version(first).IsReplaceable.Should().BeFalse();
            Version(third).IsReplaceable.Should().BeFalse("its copy has more picture sizes now");
            TryImport("S01E01E02", "1080p.BluRay", ReleaseSourceType.Rss).Should().BeFalse();
            Library().Should().BeEquivalentTo(both, first, third);
            ShouldBeConsistent();
        }

        [Test]
        public void should_leave_a_double_episode_replaceable_when_its_copy_is_split()
        {
            var hd = Import("S01E01E02", "1080p.WEB-DL");
            var uhd = Import("S01E02", "2160p.WEB-DL", ReleaseSourceType.InteractiveSearch);

            SplitCopies().BecomesKept.Should().BeEmpty();

            var better = Import("S01E01E02", "1080p.BluRay");
            Library().Should().BeEquivalentTo(better, uhd);
            Bin().Should().Equal(hd);
            ShouldBeConsistent();
        }

        [Test]
        public void should_compare_the_marks_of_a_removed_episode_when_the_list_changes()
        {
            SplitCopies();
            var both = Import("S01E01E02", "1080p.WEB-DL");
            var second = Import("S01E02", "720p.WEB-DL", ReleaseSourceType.InteractiveSearch);
            _app.Refresh(_series, new[] { 1, 3, 4 });

            _app.SaveCopies(_uhd, _lower).BecomesKept.Should().HaveCount(2);

            _app.Refresh(_series, new[] { 1, 2, 3, 4 });
            Version(both).IsReplaceable.Should().BeFalse();
            Version(second).IsReplaceable.Should().BeFalse();
            ShouldBeConsistent();
        }

        [Test]
        public void should_list_the_episodes_of_every_file_that_changes_copy()
        {
            Import("S01E01E02", "1080p.WEB-DL");
            _app.Editor.SetKeep(_series.Id, _app.GetVersions(_series).Single().RelativePath, true);
            Import("S01E03", "1080p.WEB-DL");

            var moves = SplitCopies().Moves.Select(m => (EpisodeCopyFile)m.File);

            moves.Select(f => string.Join(",", f.Episodes.Select(e => e.EpisodeNumber).Distinct().OrderBy(n => n)))
                 .Should().BeEquivalentTo("1,2", "3");
        }

        [Test]
        public void should_store_keep_while_the_episode_of_a_file_is_removed()
        {
            var content = Import("S01E01", "1080p.WEB-DL");

            _app.Refresh(_series, new[] { 2, 3, 4 });
            _app.Editor.SetKeep(_series.Id, Version(content).RelativePath, true);
            _app.Refresh(_series, new[] { 1, 2, 3, 4 });

            Version(content).IsReplaceable.Should().BeFalse();
        }

        [Test]
        public void should_block_automatic_grabs_only_for_the_season_of_an_unknown_video()
        {
            _app.AddEpisode(_series, 1, 2);
            var own = Release("S01E03", "1080p.WEB-DL");
            own.WriteTo(_app.PathOf(_series, Path.Combine("Season 01", own.Title + ".mkv")));

            Rejections("S01E01", "1080p.BluRay").Should().NotBeEmpty();
            Rejections("S02E01", "1080p.BluRay").Should().BeEmpty();
            _app.Scan(_series);
            Rejections("S01E01", "1080p.BluRay").Should().BeEmpty();
        }

        [Test]
        public void should_not_remove_the_row_of_another_file_that_has_the_id_of_an_old_file()
        {
            Import("S01E01", "1080p.WEB-DL");
            var other = Version(Import("S01E02", "1080p.WEB-DL"));

            // After a database restore, an id from a record can belong to another file.
            _app.Get<IEpisodeReconciler>().StoreReplacement(new ReplacementRecord
            {
                OwnerId = _series.Id,
                Outcome = ReplacementOutcome.Extra,
                NewFile = new MultifileFile { OwnerId = _series.Id, RelativePath = "New.mkv", Size = 1 },
                OldFiles = new List<ReplacedFile> { new ReplacedFile { RelativePath = "Old.mkv", Size = 2, OfficialFileId = other.OfficialFile.Id } }
            });

            _app.GetVersions(_series).Should().Contain(v => v.IsMain && v.RelativePath == other.RelativePath);
        }

        private CopyListChange SplitCopies()
        {
            return _app.SaveCopies(_uhd, (0, "1080p", CopyStart.From1080p), _lower);
        }

        private void ToggleKeep(string content)
        {
            var path = Version(content).RelativePath;

            _app.Editor.SetKeep(_series.Id, path, true);
            _app.Editor.SetKeep(_series.Id, path, false);
        }

        private static TestRelease Release(string episodes, string quality)
        {
            return TestRelease.Create(quality, name: "Quiet.Harbour." + episodes);
        }

        private string Import(string episodes, string quality, ReleaseSourceType source = ReleaseSourceType.Rss)
        {
            var release = Release(episodes, quality);

            _app.ImportDownload(_series, release, source).Single().Errors.Should().BeEmpty();

            return release.Content;
        }

        private bool TryImport(string episodes, string quality, ReleaseSourceType source)
        {
            return !_app.ImportDownload(_series, Release(episodes, quality), source).Single().Errors.Any();
        }

        private List<string> Rejections(string episodes, string quality)
        {
            return _app.GetRejections(Release(episodes, quality));
        }

        private EpisodeVersion Version(string content)
        {
            return _app.GetVersions(_series).Single(v => File.ReadAllText(_app.PathOf(_series, v.RelativePath)) == content);
        }

        private List<int> EpisodesOf(EpisodeVersion version)
        {
            return _app.GetEpisodes(_series).Where(e => version.Items.Contains(e.Id)).Select(e => e.EpisodeNumber).ToList();
        }

        private List<string> Library() => LibraryState.ReadVideos(_series.Path);

        private List<string> Bin() => LibraryState.ReadVideos(_app.RecycleBin);

        private void ShouldBeConsistent()
        {
            LibraryState.ShouldBeConsistent(_app, _series, "at the end");
        }
    }
}
