using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface ISeriesScans
    {
        /// <summary>Lock the series for a scan and finish interrupted imports.</summary>
        SeriesScan Start(Series series);
    }

    public class SeriesScans : ISeriesScans
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IVersionFiles _versionFiles;
        private readonly IFileDeletions _fileDeletions;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IEpisodeExtraFiles _extraFiles;
        private readonly IFirstScan _firstScan;
        private readonly IVideoFileInfoReader _videoFileInfoReader;
        private readonly IOwnerLocks _ownerLocks;
        private readonly Logger _logger;

        public SeriesScans(ISeriesRepository seriesRepository,
                          IEpisodeVersionReader versionReader,
                          IVersionFiles versionFiles,
                          IFileDeletions fileDeletions,
                          IMultifileFileRepository multifileFileRepository,
                          IMultifileStateRepository stateRepository,
                          IEpisodeReconciler reconciler,
                          IEpisodeExtraFiles extraFiles,
                          IFirstScan firstScan,
                          IVideoFileInfoReader videoFileInfoReader,
                          IOwnerLocks ownerLocks,
                          Logger logger)
        {
            _seriesRepository = seriesRepository;
            _versionReader = versionReader;
            _versionFiles = versionFiles;
            _fileDeletions = fileDeletions;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _reconciler = reconciler;
            _extraFiles = extraFiles;
            _firstScan = firstScan;
            _videoFileInfoReader = videoFileInfoReader;
            _ownerLocks = ownerLocks;
            _logger = logger;
        }

        public SeriesScan Start(Series series)
        {
            var ownerLock = _ownerLocks.Enter(series.Id);

            try
            {
                _reconciler.Reconcile(series.Id);

                if (_seriesRepository.Get(series.Id).Path != series.Path)
                {
                    throw new OwnerNotReadyException("Its folder changed after the scan was requested");
                }

                RestoreBackups(series);

                return new SeriesScan(this, series, ownerLock, true);
            }
            catch (OwnerNotReadyException e)
            {
                _logger.Warn("Skipping the scan of '{0}'. {1}", series, e.Message);

                return new SeriesScan(this, series, ownerLock, false);
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        private void RestoreBackups(Series series)
        {
            if (!Directory.Exists(series.Path))
            {
                return;
            }

            List<string> files;

            try
            {
                files = _versionFiles.ReadFiles(series.Path);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                // The scan reads the files again, and then stops with a warning.
                _logger.Debug(e, "Unable to look for unfinished renames in '{0}'", series.Path);
                return;
            }

            _fileDeletions.RestoreNames(files);
        }

        internal bool TryAddKnownFiles(Series series, List<string> videosOnDisk)
        {
            List<string> filesOnDisk;

            try
            {
                filesOnDisk = _versionFiles.ReadFiles(series.Path);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                _logger.Warn(e, "Skipping the scan of '{0}', because we cannot read every folder in '{1}'", series, series.Path);

                return false;
            }

            var knownPaths = _versionReader.GetVersions(series).Select(v => v.RelativePath)
                .Concat(_stateRepository.GetVanishedFiles(series.Id).Values.Select(f => f.RelativePath))
                .Select(relativePath => Path.Combine(series.Path, relativePath))
                .ToHashSet(PathEqualityComparer.Instance);

            var listedPaths = videosOnDisk.ToHashSet(PathEqualityComparer.Instance);

            videosOnDisk.AddRange(filesOnDisk.Where(path => knownPaths.Contains(path) && !listedPaths.Contains(path)));

            return true;
        }

        internal void StoreMissingFiles(Series series, List<string> videosOnDisk)
        {
            var paths = videosOnDisk.ToHashSet(PathEqualityComparer.Instance);

            foreach (var version in _versionReader.GetVersions(series))
            {
                var path = Path.Combine(series.Path, version.RelativePath);

                if (!paths.Contains(path))
                {
                    StoreVanishedFile(series, version);
                    _multifileFileRepository.DeleteByPath(series.Id, version.RelativePath);
                }
                else if (version.StoredFile != null)
                {
                    UpdateChangedFile(path, version);
                }
            }

            RestoreReturnedFiles(series, paths);
        }

        internal void Promote(Series series)
        {
            _reconciler.Reconcile(series.Id);
        }

        internal List<string> WithoutStoredFiles(Series series, List<string> paths)
        {
            var storedPaths = _multifileFileRepository.GetByOwner(series.Id)
                .Select(f => Path.Combine(series.Path, f.RelativePath))
                .ToHashSet(PathEqualityComparer.Instance);

            return paths.Where(p => !storedPaths.Contains(p)).ToList();
        }

        internal void Complete(Series series)
        {
            _extraFiles.CorrectLinks(series.Id);
            _firstScan.MarkScanned(series.Id);
        }

        private void StoreVanishedFile(Series series, EpisodeVersion version)
        {
            var isKnown = _stateRepository.GetVanishedFiles(series.Id).Values
                .Any(v => v.Size == version.Size && RelativePaths.AreSame(v.RelativePath, version.RelativePath));

            if (isKnown)
            {
                return;
            }

            _logger.Info("'{0}' disappeared from the disk. We do not search for '{1}' until the file returns or somebody picks a release", version.RelativePath, series);

            _stateRepository.AddVanishedFile(series.Id, new VanishedFile
            {
                RelativePath = version.RelativePath,
                Size = version.Size,
                Episodes = version.Episodes,
                Details = version.StoredFile ?? EpisodeFileMapper.ToStoredFile(version.OfficialFile, version.Episodes, false),
                Noticed = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Add a file that is back at the same path with the same size. We store all of
        /// its episodes again, because a person can have chosen them and the name can
        /// contain others. The file is kept.
        /// </summary>
        private void RestoreReturnedFiles(Series series, HashSet<string> pathsOnDisk)
        {
            var knownPaths = _versionReader.GetVersions(series).Select(v => Path.Combine(series.Path, v.RelativePath)).ToHashSet(PathEqualityComparer.Instance);

            foreach (var (id, vanishedFile) in _stateRepository.GetVanishedFiles(series.Id))
            {
                var path = Path.Combine(series.Path, vanishedFile.RelativePath);

                if (vanishedFile.Details == null || knownPaths.Contains(path) || !pathsOnDisk.Contains(path) || !_versionFiles.HasSize(path, vanishedFile.Size))
                {
                    continue;
                }

                var storedFile = vanishedFile.Details;

                storedFile.RelativePath = vanishedFile.RelativePath;
                storedFile.Episodes = vanishedFile.Episodes;
                storedFile.Replaceable = false;
                storedFile.CopyId = null;

                _logger.Info("'{0}' is back, so we keep it for the same episodes as before", vanishedFile.RelativePath);
                _multifileFileRepository.Save(storedFile);
                _stateRepository.DeleteVanishedFile(series.Id, id);
                knownPaths.Add(path);
            }
        }

        /// <summary>
        /// Another program changed the file, so it is not the file that we imported
        /// any more and we keep it.
        /// </summary>
        private void UpdateChangedFile(string path, EpisodeVersion version)
        {
            var size = new FileInfo(path).Length;

            if (size == version.StoredFile.Size)
            {
                return;
            }

            version.StoredFile.Size = size;
            version.StoredFile.Replaceable = false;
            version.StoredFile.MediaInfo = _videoFileInfoReader.GetMediaInfo(path);
            _multifileFileRepository.Save(version.StoredFile);
        }
    }

    /// <summary>One scan of a series folder. Dispose it to release the lock of the series.</summary>
    public sealed class SeriesScan : IDisposable
    {
        private readonly SeriesScans _scans;
        private readonly Series _series;
        private readonly IDisposable _ownerLock;

        public SeriesScan(SeriesScans scans, Series series, IDisposable ownerLock, bool isReady)
        {
            _scans = scans;
            _series = series;
            _ownerLock = ownerLock;
            IsReady = isReady;
        }

        /// <summary>False when an earlier import is still open. Then we must not change any row.</summary>
        public bool IsReady { get; }

        /// <summary>
        /// Add the files on the disk that we know and that the filter for extras removed.
        /// For example, a file with the release group "Other" has the name of an extra. We
        /// also know a file that was missing before. Return false when we cannot read a
        /// folder. Then the scan must not change any row.
        /// </summary>
        public bool TryAddKnownFiles(List<string> videosOnDisk)
        {
            return _scans.TryAddKnownFiles(_series, videosOnDisk);
        }

        /// <summary>
        /// Remember the files that disappeared from the disk. Call this before the
        /// official cleanup deletes their rows.
        /// </summary>
        public void StoreMissingFiles(List<string> videosOnDisk)
        {
            _scans.StoreMissingFiles(_series, videosOnDisk);
        }

        /// <summary>Make an extra version the main file when the main file disappeared.</summary>
        public void Promote()
        {
            _scans.Promote(_series);
        }

        public List<string> WithoutStoredFiles(List<string> paths)
        {
            return _scans.WithoutStoredFiles(_series, paths);
        }

        public void Complete()
        {
            _scans.Complete(_series);
        }

        public void Dispose()
        {
            _ownerLock.Dispose();
        }
    }
}
