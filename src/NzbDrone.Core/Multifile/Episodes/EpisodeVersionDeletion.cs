using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeVersionDeletions
    {
        /// <summary>
        /// Lock the series before a person's delete of its main file, and find the
        /// extra files that belong to that file. Throw when the library or the disk now
        /// has another file than the one that the person chose.
        /// </summary>
        EpisodeVersionDeletion Start(Series series, EpisodeFile episodeFile);

        /// <summary>
        /// Lock a deleted series before its folder is deleted. Throw when the recycle bin
        /// or the library is not mounted, or when another series uses the folder, also through a link.
        /// </summary>
        IDisposable StartFolder(Series series);

        /// <summary>Delete an extra version on behalf of a person.</summary>
        void DeleteExtraVersion(Series series, EpisodeVersion version);
    }

    public class EpisodeVersionDeletions : IEpisodeVersionDeletions
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IEpisodeExtraFiles _extraFiles;
        private readonly ISeriesLibraryFolders _libraryFolders;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IRecycleBinProvider _recycleBinProvider;
        private readonly IFileDeletions _fileDeletions;
        private readonly IVersionFiles _versionFiles;
        private readonly IFileIdentities _identities;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public EpisodeVersionDeletions(ISeriesRepository seriesRepository,
                                     IMediaFileRepository mediaFileRepository,
                                     IMultifileFileRepository multifileFileRepository,
                                     IEpisodeReconciler reconciler,
                                     IEpisodeExtraFiles extraFiles,
                                     ISeriesLibraryFolders libraryFolders,
                                     IRecycleBinPaths recycleBinPaths,
                                     IRecycleBinProvider recycleBinProvider,
                                     IFileDeletions fileDeletions,
                                     IVersionFiles versionFiles,
                                     IFileIdentities identities,
                                     IOwnerLocks ownerLocks,
                                     Logger logger)
        {
            _seriesRepository = seriesRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _reconciler = reconciler;
            _extraFiles = extraFiles;
            _libraryFolders = libraryFolders;
            _recycleBinPaths = recycleBinPaths;
            _recycleBinProvider = recycleBinProvider;
            _fileDeletions = fileDeletions;
            _versionFiles = versionFiles;
            _identities = identities;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public EpisodeVersionDeletion Start(Series series, EpisodeFile episodeFile)
        {
            return Start(series, episodeFile.RelativePath, episodeFile.Size, () => RefuseOtherFile(series, episodeFile));
        }

        public IDisposable StartFolder(Series series)
        {
            RefuseWithoutRecycleBin();

            if (_seriesRepository.AllSeriesPaths().Any(p => p.Key != series.Id && _identities.IsInside(series.Path, p.Value) == true))
            {
                throw new MultifileConflictException("Another series uses this folder");
            }

            // The series is already removed from the database, so this checks the files of the other series.
            if (!_libraryFolders.CanReceive(series, series.Path))
            {
                throw new MultifileConflictException("None of the known files is in the library folder. Is its disk mounted?");
            }

            return _ownerLocks.Enter(series.Id);
        }

        public void DeleteExtraVersion(Series series, EpisodeVersion version)
        {
            var path = Path.Combine(series.Path, version.RelativePath);

            using var deletion = Start(series, version.RelativePath, version.Size, () => RefuseChangedFile(path, version.Size));

            if (_versionFiles.EntryExists(path))
            {
                _logger.Info("Deleting extra version: {0}", path);

                try
                {
                    if (!deletion.TryRecycle())
                    {
                        _recycleBinProvider.DeleteFile(path, Path.GetDirectoryName(series.Path).GetRelativePath(Path.GetDirectoryName(path)));
                    }
                }
                catch (Exception e) when (e is not MultifileConflictException)
                {
                    _logger.Error(e, "Unable to delete '{0}'", path);
                    throw new NzbDroneClientException(HttpStatusCode.InternalServerError, "Unable to delete the file");
                }
            }

            deletion.Complete();
        }

        private void RefuseWithoutRecycleBin()
        {
            if (_recycleBinPaths.IsUnavailable)
            {
                throw new MultifileConflictException("The recycle bin is not available. Check that its disk is mounted. To use an emptied folder, remove its path from the media management settings, save, and enter it again");
            }
        }

        private void RefuseOtherFile(Series series, EpisodeFile episodeFile)
        {
            var current = _mediaFileRepository.Find(episodeFile.Id);

            var isSameFile = current != null &&
                             current.SeriesId == series.Id &&
                             current.Size == episodeFile.Size &&
                             RelativePaths.AreSame(current.RelativePath, episodeFile.RelativePath);

            if (!isSameFile)
            {
                throw new MultifileConflictException("The library has another file here now. Reload the page");
            }

            RefuseChangedFile(Path.Combine(series.Path, episodeFile.RelativePath), episodeFile.Size);
        }

        private void RefuseChangedFile(string path, long size)
        {
            if (_versionFiles.EntryExists(path) && !_versionFiles.HasSize(path, size))
            {
                throw new MultifileConflictException("The file changed on disk. Scan the series first");
            }
        }

        private EpisodeVersionDeletion Start(Series series, string relativePath, long size, Action refuseOtherFile)
        {
            RefuseWithoutRecycleBin();

            var ownerLock = _ownerLocks.Enter(series.Id);

            try
            {
                if (_seriesRepository.Get(series.Id).Path != series.Path)
                {
                    throw new MultifileConflictException("The folder of the series changed. Reload the page");
                }

                refuseOtherFile();

                var extraPaths = _extraFiles.FindFor(series, new List<string> { relativePath });

                return new EpisodeVersionDeletion(() => _fileDeletions.TryRecycle(series.Path, relativePath, size), () => Complete(series, relativePath, extraPaths), ownerLock);
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        private void Complete(Series series, string relativePath, List<string> extraPaths)
        {
            _multifileFileRepository.DeleteByPath(series.Id, relativePath);
            _extraFiles.Recycle(series, extraPaths);

            try
            {
                _reconciler.Reconcile(series.Id);
            }
            catch (OwnerNotReadyException e)
            {
                _logger.Warn(e.Message);
            }
        }
    }

    public sealed class EpisodeVersionDeletion : IDisposable
    {
        private readonly Func<bool> _tryRecycle;
        private readonly Action _complete;
        private readonly IDisposable _ownerLock;

        public EpisodeVersionDeletion(Func<bool> tryRecycle, Action complete, IDisposable ownerLock)
        {
            _tryRecycle = tryRecycle;
            _complete = complete;
            _ownerLock = ownerLock;
        }

        /// <summary>Move the video to the recycle bin. Return false when no recycle bin is set.</summary>
        public bool TryRecycle()
        {
            return _tryRecycle();
        }

        /// <summary>
        /// Remove our row and the extra files, and make an extra version the main
        /// file when there is one. Call this after the video was deleted.
        /// </summary>
        public void Complete()
        {
            _complete();
        }

        public void Dispose()
        {
            _ownerLock.Dispose();
        }
    }
}
