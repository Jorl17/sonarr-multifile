using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DryIoc;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Multifile;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;
using NzbDrone.Core.Tv.Events;
using NzbDrone.SignalR;
using NzbDrone.Test.Common;
using Sonarr.Api.V3.Series;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Changes of the path through the controllers, with and without a move of the files.</summary>
    [TestFixture]
    [NonParallelizable]
    public class MoveRequestFixture : TestBase
    {
        private static readonly string[] Titles = { "Quiet Harbour", "Second Lake", "Third Field" };

        private Mock<IBroadcastSignalRMessage> _broadcaster;
        private MultifileTestApp _app;
        private List<Series> _series;
        private Dictionary<int, List<string>> _contents;
        private string _secondLibrary;

        [SetUp]
        public void SetUp()
        {
            _broadcaster = new Mock<IBroadcastSignalRMessage>();
            _broadcaster.Setup(b => b.IsConnected).Returns(true);
            _app = CreateApp();
            _secondLibrary = Directory.CreateDirectory(Path.Combine(TempFolder, "second-library")).FullName;

            var profile = _app.Configure();
            _app.Get<IRootFolderRepository>().Insert(new RootFolder { Path = _secondLibrary });
            _series = Titles.Select(title => _app.AddSeries(profile, title)).ToList();

            foreach (var series in _series)
            {
                _app.ImportDownload(series, TestRelease.Create("1080p.WEB-DL", name: series.Title.Replace(' ', '.') + ".S01E01"), ReleaseSourceType.Rss);
            }

            _contents = _series.ToDictionary(m => m.Id, m => LibraryState.ReadVideos(m.Path));
            _contents.Values.Should().OnlyContain(c => c.Count == 1);
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
            ExceptionVerification.IgnoreErrors();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_find_every_file_when_the_app_ends_during_a_bulk_move()
        {
            var command = RequestBulkMove();
            var faults = new FaultInjector();
            _app.Dispose();
            _app = CreateApp(faults);

            // Each move saves two steps, so this is the second series.
            faults.EndAtCall(nameof(IMultifileStateRepository.SaveFolderMove), 4);
            faults.IsActive = true;
            Execute(command);
            faults.IsActive = false;
            _app.Dispose();
            _app = CreateApp();

            FilesShouldBeAtTheirPaths();
            _app.GetSeries(_series[0].Id).Path.Should().StartWith(_secondLibrary);
            _app.GetSeries(_series[1].Id).Path.Should().Be(_series[1].Path);
            _app.GetSeries(_series[2].Id).Path.Should().Be(_series[2].Path);
        }

        [Test]
        public void should_move_the_other_series_when_one_was_removed()
        {
            var command = RequestBulkMove();
            _app.RemoveOwner(_series[1], false);

            Execute(command);

            FilesShouldBeAtTheirPaths();
            _app.GetOwners().Should().OnlyContain(m => m.Path.StartsWith(_secondLibrary));
        }

        [Test]
        public void should_move_the_other_series_when_one_is_refused()
        {
            var refused = _series[1];
            var video = _app.GetVersions(refused).Single().RelativePath;
            var foreign = TestRelease.Create("1080p.HDTV", "FOREIGN").WriteTo(Path.Combine(_secondLibrary, Path.GetFileName(refused.Path), video));

            Execute(RequestBulkMove());

            FilesShouldBeAtTheirPaths();
            File.Exists(foreign).Should().BeTrue();
            _app.GetSeries(refused.Id).Path.Should().Be(refused.Path);
            _app.GetOwners().Where(m => m.Id != refused.Id).Should().OnlyContain(m => m.Path.StartsWith(_secondLibrary));
        }

        [Test]
        public void should_scan_a_series_that_waits_for_its_move()
        {
            var command = RequestBulkMove();

            _app.Scan(_series[2]);
            Execute(command);

            FilesShouldBeAtTheirPaths();
            _app.GetVersions(_series[2]).Should().OnlyContain(v => v.IsReplaceable);
        }

        [Test]
        public void should_send_the_new_path_when_the_files_of_one_series_are_moved()
        {
            var series = _series[0];
            var newPath = Path.Combine(_secondLibrary, "New name");
            var resource = ReadResource(series);
            resource.Path = newPath;
            resource.Monitored = false;

            Get<SeriesController>().UpdateSeries(resource, true);

            ReadResource(series).Path.Should().Be(series.Path);
            ReadResource(series).Monitored.Should().BeFalse();

            var command = FindCommand<MoveSeriesCommand>();
            _app.Get<IExecute<MoveSeriesCommand>>().Execute(command);
            Get<SeriesController>().Handle(new SeriesMovedEvent(series, series.Path, newPath));

            ReadResource(series).Path.Should().Be(newPath);
            FilesShouldBeAtTheirPaths();
            _broadcaster.Verify(b => b.BroadcastMessage(It.Is<SignalRMessage>(m => m.Action == ModelAction.Updated)), Times.AtLeastOnce());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_save_a_path_that_a_person_changes_without_moving_the_files(bool isEditor)
        {
            var series = _series[0];
            var newPath = Path.Combine(_secondLibrary, Path.GetFileName(series.Path));
            Directory.Move(series.Path, newPath);

            ChangePath(series, newPath, isEditor);

            _app.GetSeries(series.Id).Path.Should().Be(newPath);
            _app.Get<IManageCommandQueue>().All().Should().BeEmpty();
            FilesShouldBeAtTheirPaths();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_refuse_a_new_path_while_another_thread_works_on_the_series(bool isEditor)
        {
            var series = _series[0];
            using var isLocked = new ManualResetEventSlim();
            using var isDone = new ManualResetEventSlim();
            var other = new Thread(() =>
            {
                using (_app.Get<IOwnerLocks>().Enter(series.Id))
                {
                    isLocked.Set();
                    isDone.Wait();
                }
            });

            other.Start();
            isLocked.Wait();

            Assert.Throws<MultifileConflictException>(() => ChangePath(series, Path.Combine(_secondLibrary, Path.GetFileName(series.Path)), isEditor));

            isDone.Set();
            other.Join();
            _app.GetSeries(series.Id).Path.Should().Be(series.Path);
        }

        [Test]
        public void should_save_the_new_path_of_a_series_without_files()
        {
            var series = _app.AddSeries(_app.Get<IQualityProfileRepository>().All().First(), "Empty Room");

            Get<SeriesEditorController>().SaveAll(new SeriesEditorResource { SeriesIds = new List<int> { series.Id }, RootFolderPath = _secondLibrary, MoveFiles = true });
            Execute(FindCommand<BulkMoveSeriesCommand>());

            _app.GetSeries(series.Id).Path.Should().StartWith(_secondLibrary);
        }

        /// <summary>The app calculates the tags after it loaded the series and before it saves them.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void should_keep_a_path_that_changes_while_the_editor_saves(bool isMove)
        {
            var newPath = Path.Combine(_app.LibraryFolder, "Another folder");
            var profileId = _app.Get<IQualityProfileRepository>().All().First().Id;
            var isMoved = false;

            void MoveFirst()
            {
                if (!isMoved)
                {
                    isMoved = true;
                    Get<IExecute<MoveSeriesCommand>>().Execute(new MoveSeriesCommand { SeriesId = _series[0].Id, SourcePath = _series[0].Path, DestinationPath = newPath });
                }
            }

            _app.Dispose();
            _app = CreateApp(whenTagsAreCalculated: MoveFirst);

            Get<SeriesEditorController>().SaveAll(new SeriesEditorResource { SeriesIds = _series.Select(s => s.Id).ToList(), QualityProfileId = profileId, RootFolderPath = isMove ? _secondLibrary : null, MoveFiles = isMove });

            isMoved.Should().BeTrue();
            _app.GetSeries(_series[0].Id).Path.Should().Be(newPath);
            FilesShouldBeAtTheirPaths();
        }

        private MultifileTestApp CreateApp(FaultInjector faults = null, Action whenTagsAreCalculated = null)
        {
            return new MultifileTestApp(TempFolder, faults, replaceServices: container =>
            {
                container.RegisterInstance(_broadcaster.Object);
                container.Register<SeriesController>(Reuse.Singleton);
                container.Register<SeriesEditorController>(Reuse.Singleton);

                if (whenTagsAreCalculated != null)
                {
                    var tagging = new Mock<IAutoTaggingService>();
                    tagging.Setup(t => t.GetTagChanges(It.IsAny<Series>())).Returns<Series>(series =>
                    {
                        // The service does this when there is an automatic tag.
                        series.RootFolderPath = Path.GetDirectoryName(series.Path);
                        whenTagsAreCalculated();

                        return new AutoTaggingChanges();
                    });
                    container.RegisterInstance(tagging.Object, IfAlreadyRegistered.Replace);
                }
            });
        }

        private T Get<T>()
        {
            return _app.Get<T>();
        }

        private BulkMoveSeriesCommand RequestBulkMove()
        {
            Get<SeriesEditorController>().SaveAll(new SeriesEditorResource { SeriesIds = _series.Select(m => m.Id).ToList(), RootFolderPath = _secondLibrary, MoveFiles = true });

            _app.GetOwners().Select(m => m.Path).Should().Equal(_series.Select(m => m.Path), "the files are still there");

            return FindCommand<BulkMoveSeriesCommand>();
        }

        private T FindCommand<T>()
            where T : Command
        {
            return (T)_app.Get<IManageCommandQueue>().All().Single(c => c.Body is T).Body;
        }

        private void Execute(BulkMoveSeriesCommand command)
        {
            _app.Get<IExecute<BulkMoveSeriesCommand>>().Execute(command);
        }

        private SeriesResource ReadResource(Series series)
        {
            return _app.GetSeries(series.Id).ToResource();
        }

        private void ChangePath(Series series, string newPath, bool isEditor)
        {
            if (isEditor)
            {
                Get<SeriesEditorController>().SaveAll(new SeriesEditorResource { SeriesIds = new List<int> { series.Id }, RootFolderPath = Path.GetDirectoryName(newPath) });
                return;
            }

            var resource = ReadResource(series);
            resource.Path = newPath;
            Get<SeriesController>().UpdateSeries(resource);
        }

        private void FilesShouldBeAtTheirPaths()
        {
            foreach (var series in _app.GetOwners())
            {
                LibraryState.ReadVideos(series.Path).Should().BeEquivalentTo(_contents[series.Id]);
                LibraryState.ShouldBeConsistent(_app, series, "after the request");
            }
        }
    }
}
