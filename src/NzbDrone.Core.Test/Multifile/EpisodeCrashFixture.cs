using System.IO;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>End the process before and after every change while one file replaces the files of two episodes.</summary>
    [TestFixture]
    [NonParallelizable]
    public class EpisodeCrashFixture : TestBase
    {
        private const int MaximumCalls = 200;

        private string _appFolder;
        private string _preparedFolder;
        private TestRelease[] _singles;
        private TestRelease _uhd;
        private TestRelease _better;
        private Series _series;

        [SetUp]
        public void SetUp()
        {
            _appFolder = Path.Combine(TempFolder, "app");
            _preparedFolder = Path.Combine(TempFolder, "prepared");
            _singles = new[] { TestRelease.Create("1080p.WEB-DL"), TestRelease.Create("1080p.WEB-DL", name: "Quiet.Harbour.S01E02") };
            _uhd = TestRelease.Create("2160p.WEB-DL");
            _better = TestRelease.Create("1080p.BluRay", "NEW", "Quiet.Harbour.S01E01E02");
        }

        [TestCase(FaultMoment.BeforeCall)]
        [TestCase(FaultMoment.AfterCall)]
        public void should_replace_both_single_episodes_or_none_of_them(FaultMoment moment)
        {
            Prepare();

            for (var call = 1; call < MaximumCalls; call++)
            {
                if (!ReplaceWithCrash(call, moment))
                {
                    call.Should().BeGreaterThan(10);
                    return;
                }
            }

            Assert.Fail("The import never finished");
        }

        /// <summary>Return false when the import finished before the call with this number.</summary>
        private bool ReplaceWithCrash(int call, FaultMoment moment)
        {
            var faults = new FaultInjector(call, moment);

            TestFolders.Restore(_preparedFolder, _appFolder);
            ImportUntilCrash(faults);

            using var app = new MultifileTestApp(_appFolder);
            var because = $"after a crash at {faults.FailedCall}";
            var library = LibraryState.ReadVideos(_series.Path);
            var recycled = LibraryState.ReadVideos(app.RecycleBin);
            var isReplaced = library.Contains(_better.Content);

            library.Should().Contain(_uhd.Content, because);
            (isReplaced ? recycled : library).Should().Contain(_singles.Select(s => s.Content), because);
            library.Concat(LibraryState.ReadVideos(app.DownloadFolder)).Should().Contain(_better.Content, because);
            LibraryState.ShouldBeConsistent(app, _series, because);
            (isReplaced || faults.HasFailed).Should().BeTrue("an import without a crash replaces the files");

            return faults.HasFailed;
        }

        private void Prepare()
        {
            using (var app = new MultifileTestApp(_appFolder))
            {
                _series = app.AddSeries(app.Configure());

                foreach (var single in _singles)
                {
                    app.ImportDownload(_series, single, ReleaseSourceType.Rss);
                }

                app.ImportDownload(_series, _uhd, ReleaseSourceType.InteractiveSearch);
                app.GetVersions(_series).Should().HaveCount(3);
            }

            TestFolders.Copy(_appFolder, _preparedFolder);
        }

        private void ImportUntilCrash(FaultInjector faults)
        {
            using var app = new MultifileTestApp(_appFolder, faults);
            var downloadId = app.Grab(_series, _better, ReleaseSourceType.InteractiveSearch);
            var path = _better.CreateIn(app.DownloadFolder);

            faults.IsActive = true;

            try
            {
                app.ImportExistingDownload(_series, _better, path, downloadId);
            }
            catch (ProcessEndedException)
            {
                // The next app finishes or undoes the import.
            }
        }
    }
}
