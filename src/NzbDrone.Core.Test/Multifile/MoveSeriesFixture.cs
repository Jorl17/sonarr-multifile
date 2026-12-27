using System;
using System.IO;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Multifile
{
    [TestFixture]
    public class MoveSeriesFixture : CoreTest<MoveSeriesService>
    {
        private MoveSeriesCommand _command;
        private Mock<IDisposable> _folderMove;

        [SetUp]
        public void SetUp()
        {
            _command = new MoveSeriesCommand
            {
                SeriesId = 1,
                SourcePath = @"C:\Test\TV\quiet harbour".AsOsAgnostic(),
                DestinationPath = @"C:\Test\TV\Quiet Harbour".AsOsAgnostic()
            };
            _folderMove = new Mock<IDisposable>();

            Mocker.GetMock<ISeriesService>().Setup(s => s.GetSeries(1)).Returns(new Series { Id = 1, Path = _command.SourcePath });
            Mocker.GetMock<IDiskProvider>().Setup(d => d.FolderExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<ISeriesFolderMoves>().Setup(m => m.Start(It.IsAny<Series>(), _command.SourcePath, _command.DestinationPath)).Returns(_folderMove.Object);
        }

        [Test]
        public void should_not_restore_the_old_path_when_the_files_are_at_the_destination()
        {
            _folderMove.Setup(m => m.Dispose()).Throws(new IOException());

            Subject.Execute(_command);

            Mocker.GetMock<ISeriesService>().Verify(s => s.UpdateSeries(It.IsAny<Series>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
            ExceptionVerification.ExpectedErrors(1);
        }
    }
}
