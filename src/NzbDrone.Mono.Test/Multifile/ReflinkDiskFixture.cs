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
    /// On btrfs and ZFS, a move to another folder first tries a rename and then a
    /// reflink. In most tests we only pretend to be on such a disk, so they run on every disk.
    /// </summary>
    [TestFixture]
    [Platform("Linux")]
    public class ReflinkDiskFixture : TestBase
    {
        private string _source;
        private string _destination;
        private ReflinkDisk _disk;
        private DiskTransferService _transfer;

        [SetUp]
        public void SetUp()
        {
            _source = Path.Combine(TempFolder, "first", "video.mkv");
            _destination = Path.Combine(TempFolder, "second", "deeper", "video.mkv");
            Directory.CreateDirectory(Path.GetDirectoryName(_source));
            Directory.CreateDirectory(Path.GetDirectoryName(_destination));
            File.WriteAllText(_source, "source");
            UseDisk("btrfs");
        }

        [TestCase("btrfs")]
        [TestCase("zfs")]
        public void should_not_replace_a_file_that_appears_before_the_rename(string format)
        {
            UseDisk(format);
            _disk.BeforeRename = () => File.WriteAllText(_destination, "other");

            Assert.Throws<FileAlreadyExistsException>(() => _transfer.TransferFile(_source, _destination, TransferMode.Move));

            File.ReadAllText(_source).Should().Be("source");
            File.ReadAllText(_destination).Should().Be("other");
        }

        [Test]
        public void should_not_empty_or_delete_a_file_that_appears_before_the_reflink()
        {
            _disk.CanRename = false;
            _disk.BeforeReflink = () => File.WriteAllText(_destination, "other");

            Assert.Throws<FileAlreadyExistsException>(() => _transfer.TransferFile(_source, _destination, TransferMode.Move));

            File.ReadAllText(_source).Should().Be("source");
            File.ReadAllText(_destination).Should().Be("other");
        }

        [Test]
        public void should_remove_its_own_file_when_the_reflink_fails()
        {
            var folder = Path.GetDirectoryName(_source);

            new SupportedRefLink().TryCreateRefLink(folder, _destination).Should().BeFalse();

            File.Exists(_destination).Should().BeFalse();
        }

        [Test]
        public void should_find_the_target_of_a_relative_link_after_a_move_to_a_deeper_folder()
        {
            var target = Path.Combine(TempFolder, "elsewhere", "target.mkv");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Move(_source, target);
            File.CreateSymbolicLink(_source, Path.GetRelativePath(Path.GetDirectoryName(_source), target));

            _transfer.TransferFile(_source, _destination, TransferMode.Move);

            File.Exists(_source).Should().BeFalse();
            new FileInfo(_destination).LinkTarget.Should().NotBeNull();
            File.ReadAllText(_destination).Should().Be("source");
        }

        [TestCase(TransferMode.Move)]
        [TestCase(TransferMode.Copy)]
        public void should_overwrite_when_the_caller_asks_for_it(TransferMode mode)
        {
            File.WriteAllText(_destination, "longer old content");

            _transfer.TransferFile(_source, _destination, mode, true);

            File.ReadAllText(_destination).Should().Be("source");
            File.Exists(_source).Should().Be(mode == TransferMode.Copy);
        }

        [Test]
        public void should_copy_with_a_reflink_on_a_disk_that_supports_it()
        {
            if (!new SupportedRefLink().TryCreateRefLink(_source, _destination))
            {
                Assert.Ignore("The disk of the test folder does not support reflinks, so a real reflink was not tested");
            }

            File.ReadAllText(_destination).Should().Be("source");
            File.ReadAllText(_source).Should().Be("source");
        }

        private void UseDisk(string format)
        {
            _disk = new ReflinkDisk(format, TempFolder);
            _transfer = new DiskTransferService(_disk, LogManager.GetCurrentClassLogger());
        }

        /// <summary>The number of the system call for a reflink is the same on x86-64 and ARM64.</summary>
        private class SupportedRefLink : RefLinkCreator
        {
            public SupportedRefLink()
                : base(LogManager.GetCurrentClassLogger())
            {
            }

            protected override bool IsSupported => true;
        }

        private class ReflinkDisk : DiskProvider
        {
            private readonly IMount _mount;

            public ReflinkDisk(string format, string rootFolder)
                : base(null, new SymbolicLinkResolver(LogManager.GetCurrentClassLogger()), new SupportedRefLink(), new UnixExclusiveRename(), LogManager.GetCurrentClassLogger())
            {
                _mount = Moq.Mock.Of<IMount>(m => m.DriveFormat == format && m.RootDirectory == rootFolder);
            }

            public bool CanRename { get; set; } = true;
            public Action BeforeRename { get; set; }
            public Action BeforeReflink { get; set; }

            public override IMount GetMount(string path) => _mount;

            public override bool TryRenameFile(string source, string destination)
            {
                BeforeRename?.Invoke();

                return CanRename && base.TryRenameFile(source, destination);
            }

            public override bool TryCreateRefLink(string source, string destination)
            {
                BeforeReflink?.Invoke();

                return base.TryCreateRefLink(source, destination);
            }
        }
    }
}
