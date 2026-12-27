using System;
using System.IO;
using FluentAssertions;
using NLog;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Mono.Disk;
using NzbDrone.Mono.Multifile;
using NzbDrone.Test.Common;

namespace NzbDrone.Mono.Test.Multifile
{
    /// <summary>
    /// Some disks, for example network disks and combined disks, do not support a rename
    /// that refuses an existing name. We must then use a normal rename to a free name.
    /// </summary>
    [TestFixture]
    [Platform(Exclude = "Win")]
    public class UnsupportedRenameFixture : TestBase
    {
        private string _source;
        private string _destination;

        [SetUp]
        public void SetUp()
        {
            Directory.CreateDirectory(TempFolder);
            _source = Path.Combine(TempFolder, "source.mkv");
            _destination = Path.Combine(TempFolder, "destination.mkv");
            File.WriteAllText(_source, "source");
        }

        [TestCase(22, TestName = "EINVAL")]
        [TestCase(38, TestName = "ENOSYS on Linux")]
        [TestCase(78, TestName = "ENOSYS on macOS")]
        [TestCase(95, TestName = "EOPNOTSUPP on Linux")]
        [TestCase(102, TestName = "EOPNOTSUPP on macOS")]
        [TestCase(45, TestName = "ENOTSUP on macOS")]
        public void should_use_a_normal_rename_to_a_free_name(int error)
        {
            var rename = new RenameWithError(error);
            var disk = new DiskProvider(null, null, null, rename, LogManager.GetCurrentClassLogger());

            rename.TryRename(_source, _destination).Should().BeNull();
            disk.MoveFile(_source, _destination);

            File.Exists(_source).Should().BeFalse();
            File.ReadAllText(_destination).Should().Be("source");

            // The other file appears after our first check.
            File.WriteAllText(_source, "second");
            File.Delete(_destination);
            rename.BeforeAnswer = () => File.WriteAllText(_destination, "other");

            Assert.Throws<FileAlreadyExistsException>(() => disk.MoveFile(_source, _destination));
            File.ReadAllText(_source).Should().Be("second");
            File.ReadAllText(_destination).Should().Be("other");
        }

        private class RenameWithError : UnixExclusiveRename
        {
            private readonly int _error;

            public RenameWithError(int error)
            {
                _error = error;
            }

            public Action BeforeAnswer { get; set; }

            protected override (long Result, int Error)? Rename(string source, string destination)
            {
                BeforeAnswer?.Invoke();

                return (-1, _error);
            }
        }
    }
}
