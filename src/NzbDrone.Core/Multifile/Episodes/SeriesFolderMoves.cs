using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface ISeriesFolderMoves
    {
        /// <summary>
        /// Lock the series for a move of its folder. Throw when its path changed since the
        /// request, when an import is still open, when the library folder of the destination does not exist or its disk is not
        /// mounted, when one folder leads into the other one, or when both folders have
        /// a file with the same name.
        /// </summary>
        IDisposable Start(Series series, string sourcePath, string destinationPath);

        /// <summary>
        /// Lock series whose path a person changes without moving the files. Throw when a
        /// move, import or scan of one of them is running.
        /// </summary>
        IDisposable LockPaths(IEnumerable<int> seriesIds);

        /// <summary>
        /// Save the path of the series, which has a new spelling of the same folder. When the
        /// stored path is no longer the loaded one, use the stored path instead.
        /// </summary>
        void SaveSpelling(Series series, string loadedPath);

        /// <summary>
        /// Return true when a series whose folder is missing can still have files: the app
        /// knows files of it, also when they are missing now, or the disk of its library
        /// folder is not mounted.
        /// </summary>
        bool CanHaveFiles(Series series, string missingPath);

        /// <summary>
        /// Correct the path of each series whose folder was moving when the app ended.
        /// Return the series whose move is still open.
        /// </summary>
        List<int> RecoverAll();

        /// <summary>
        /// Correct the path of one series. Return false when we cannot find its files, for
        /// example because a disk is not mounted. Call this with the lock of the series.
        /// </summary>
        bool Recover(int seriesId);
    }

    public class SeriesFolderMoves : ISeriesFolderMoves
    {
        private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly ISeriesLibraryFolders _libraryFolders;
        private readonly IReplacementOperations _operations;
        private readonly IFolderMoves _folderMoves;
        private readonly ISeriesRepository _seriesRepository;
        private readonly IDiskProvider _diskProvider;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public SeriesFolderMoves(IMediaFileRepository mediaFileRepository,
                                IMultifileFileRepository multifileFileRepository,
                                IMultifileStateRepository stateRepository,
                                ISeriesLibraryFolders libraryFolders,
                                IReplacementOperations operations,
                                IFolderMoves folderMoves,
                                ISeriesRepository seriesRepository,
                                IDiskProvider diskProvider,
                                IOwnerLocks ownerLocks,
                                Logger logger)
        {
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _libraryFolders = libraryFolders;
            _operations = operations;
            _folderMoves = folderMoves;
            _seriesRepository = seriesRepository;
            _diskProvider = diskProvider;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public IDisposable Start(Series series, string sourcePath, string destinationPath)
        {
            var ownerLock = _ownerLocks.Enter(series.Id);

            try
            {
                RefuseOtherPath(series, sourcePath, destinationPath);

                if (_operations.HasUnfinished(sourcePath))
                {
                    throw new IOException($"An import into '{sourcePath}' is not finished");
                }

                if (sourcePath.IsParentPath(destinationPath) || destinationPath.IsParentPath(sourcePath))
                {
                    throw new IOException($"'{sourcePath}' and '{destinationPath}' are inside each other");
                }

                _libraryFolders.EnsureAvailable(series, sourcePath);

                if (!_libraryFolders.CanReceive(series, destinationPath))
                {
                    throw new IOException($"The library folder of '{destinationPath}' does not exist or has none of the known files. Check that its disk is mounted");
                }

                RefuseEqualNames(sourcePath, destinationPath);

                var folderMove = _folderMoves.Start(series.Id, sourcePath, destinationPath, path => SavePath(series.Id, path));

                return new DisposableAction(() =>
                {
                    using (ownerLock)
                    {
                        folderMove.Dispose();
                    }
                });
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        public IDisposable LockPaths(IEnumerable<int> seriesIds)
        {
            var locks = new Stack<IDisposable>();
            var release = new DisposableAction(() =>
            {
                while (locks.TryPop(out var ownerLock))
                {
                    ownerLock.Dispose();
                }
            });

            foreach (var seriesId in seriesIds.Distinct().OrderBy(id => id))
            {
                var ownerLock = _ownerLocks.TryEnter(seriesId, LockTimeout);

                if (ownerLock == null)
                {
                    release.Dispose();
                    throw new MultifileConflictException("A move, import or scan of this series is running. Try again when it has finished");
                }

                locks.Push(ownerLock);
            }

            return release;
        }

        public void SaveSpelling(Series series, string loadedPath)
        {
            if (series.Path == loadedPath)
            {
                return;
            }

            using (_ownerLocks.Enter(series.Id))
            {
                var storedPath = _seriesRepository.Get(series.Id).Path;

                if (storedPath == loadedPath)
                {
                    _seriesRepository.SetFields(series, s => s.Path);
                }
                else
                {
                    series.Path = storedPath;
                }
            }
        }

        public bool CanHaveFiles(Series series, string missingPath)
        {
            return _mediaFileRepository.GetFilesBySeries(series.Id).Any() ||
                   _multifileFileRepository.GetByOwner(series.Id).Any() ||
                   _stateRepository.GetVanishedFiles(series.Id).Any() ||
                   !_libraryFolders.CanReceive(series, missingPath);
        }

        public List<int> RecoverAll()
        {
            foreach (var seriesId in _folderMoves.GetOpenOwnerIds())
            {
                try
                {
                    using (_ownerLocks.Enter(seriesId))
                    {
                        Recover(seriesId);
                    }
                }
                catch (Exception e)
                {
                    _logger.Error(e, "Unable to finish the move of the folder of series {0}. We try again before its next scan or import", seriesId);
                }
            }

            return _folderMoves.GetOpenOwnerIds();
        }

        public bool Recover(int seriesId)
        {
            var series = _seriesRepository.Find(seriesId);

            return series == null || _folderMoves.Recover(seriesId, series.Path, path => SavePath(seriesId, path));
        }

        private void SavePath(int seriesId, string path)
        {
            var series = _seriesRepository.Get(seriesId);

            series.Path = path;
            _seriesRepository.SetFields(series, s => s.Path);
        }

        private void RefuseOtherPath(Series series, string sourcePath, string destinationPath)
        {
            var path = _seriesRepository.Get(series.Id).Path;

            // A client of the API can save the new path before the files are there.
            var isSavedTooEarly = path == destinationPath && !_diskProvider.FolderExists(destinationPath);

            if (path != sourcePath && !isSavedTooEarly)
            {
                throw new IOException($"The files of '{series}' are in '{path}' now, not in '{sourcePath}'");
            }
        }

        private void RefuseEqualNames(string sourcePath, string destinationPath)
        {
            if (!_diskProvider.FolderExists(destinationPath) || IsSameFolder(sourcePath, destinationPath))
            {
                return;
            }

            var names = _diskProvider.GetFiles(sourcePath, true)
                .Select(sourcePath.GetRelativePath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var equalName = _diskProvider.GetFiles(destinationPath, true)
                .Select(destinationPath.GetRelativePath)
                .FirstOrDefault(names.Contains);

            if (equalName != null)
            {
                throw new IOException($"'{equalName}' exists in both folders");
            }
        }

        /// <summary>
        /// Return whether the paths differ only in upper and lower case and lead to one
        /// folder, as on a disk that does not distinguish them.
        /// </summary>
        private bool IsSameFolder(string sourcePath, string destinationPath)
        {
            if (!sourcePath.PathEquals(destinationPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var folders = _diskProvider.GetDirectories(Path.GetDirectoryName(destinationPath));

            return folders.Count(f => f.PathEquals(destinationPath, StringComparison.OrdinalIgnoreCase)) == 1;
        }
    }
}
