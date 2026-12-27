using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Finds out whether the disk of a library folder is mounted. When it is not, the
    /// folder usually still exists and is empty. We compare it with the files in the
    /// database, so we do not have to write a file into the library.
    /// </summary>
    public interface ISeriesLibraryFolders
    {
        /// <summary>Throw OwnerNotReadyException when the disk of the series is not mounted.</summary>
        void EnsureAvailable(Series series);

        /// <summary>Do the same for a folder of the series that is not the saved path, for example during a move.</summary>
        void EnsureAvailable(Series series, string seriesPath);

        /// <summary>
        /// Return whether the library folder of a path is mounted. Use this for the new path
        /// of a series, where its files are not there yet, and for a series that was removed.
        /// </summary>
        bool CanReceive(Series series, string destinationPath);
    }

    public class SeriesLibraryFolders : ISeriesLibraryFolders
    {
        private enum KnownFiles
        {
            None,
            Found,
            OnlyMissingOfThisSeries,
            Missing
        }

        private readonly IRootFolderService _rootFolderService;
        private readonly ISeriesRepository _seriesRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IVersionFiles _versionFiles;

        // One file per library folder that existed at the last check, to avoid
        // reading every row for each series of a scan.
        private readonly ConcurrentDictionary<string, string> _lastFoundFiles = new ();

        public SeriesLibraryFolders(IRootFolderService rootFolderService,
                                   ISeriesRepository seriesRepository,
                                   IMediaFileRepository mediaFileRepository,
                                   IMultifileFileRepository multifileFileRepository,
                                   IVersionFiles versionFiles)
        {
            _rootFolderService = rootFolderService;
            _seriesRepository = seriesRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _versionFiles = versionFiles;
        }

        public void EnsureAvailable(Series series)
        {
            EnsureAvailable(series, series.Path);
        }

        public void EnsureAvailable(Series series, string seriesPath)
        {
            var root = _rootFolderService.GetBestRootFolderPath(seriesPath);

            var isAvailable = _versionFiles.FolderExists(root) && FindKnownFiles(root, series.Id) switch
            {
                KnownFiles.OnlyMissingOfThisSeries => _versionFiles.FolderExists(seriesPath),
                KnownFiles.Missing => false,
                _ => true
            };

            if (!isAvailable)
            {
                throw new OwnerNotReadyException(
                    $"None of the known files is in the library folder '{root}'. Is its disk mounted, and are the files at this path? " +
                    "If the files have new names, remove every series in this folder without deleting the files. " +
                    "Then add them again from the same folders with Library Import, not with Add New");
            }
        }

        public bool CanReceive(Series series, string destinationPath)
        {
            var root = _rootFolderService.GetBestRootFolderPath(destinationPath);

            // The saved file can be from a removed series, and an old file below the mount can have the same name.
            if (_lastFoundFiles.TryGetValue(root, out var lastFoundFile) && destinationPath.IsParentPath(lastFoundFile))
            {
                _lastFoundFiles.TryRemove(root, out _);
            }

            return _versionFiles.FolderExists(root) && FindKnownFiles(root, series.Id) != KnownFiles.Missing;
        }

        private KnownFiles FindKnownFiles(string root, int seriesId)
        {
            if (_lastFoundFiles.TryGetValue(root, out var lastFoundFile) && _versionFiles.EntryExists(lastFoundFile))
            {
                return KnownFiles.Found;
            }

            var seriesPaths = _seriesRepository.AllSeriesPaths().Where(m => root.IsParentPath(m.Value)).ToDictionary(m => m.Key, m => m.Value);

            var files = _mediaFileRepository.All().Select(f => (f.SeriesId, f.RelativePath))
                .Concat(_multifileFileRepository.All().Select(f => (SeriesId: f.OwnerId, f.RelativePath)))
                .Where(f => seriesPaths.ContainsKey(f.SeriesId))
                .Select(f => (f.SeriesId, Path: Path.Combine(seriesPaths[f.SeriesId], f.RelativePath)))
                .ToList();

            var found = files.FirstOrDefault(f => _versionFiles.EntryExists(f.Path));

            if (found.Path != null)
            {
                _lastFoundFiles[root] = found.Path;
                return KnownFiles.Found;
            }

            if (files.Count == 0)
            {
                return KnownFiles.None;
            }

            return files.All(f => f.SeriesId == seriesId) ? KnownFiles.OnlyMissingOfThisSeries : KnownFiles.Missing;
        }
    }
}
