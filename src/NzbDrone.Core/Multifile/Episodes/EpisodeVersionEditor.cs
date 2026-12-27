using System;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>The changes that a person makes to a file. We change rows here, and only Delete changes the disk.</summary>
    public interface IEpisodeVersionEditor
    {
        void SetKeep(int seriesId, string relativePath, bool keep, long? expectedSize = null);

        /// <summary>Set the copy of a file, or use the picture size again with null. This does not change Keep.</summary>
        void SetCopy(int seriesId, string relativePath, int? copyId);

        /// <summary>Delete an extra version. Throw when the library now has another file than the one that the person chose.</summary>
        void Delete(int seriesId, EpisodeVersion chosenVersion);

        void RemoveVanishedFile(int seriesId, string relativePath);

        /// <summary>
        /// Keep every file of every series. A person does this after the complete data
        /// folder was restored, because the restored marks can be out of date. Return
        /// the number of files that were replaceable.
        /// </summary>
        int KeepAll();
    }

    public class EpisodeVersionEditor : IEpisodeVersionEditor
    {
        private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IEpisodeVersionDeletions _deletions;
        private readonly IVersionFiles _versionFiles;
        private readonly IOwnerLocks _ownerLocks;
        private readonly ICopyRepository _copyRepository;
        private readonly Logger _logger;

        public EpisodeVersionEditor(ISeriesRepository seriesRepository,
                                  IEpisodeVersionReader versionReader,
                                  IMultifileFileRepository multifileFileRepository,
                                  IMultifileStateRepository stateRepository,
                                  IEpisodeReconciler reconciler,
                                  IEpisodeVersionDeletions deletions,
                                  IVersionFiles versionFiles,
                                  IOwnerLocks ownerLocks,
                                  ICopyRepository copyRepository,
                                  Logger logger)
        {
            _seriesRepository = seriesRepository;
            _versionReader = versionReader;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _reconciler = reconciler;
            _deletions = deletions;
            _versionFiles = versionFiles;
            _ownerLocks = ownerLocks;
            _copyRepository = copyRepository;
            _logger = logger;
        }

        public void SetKeep(int seriesId, string relativePath, bool keep, long? expectedSize = null)
        {
            using var ownerLock = Lock(seriesId);
            var (series, version) = Find(seriesId, relativePath);

            if (keep)
            {
                RemoveMarks(seriesId, version.RelativePath);
                return;
            }

            if (expectedSize != null && version.Size != expectedSize)
            {
                throw new MultifileConflictException("The library has another file here now. Reload the page");
            }

            if (!version.IsReplaceable)
            {
                RefuseReplaceable(series, version, version.CopyId);
                Save(version, true, version.StoredFile?.CopyId);
            }
        }

        public void SetCopy(int seriesId, string relativePath, int? copyId)
        {
            using var ownerLock = Lock(seriesId);
            var copies = _copyRepository.GetList();

            if (copyId != null && copies.Find(copyId) == null)
            {
                throw new MultifileConflictException("This copy does not exist any more. Reload the page");
            }

            var (series, version) = Find(seriesId, relativePath);
            var newCopyId = copies.GetCopyId(copyId, version.OfficialFile?.MediaInfo ?? version.StoredFile?.MediaInfo);

            // While a file or one of its episodes is missing, the file is not
            // replaceable, but its row can have the mark. Then we refuse the change.
            var isMarked = version.StoredFile is { Replaceable: true };

            if (isMarked)
            {
                RefuseReplaceable(series, version, newCopyId);
            }

            Save(version, isMarked, copyId);
        }

        public void Delete(int seriesId, EpisodeVersion chosenVersion)
        {
            using var ownerLock = Lock(seriesId);
            var (series, version) = Find(seriesId, chosenVersion.RelativePath);

            if (version.IsMain)
            {
                throw new MultifileConflictException("This is the main file of its episodes. Delete it with the official action for episode files");
            }

            if (version.StoredFile.Id != chosenVersion.StoredFile?.Id || version.Size != chosenVersion.Size)
            {
                throw new MultifileConflictException("The library has another file here now. Reload the page");
            }

            _deletions.DeleteExtraVersion(series, version);
        }

        public void RemoveVanishedFile(int seriesId, string relativePath)
        {
            using var ownerLock = Lock(seriesId);

            foreach (var (id, _) in _stateRepository.GetVanishedFiles(seriesId).Where(f => RelativePaths.AreSame(f.Value.RelativePath, relativePath)))
            {
                _stateRepository.DeleteVanishedFile(seriesId, id);
            }
        }

        public int KeepAll()
        {
            using var allOwnersLock = _ownerLocks.TryEnterAll(LockTimeout) ?? throw new MultifileConflictException("An import or scan is running. Try again when it has finished");
            var markedFiles = _multifileFileRepository.All().Where(f => f.Replaceable).ToArray();

            _multifileFileRepository.RemoveMarks(markedFiles);
            _logger.Info("Every file in the library is kept now. Changed {0} files", markedFiles.Length);

            return markedFiles.Length;
        }

        private IDisposable Lock(int seriesId)
        {
            var ownerLock = _ownerLocks.TryEnter(seriesId, LockTimeout);

            if (ownerLock != null)
            {
                return ownerLock;
            }

            throw new MultifileConflictException(_ownerLocks.IsWaitingForAll
                ? "The list of copies is being changed. Try again"
                : "An import or scan of this series is running. Try again when it has finished");
        }

        private (Series Series, EpisodeVersion Version) Find(int seriesId, string relativePath)
        {
            try
            {
                _reconciler.Reconcile(seriesId);
            }
            catch (OwnerNotReadyException e)
            {
                throw new MultifileConflictException(e.Message);
            }

            var series = _seriesRepository.Get(seriesId);
            var version = _versionReader.GetVersions(series).FirstOrDefault(v => RelativePaths.AreSame(v.RelativePath, relativePath));

            if (version == null)
            {
                throw new MultifileConflictException($"'{relativePath}' is not in the library any more. Reload the page");
            }

            return (series, version);
        }

        /// <summary>Keep the file, also when it or one of its episodes is missing at the moment and comes back later.</summary>
        private void RemoveMarks(int seriesId, string relativePath)
        {
            _multifileFileRepository.RemoveMarks(_multifileFileRepository.GetByOwner(seriesId).Where(f => RelativePaths.AreSame(f.RelativePath, relativePath)).ToArray());
        }

        private void RefuseReplaceable(Series series, EpisodeVersion version, int? copyId)
        {
            if (copyId == null)
            {
                throw new MultifileConflictException("The picture size of this file is unknown, so it must be kept. Set its copy first");
            }

            if (HasOtherMarkedFile(series, version, copyId.Value))
            {
                throw new MultifileConflictException("There is already a replaceable file for the same episode in this copy. Keep that file first");
            }

            if (!version.HasEveryEpisode)
            {
                throw new MultifileConflictException("The file contains an episode that is not in the series or that has another main file, so it must be kept");
            }

            if (!_versionFiles.HasSize(Path.Combine(series.Path, version.RelativePath), version.Size))
            {
                throw new MultifileConflictException("The file is missing or changed on disk. Scan the series first");
            }
        }

        /// <summary>
        /// Return whether another file for one of the episodes has the mark in this
        /// copy, also when the file or an episode is missing at the moment and can come
        /// back. A scan measures a main file again, so its size can differ from the row.
        /// </summary>
        private bool HasOtherMarkedFile(Series series, EpisodeVersion version, int copyId)
        {
            var copies = _copyRepository.GetList();
            var episodeKeys = StoredEpisode.GetKeys(version.Episodes);

            var hasRow = _multifileFileRepository.GetByOwner(series.Id)
                .Where(f => f.Replaceable && !RelativePaths.AreSame(f.RelativePath, version.RelativePath))
                .Any(f => copies.GetCopyId(f.CopyId, f.MediaInfo) == copyId && StoredEpisode.GetKeys(f.Episodes).Overlaps(episodeKeys));

            return hasRow || _versionReader.GetVersions(series)
                .Where(v => v.IsMarked && !RelativePaths.AreSame(v.RelativePath, version.RelativePath))
                .Any(v => v.CopyId == copyId && v.Items.Overlaps(version.Items));
        }

        private void Save(EpisodeVersion version, bool replaceable, int? copyId)
        {
            var storedFile = version.StoredFile ?? EpisodeFileMapper.ToStoredFile(version.OfficialFile, version.Episodes, false);

            if (version.IsMain && !replaceable && copyId == null && version.HasEveryEpisode)
            {
                _multifileFileRepository.DeleteByPath(storedFile.OwnerId, storedFile.RelativePath);
                return;
            }

            storedFile.Episodes = version.Episodes;
            storedFile.Replaceable = replaceable;
            storedFile.CopyId = copyId;
            _multifileFileRepository.Upsert(storedFile);
        }
    }
}
