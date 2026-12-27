using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>
    /// The first start on the database of the official build. That database has one
    /// row for each series, and the folders contain more copies.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ExistingLibraryFixture : TestBase
    {
        private const int UhdCopy = 1;
        private const int HdCopy = 2;

        private const string Unreadable = "DVDRip";

        private Series _uhdAndHd;
        private Series _twoUhd;
        private Series _unreadable;
        private Series _single;

        [SetUp]
        public void SetUp()
        {
            using (var app = new MultifileTestApp(TempFolder))
            {
                var profile = app.Configure();

                _uhdAndHd = AddSeries(app, profile, "Quiet Harbour", "1080p.BluRay", "2160p.WEB-DL");
                _twoUhd = AddSeries(app, profile, "Paper Lanterns", "2160p.BluRay", "2160p.WEB-DL");
                _unreadable = AddSeries(app, profile, "Slow River", "1080p.BluRay", Unreadable);
                _single = AddSeries(app, profile, "Red Umbrella", "720p.WEB-DL");

                app.Get<IMultifileFileRepository>().Purge();
            }

            File.Delete(Path.Combine(TempFolder, "config", "multifile.id"));
            Environment.SetEnvironmentVariable(MultifileDatabaseSetup.AdoptVariable, "true");
        }

        [TearDown]
        public void TearDown()
        {
            Environment.SetEnvironmentVariable(MultifileDatabaseSetup.AdoptVariable, null);
        }

        [Test]
        public void should_queue_the_first_scan_once()
        {
            using var app = new MultifileTestApp(TempFolder);
            var services = new Mock<IServiceFactory>();

            // The command queue reads the stored commands during the same event.
            services.Setup(s => s.BuildAll<IHandle<ApplicationStartedEvent>>()).Returns(new IHandle<ApplicationStartedEvent>[]
            {
                app.Get<IEnumerable<IHandle<ApplicationStartedEvent>>>().OfType<SeriesFirstScanService>().Single(),
                (IHandle<ApplicationStartedEvent>)app.Get<IManageCommandQueue>()
            });

            new EventAggregator(TestLogger, services.Object).PublishEvent(new ApplicationStartedEvent());

            app.Get<IManageCommandQueue>().All().Count(c => c.Name == new FirstScanCommand().Name).Should().Be(1);
        }

        [Test]
        public void should_keep_every_file_and_measure_its_copy()
        {
            using var app = new MultifileTestApp(TempFolder);

            RunFirstScan(app);

            CopiesOf(app, _uhdAndHd).Should().BeEquivalentTo(new int?[] { HdCopy, UhdCopy });
            CopiesOf(app, _twoUhd).Should().BeEquivalentTo(new int?[] { UhdCopy, UhdCopy });
            CopiesOf(app, _unreadable).Should().BeEquivalentTo(new int?[] { HdCopy, null });
            CopiesOf(app, _single).Should().BeEquivalentTo(new int?[] { HdCopy });

            foreach (var series in new[] { _uhdAndHd, _twoUhd, _unreadable, _single })
            {
                app.GetVersions(series).Should().OnlyContain(v => !v.IsReplaceable);
                LibraryState.ShouldBeConsistent(app, series, "after the first scan");
            }
        }

        [Test]
        public void should_not_change_any_file()
        {
            var before = ReadFiles();

            using (var app = new MultifileTestApp(TempFolder))
            {
                RunFirstScan(app);
            }

            ReadFiles().Should().Equal(before);
        }

        [Test]
        public void should_refuse_automatic_grabs_until_the_scan_has_finished()
        {
            using var app = new MultifileTestApp(TempFolder);
            app.AddSeries(app.GetSeries(_single.Id).QualityProfile, "Blue Staircase");

            GetRejections(app).Should().Contain(r => r.Contains("not scanned yet"));
            RunFirstScan(app);
            GetRejections(app).Should().BeEmpty();
        }

        [Test]
        public void should_continue_after_a_restart()
        {
            using (var app = new MultifileTestApp(TempFolder))
            {
                // The process ends during the scan of the second series.
                app.Get<IFirstScan>().Start(_uhdAndHd.Id);
                app.Scan(_uhdAndHd);
                app.Get<IFirstScan>().Start(_twoUhd.Id);
            }

            using (var app = new MultifileTestApp(TempFolder))
            {
                app.Get<IFirstScan>().GetState().LastOwnerId.Should().Be(_twoUhd.Id);
                app.GetVersions(_twoUhd).Should().HaveCount(1);

                RunFirstScan(app);

                app.Get<IFirstScan>().GetState().Should().BeNull();
                app.GetVersions(_uhdAndHd).Should().HaveCount(2);
                app.GetVersions(_twoUhd).Should().HaveCount(2);
                app.GetVersions(_unreadable).Should().HaveCount(2);
            }
        }

        [Test]
        public void should_wait_only_for_the_series_on_a_missing_disk_after_the_scan()
        {
            using var app = new MultifileTestApp(TempFolder);
            var hidden = app.LibraryFolder + "-hidden";
            var empty = app.AddSeries(app.GetSeries(_single.Id).QualityProfile, "Blue Staircase");

            Directory.Move(app.LibraryFolder, hidden);
            RunFirstScan(app);
            GetRejections(app).Should().Contain(r => r.Contains("not scanned yet"));
            app.GetVersions(_uhdAndHd).Should().HaveCount(1);

            Directory.Move(hidden, app.LibraryFolder);
            app.Scan(_uhdAndHd);
            app.Scan(empty);

            app.GetVersions(_uhdAndHd).Should().HaveCount(2);
            GetRejections(app).Should().BeEmpty();
            app.Get<IFirstScan>().BlocksAutomaticGrab(_twoUhd.Id).Should().BeTrue();
        }

        [Test]
        public void should_queue_the_scan_at_startup_only_when_it_is_open()
        {
            using var app = new MultifileTestApp(TempFolder);

            app.Publish<SeriesFirstScanService, ApplicationStartedEvent>(new ApplicationStartedEvent());
            app.Get<IManageCommandQueue>().All().Count(c => c.Name == "FirstScan").Should().Be(1);

            RunFirstScan(app);
            app.Get<IFirstScan>().GetState().Should().BeNull();
        }

        private static Series AddSeries(MultifileTestApp app, QualityProfile profile, string title, params string[] versions)
        {
            var series = app.AddSeries(profile, title);
            var name = $"{title.Replace(' ', '.')}.S01E01";
            var releases = versions.Select(v => v == Unreadable ? TestRelease.CreateUnreadable(v, name) : TestRelease.Create(v, name: name)).ToList();

            app.ImportDownload(series, releases[0], ReleaseSourceType.Rss).Single().Errors.Should().BeEmpty();

            foreach (var release in releases.Skip(1))
            {
                release.WriteTo(app.PathOf(series, release.Title + ".mkv"));
            }

            return series;
        }

        private static void RunFirstScan(MultifileTestApp app)
        {
            app.Get<IExecute<FirstScanCommand>>().Execute(new FirstScanCommand());
        }

        private static List<int?> CopiesOf(MultifileTestApp app, Series series)
        {
            return app.GetVersions(series).Select(v => v.CopyId).ToList();
        }

        private static List<string> GetRejections(MultifileTestApp app)
        {
            return app.GetRejections(TestRelease.Create("1080p.BluRay", name: "Blue.Staircase.S01E01"));
        }

        private Dictionary<string, string> ReadFiles()
        {
            return Directory.GetFiles(Path.Combine(TempFolder, "library"), "*", SearchOption.AllDirectories)
                .OrderBy(p => p)
                .ToDictionary(path => path, path => $"{File.GetLastWriteTimeUtc(path):O} {File.ReadAllText(path)}");
        }
    }
}
