using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Brings a new file into the folder of a series. We only replace files that the
    /// policy selects, and we move them to the recycle bin first.
    /// </summary>
    public class EpisodeVersionImportService : IUpgradeMediaFiles
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeRepository _episodeRepository;
        private readonly IEpisodeVersionDecisions _decisions;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IEpisodeExtraFiles _extraFiles;
        private readonly IMoveEpisodeFiles _episodeFileMover;
        private readonly IReplacementOperations _operations;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IVersionFiles _versionFiles;
        private readonly ISeriesLibraryFiles _libraryFiles;
        private readonly IOwnerLocks _ownerLocks;
        private readonly IDatabaseIdentity _databaseIdentity;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IDiskProvider _diskProvider;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public EpisodeVersionImportService(ISeriesRepository seriesRepository,
                                         IEpisodeRepository episodeRepository,
                                         IEpisodeVersionDecisions decisions,
                                         IEpisodeVersionReader versionReader,
                                         IEpisodeReconciler reconciler,
                                         IEpisodeExtraFiles extraFiles,
                                         IMoveEpisodeFiles episodeFileMover,
                                         IReplacementOperations operations,
                                         IRecycleBinPaths recycleBinPaths,
                                         IVersionFiles versionFiles,
                                         ISeriesLibraryFiles libraryFiles,
                                         IOwnerLocks ownerLocks,
                                         IDatabaseIdentity databaseIdentity,
                                         IMultifileStateRepository stateRepository,
                                         IDiskProvider diskProvider,
                                         IConfigService configService,
                                         Logger logger)
        {
            _seriesRepository = seriesRepository;
            _episodeRepository = episodeRepository;
            _decisions = decisions;
            _versionReader = versionReader;
            _reconciler = reconciler;
            _extraFiles = extraFiles;
            _episodeFileMover = episodeFileMover;
            _operations = operations;
            _recycleBinPaths = recycleBinPaths;
            _versionFiles = versionFiles;
            _libraryFiles = libraryFiles;
            _ownerLocks = ownerLocks;
            _databaseIdentity = databaseIdentity;
            _stateRepository = stateRepository;
            _diskProvider = diskProvider;
            _configService = configService;
            _logger = logger;
        }

        public EpisodeFileMoveResult UpgradeEpisodeFile(EpisodeFile episodeFile, LocalEpisode localEpisode, bool copyOnly = false)
        {
            if (_configService.UseScriptImport)
            {
                throw new ImportRefusedException("Import scripts are not supported by this build, because a script can overwrite existing files");
            }

            var series = localEpisode.Series;
            var rootFolder = _diskProvider.GetParentFolder(series.Path);

            if (!_diskProvider.FolderExists(rootFolder))
            {
                throw new RootFolderNotFoundException($"Root folder '{rootFolder}' was not found.");
            }

            string destination;
            ReplacementRecord record;

            using (_ownerLocks.Enter(series.Id))
            {
                _reconciler.Reconcile(series.Id);

                // This creates the folder of the series, so we first had to check that its
                // disk is mounted and that no move of the folder is open.
                destination = _episodeFileMover.PrepareDestination(episodeFile, localEpisode);
                record = CreateRecord(episodeFile, localEpisode, copyOnly);
                Plan(record, episodeFile, localEpisode, destination);
            }

            // Copying a large file can take minutes, so other work on the series can go
            // on in the meantime. We plan again afterwards.
            _operations.Prepare(series.Path, record, !copyOnly || _configService.CopyUsingHardlinks);

            var ownerLock = _ownerLocks.Enter(series.Id);

            try
            {
                return Replace(record, episodeFile, localEpisode, destination, ownerLock);
            }
            catch
            {
                _operations.Release(record);
                ownerLock.Dispose();
                throw;
            }
        }

        private EpisodeFileMoveResult Replace(ReplacementRecord record, EpisodeFile episodeFile, LocalEpisode localEpisode, string destination, IDisposable ownerLock)
        {
            var series = localEpisode.Series;

            try
            {
                _reconciler.Reconcile(series.Id);
                Plan(record, episodeFile, localEpisode, destination);
            }
            catch
            {
                _operations.Undo(series.Path, record);
                throw;
            }

            var oldPaths = record.OldFiles.Select(f => f.RelativePath).ToList();
            var oldFiles = GetOldFiles(series, record);
            var extraPaths = oldPaths.Any() ? _extraFiles.FindFor(series, oldPaths) : new List<string>();

            _operations.Replace(series.Path, record);

            episodeFile.RelativePath = record.NewFile.RelativePath;
            localEpisode.FileNameBeforeRename = episodeFile.RelativePath;
            localEpisode.OldFiles = oldFiles;
            localEpisode.ManualImportBatch?.ImportedPaths.Add(Path.Combine(series.Path, episodeFile.RelativePath));

            _episodeFileMover.ApplyAttributes(episodeFile, series, localEpisode.Episodes);
            _extraFiles.Recycle(series, extraPaths);
            _reconciler.StoreReplacement(record);
            AllowAutomaticAfterPick(localEpisode);

            return new EpisodeFileMoveResult
            {
                EpisodeFile = episodeFile,
                OldFiles = oldFiles,
                VersionImport = new EpisodeVersionImport(record.Outcome, () => _operations.Close(series.Path, record), completed => Finish(record, completed, ownerLock))
            };
        }

        private ReplacementRecord CreateRecord(EpisodeFile episodeFile, LocalEpisode localEpisode, bool copyOnly)
        {
            // Only a person can move a file out of a library folder. It can be a file of
            // another series.
            var canDeleteSource = localEpisode.ManualImportBatch != null || !_libraryFiles.Contains(localEpisode.Path);

            return new ReplacementRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                OwnerId = localEpisode.Series.Id,
                Started = DateTime.UtcNow,
                SourcePath = localEpisode.Path,
                SourceModified = _versionFiles.GetDate(localEpisode.Path),
                DeleteSource = !copyOnly && canDeleteSource,
                DownloadId = localEpisode.DownloadItem?.DownloadId,
                NewFile = EpisodeFileMapper.ToStoredFile(episodeFile, GetEpisodes(localEpisode), false)
            };
        }

        /// <summary>
        /// Decide what to replace, choose the final name and the paths in the recycle
        /// bin, and write them to the record. Throw when the file is refused.
        /// </summary>
        private void Plan(ReplacementRecord record, EpisodeFile episodeFile, LocalEpisode localEpisode, string destination)
        {
            var series = localEpisode.Series;

            if (_seriesRepository.Get(series.Id).Path != series.Path)
            {
                throw new ImportRefusedException("The folder of the series changed during the import");
            }

            var decision = _decisions.DecideImport(localEpisode);

            if (decision.IsRefused)
            {
                throw new ImportRefusedException(decision.Message);
            }

            var replaced = decision.Replaces.Cast<EpisodeVersion>().ToList();

            record.DatabaseId = _databaseIdentity.CurrentId;
            record.Outcome = decision.Outcome;
            record.OldFiles.Clear();
            record.RecycleBin = replaced.Any() ? _recycleBinPaths.Find() : null;

            if (replaced.Any() && record.RecycleBin == null)
            {
                throw new ImportRefusedException("The recycle bin is not available any more");
            }

            foreach (var version in replaced)
            {
                record.OldFiles.Add(new ReplacedFile
                {
                    RelativePath = version.RelativePath,
                    Size = version.Size,
                    OfficialFileId = version.OfficialFile?.Id,
                    RecycleBinPath = _recycleBinPaths.GetFreePath(record.RecycleBin, series.Path, version.RelativePath, record.OldFiles.Select(f => f.RecycleBinPath).ToList())
                });
            }

            // A person who moves a file of the library to another series does not end Keep.
            var isMovedInLibrary = localEpisode.ManualImportBatch != null && record.DeleteSource && _libraryFiles.Contains(localEpisode.Path);

            record.NewFile = EpisodeFileMapper.ToStoredFile(episodeFile, GetEpisodes(localEpisode), decision.Replaceable && !isMovedInLibrary);
            record.NewFile.MediaInfo = localEpisode.MediaInfo;
            record.NewFile.RelativePath = GetFinalPath(localEpisode, destination, replaced);
        }

        private string GetFinalPath(LocalEpisode localEpisode, string destination, List<EpisodeVersion> replaced)
        {
            var series = localEpisode.Series;
            var relativePath = series.Path.GetRelativePath(destination);

            var usedNames = _versionReader.GetNamedVideos(series)
                .Where(path => !replaced.Any(r => RelativePaths.AreSame(r.RelativePath, path)))
                .Select(RelativePaths.WithoutExtension)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var freePath = FreeName.ForPath(relativePath, path =>
                !usedNames.Contains(RelativePaths.WithoutExtension(path)) &&
                (replaced.Any(r => RelativePaths.AreSame(r.RelativePath, path)) || !_versionFiles.EntryExists(Path.Combine(series.Path, path))));

            if (freePath != relativePath && _decisions.GetSource(localEpisode) == VersionSource.Automatic)
            {
                throw new ImportRefusedException($"The name '{relativePath}' is already used by another file");
            }

            return freePath;
        }

        private static List<StoredEpisode> GetEpisodes(LocalEpisode localEpisode)
        {
            return localEpisode.Episodes.Select(SeriesEpisodes.ToStored).ToList();
        }

        private List<DeletedEpisodeFile> GetOldFiles(Series series, ReplacementRecord record)
        {
            var versions = _versionReader.GetVersions(series);
            var episodes = new SeriesEpisodes(_episodeRepository.GetEpisodes(series.Id));

            return record.OldFiles.Select(oldFile =>
            {
                var version = versions.First(v => RelativePaths.AreSame(v.RelativePath, oldFile.RelativePath));
                var episodeFile = version.OfficialFile ?? EpisodeFileMapper.ToEpisodeFile(version.StoredFile, series, episodes.Find(version.Episodes));

                episodeFile.Series = series;

                return new DeletedEpisodeFile(episodeFile, oldFile.RecycleBinPath);
            }).ToList();
        }

        private void AllowAutomaticAfterPick(LocalEpisode localEpisode)
        {
            if (_decisions.GetSource(localEpisode) == VersionSource.Automatic)
            {
                return;
            }

            var pickedEpisodes = new SeriesEpisodes(localEpisode.Episodes);

            foreach (var (id, vanishedFile) in _stateRepository.GetVanishedFiles(localEpisode.Series.Id))
            {
                if (pickedEpisodes.Find(vanishedFile.Episodes).Empty())
                {
                    continue;
                }

                vanishedFile.BlocksAutomatic = false;
                _stateRepository.UpdateVanishedFile(id, vanishedFile);
            }
        }

        private void Finish(ReplacementRecord record, bool isCompleted, IDisposable ownerLock)
        {
            try
            {
                if (!isCompleted)
                {
                    _operations.Release(record);
                    _reconciler.Reconcile(record.OwnerId);
                }
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to finish the import of '{0}'. We try again before the next import", record.NewFile.RelativePath);
            }
            finally
            {
                ownerLock.Dispose();
            }
        }
    }
}
