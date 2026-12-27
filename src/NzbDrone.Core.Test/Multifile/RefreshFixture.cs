using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.AutoTagging.Specifications;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>The folder of a series moves while a refresh waits for the data from the internet.</summary>
    [TestFixture]
    [NonParallelizable]
    public class RefreshFixture : TestBase
    {
        private Dictionary<int, Action> _requests;
        private MultifileTestApp _app;
        private Series _first;
        private Series _second;
        private string _newPath;

        [SetUp]
        public void SetUp()
        {
            _requests = new Dictionary<int, Action>();
            _app = new MultifileTestApp(TempFolder, replaceServices: container =>
            {
                var info = new Mock<IProvideSeriesInfo>();
                info.Setup(i => i.GetSeriesInfo(It.IsAny<int>())).Returns<int>(GetSeriesInfo);
                container.RegisterInstance(info.Object, IfAlreadyRegistered.Replace);
            });

            var profile = _app.Configure();
            _first = _app.AddSeries(profile, "First Lake");
            _second = _app.AddSeries(profile, "Second Lake");
            _newPath = Path.Combine(_app.LibraryFolder, "Another folder");
            _app.ImportDownload(_first, TestRelease.Create("1080p.WEB-DL", name: "First.Lake.S01E01"), ReleaseSourceType.Rss);
            _app.ImportDownload(_second, TestRelease.Create("1080p.WEB-DL", name: "Second.Lake.S01E01"), ReleaseSourceType.Rss);
        }

        [TearDown]
        public void TearDown()
        {
            _app.Dispose();
            ExceptionVerification.IgnoreErrors();
            ExceptionVerification.IgnoreWarns();
        }

        [Test]
        public void should_keep_the_new_path_when_the_folder_moves_during_the_request()
        {
            _requests[_second.TvdbId] = Move;

            Refresh(_second.Id);

            ShouldHaveMoved();
        }

        [Test]
        public void should_keep_the_new_path_when_the_tags_of_all_series_change()
        {
            _app.Get<IAutoTaggingService>().Insert(new AutoTag
            {
                Name = "Monitored",
                Tags = new HashSet<int> { 7 },
                Specifications = new List<IAutoTaggingSpecification> { new MonitoredSpecification { Name = "Monitored" } }
            });
            _requests[_first.TvdbId] = Move;

            Refresh();

            _app.GetSeries(_second.Id).Tags.Should().BeEquivalentTo(new[] { 7 });
            ShouldHaveMoved();
        }

        [Test]
        public void should_correct_the_spelling_of_the_path()
        {
            var series = _app.GetSeries(_second.Id);
            series.Path = Path.Combine(_app.LibraryFolder, "Other", "..", Path.GetFileName(_second.Path));
            _app.Get<ISeriesService>().UpdatePath(series);

            Refresh(_second.Id);

            _app.GetSeries(_second.Id).Path.Should().Be(_second.Path);
        }

        private Tuple<Series, List<Episode>> GetSeriesInfo(int tvdbId)
        {
            if (_requests.Remove(tvdbId, out var request))
            {
                request();
            }

            var series = _app.Get<ISeriesService>().FindByTvdbId(tvdbId);

            return Tuple.Create(series, _app.GetEpisodes(series));
        }

        private void Refresh(params int[] seriesIds)
        {
            _app.Get<IExecute<RefreshSeriesCommand>>().Execute(new RefreshSeriesCommand(seriesIds.ToList()) { Trigger = CommandTrigger.Manual });
            _app.WaitUntilIdle();
        }

        private void Move()
        {
            _app.MoveOwner(_second, _newPath);
        }

        private void ShouldHaveMoved()
        {
            var moved = _app.GetSeries(_second.Id);

            moved.Path.Should().Be(_newPath);
            LibraryState.ReadVideos(_newPath).Should().ContainSingle();
            _app.Scan(moved);
            _app.GetVersions(moved).Single().IsReplaceable.Should().BeTrue();
            LibraryState.ShouldBeConsistent(_app, moved, "after the refresh");
        }
    }
}
