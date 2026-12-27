using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Core.History;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeReconciler
    {
        /// <summary>
        /// Finish or undo interrupted imports, find episodes again that have a new id,
        /// move official rows without an episode to our table, and make an extra
        /// version the main file when its episodes have none. Throw
        /// OwnerNotReadyException when an import or a move of the folder is still open or
        /// the disk of the series is not mounted. Call this with the lock of the series.
        /// </summary>
        void Reconcile(int seriesId);

        /// <summary>Return the series for which the last call of Reconcile failed, because an import is open or a disk is missing.</summary>
        List<int> GetBlockedSeriesIds();

        /// <summary>
        /// Update the rows after the files of a replacement were moved: store the new
        /// file and remove the rows of the old files.
        /// </summary>
        void StoreReplacement(ReplacementRecord record);
    }

    public class EpisodeReconciler : IEpisodeReconciler
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeRepository _episodeRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMediaFileService _mediaFileService;
        private readonly IMainEpisodeFileRepository _mainEpisodeFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly ISeriesLibraryFolders _libraryFolders;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IReplacementOperations _operations;
        private readonly ISeriesFolderMoves _folderMoves;
        private readonly IHistoryRepository _historyRepository;
        private readonly IParsingService _parsingService;
        private readonly IVersionFiles _versionFiles;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;
        private readonly ConcurrentDictionary<int, bool> _blockedSeriesIds = new ();

        public EpisodeReconciler(ISeriesRepository seriesRepository,
                                 IEpisodeRepository episodeRepository,
                                 IMediaFileRepository mediaFileRepository,
                                 IMediaFileService mediaFileService,
                                 IMainEpisodeFileRepository mainEpisodeFileRepository,
                                 IMultifileFileRepository multifileFileRepository,
                                 IMultifileStateRepository stateRepository,
                                 ISeriesLibraryFolders libraryFolders,
                                 IEpisodeVersionReader versionReader,
                                 IReplacementOperations operations,
                                 ISeriesFolderMoves folderMoves,
                                 IHistoryRepository historyRepository,
                                 IParsingService parsingService,
                                 IVersionFiles versionFiles,
                                 IEventAggregator eventAggregator,
                                 Logger logger)
        {
            _seriesRepository = seriesRepository;
            _episodeRepository = episodeRepository;
            _mediaFileRepository = mediaFileRepository;
            _mediaFileService = mediaFileService;
            _mainEpisodeFileRepository = mainEpisodeFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _libraryFolders = libraryFolders;
            _versionReader = versionReader;
            _operations = operations;
            _folderMoves = folderMoves;
            _historyRepository = historyRepository;
            _parsingService = parsingService;
            _versionFiles = versionFiles;
            _eventAggregator = eventAggregator;
            _logger = logger;
        }

        public void Reconcile(int seriesId)
        {
            var series = _seriesRepository.Get(seriesId);

            // Until the end of this method, the series counts as blocked.
            _blockedSeriesIds[seriesId] = true;
            FinishFolderMove(series);
            _libraryFolders.EnsureAvailable(series);

            if (!_operations.Recover(series.Path, seriesId, StoreRecovered, message => KeepEverything(seriesId, message)))
            {
                throw new OwnerNotReadyException($"An earlier import of '{series}' is not finished. Check that the disk of the series and the recycle bin are available");
            }

            UpdateEpisodeIds(seriesId);
            LinkMainFiles(seriesId);
            MoveUnlinkedFiles(series);
            Promote(series);
            _blockedSeriesIds.TryRemove(seriesId, out _);
        }

        public List<int> GetBlockedSeriesIds()
        {
            return _blockedSeriesIds.Keys.ToList();
        }

        public void StoreReplacement(ReplacementRecord record)
        {
            if (record.Outcome == ReplacementOutcome.Extra || record.NewFile.Replaceable)
            {
                _multifileFileRepository.Save(record.NewFile);
            }
            else
            {
                _multifileFileRepository.DeleteByPath(record.OwnerId, record.NewFile.RelativePath);
            }

            foreach (var oldFile in record.OldFiles)
            {
                if (!RelativePaths.AreSame(oldFile.RelativePath, record.NewFile.RelativePath))
                {
                    _multifileFileRepository.DeleteByPath(record.OwnerId, oldFile.RelativePath);
                }

                // After a database restore, the id can belong to another file.
                var officialFile = _mediaFileRepository.GetFilesBySeries(record.OwnerId)
                    .FirstOrDefault(f => f.Size == oldFile.Size && RelativePaths.AreSame(f.RelativePath, oldFile.RelativePath));

                if (officialFile != null)
                {
                    _mediaFileService.Delete(officialFile, DeleteMediaFileReason.Upgrade);
                }
            }
        }

        /// <summary>Throw when the path of the series changes, because the caller still has the old one.</summary>
        private void FinishFolderMove(Series series)
        {
            if (!_folderMoves.Recover(series.Id))
            {
                throw new OwnerNotReadyException($"An earlier move of the folder of '{series}' is not finished, and we cannot find its files. Check that both disks are mounted, or save the correct path");
            }

            var path = _seriesRepository.Get(series.Id).Path;

            if (path != series.Path)
            {
                throw new OwnerNotReadyException($"We found the folder of '{series}' at '{path}' after an interrupted move. Scan the series again");
            }
        }

        private void KeepEverything(int seriesId, string message)
        {
            _logger.Warn(message);
            _multifileFileRepository.RemoveMarks(_multifileFileRepository.GetByOwner(seriesId).ToArray());
            _stateRepository.AddWarning(seriesId, message);
        }

        private void StoreRecovered(ReplacementRecord record)
        {
            var officialFile = FindOfficialFile(record);

            // After the last step of an import, the official row can already be there,
            // with only some of its episodes linked.
            if (officialFile != null)
            {
                LinkFreeEpisodes(officialFile, record.NewFile.Episodes);
            }
            else
            {
                StoreReplacement(record);

                var episodes = GetEpisodes(record.OwnerId).Find(record.NewFile.Episodes);

                if (record.Outcome == ReplacementOutcome.Main && episodes.Any() && !HaveMainFile(record.OwnerId, episodes))
                {
                    MakeMain(_seriesRepository.Get(record.OwnerId), record.NewFile, episodes);
                }
                else
                {
                    _multifileFileRepository.Save(record.NewFile);
                }
            }

            AddMissingHistory(record);
        }

        private EpisodeFile FindOfficialFile(ReplacementRecord record)
        {
            return _mediaFileRepository.GetFilesBySeries(record.OwnerId)
                .FirstOrDefault(f => RelativePaths.AreSame(f.RelativePath, record.NewFile.RelativePath) &&
                                     f.Size == record.NewFile.Size &&
                                     !record.OldFiles.Any(o => o.OfficialFileId == f.Id));
        }

        private void AddMissingHistory(ReplacementRecord record)
        {
            var series = _seriesRepository.Get(record.OwnerId);
            var file = record.NewFile;

            foreach (var episode in GetEpisodes(record.OwnerId).Find(file.Episodes))
            {
                var isInHistory = _historyRepository.FindByEpisodeId(episode.Id)
                    .Any(h => h.EventType == EpisodeHistoryEventType.DownloadFolderImported &&
                              h.Date >= record.Started &&
                              h.Data.GetValueOrDefault("droppedPath") == record.SourcePath);

                if (isInHistory)
                {
                    continue;
                }

                var history = new EpisodeHistory
                {
                    EventType = EpisodeHistoryEventType.DownloadFolderImported,
                    Date = DateTime.UtcNow,
                    SeriesId = series.Id,
                    EpisodeId = episode.Id,
                    Quality = file.Quality,
                    Languages = file.Languages ?? new List<Language>(),
                    SourceTitle = file.SceneName ?? Path.GetFileNameWithoutExtension(record.SourcePath),
                    DownloadId = record.DownloadId
                };

                history.Data.Add("FileId", episode.EpisodeFileId.ToString());
                history.Data.Add("DroppedPath", record.SourcePath);
                history.Data.Add("ImportedPath", Path.Combine(series.Path, file.RelativePath));
                history.Data.Add("ReleaseGroup", file.ReleaseGroup);
                history.Data.Add("Size", file.Size.ToString());
                history.Data.Add("IndexerFlags", file.IndexerFlags.ToString());
                history.Data.Add("ReleaseType", file.ReleaseType.ToString());

                _historyRepository.Insert(history);
            }
        }

        /// <summary>Write the new ids of episodes that were removed and added again to our rows.</summary>
        private void UpdateEpisodeIds(int seriesId)
        {
            var episodes = GetEpisodes(seriesId);

            foreach (var storedFile in _multifileFileRepository.GetByOwner(seriesId))
            {
                if (UpdateEpisodes(storedFile.Episodes, episodes))
                {
                    _multifileFileRepository.Update(storedFile);
                }
            }

            foreach (var (id, vanishedFile) in _stateRepository.GetVanishedFiles(seriesId))
            {
                if (UpdateEpisodes(vanishedFile.Episodes, episodes))
                {
                    _stateRepository.UpdateVanishedFile(id, vanishedFile);
                }
            }
        }

        private static bool UpdateEpisodes(List<StoredEpisode> stored, SeriesEpisodes episodes)
        {
            var changed = false;

            foreach (var storedEpisode in stored)
            {
                var episode = episodes.Find(storedEpisode);

                if (episode == null || (episode.Id == storedEpisode.Id && episode.SeasonNumber == storedEpisode.SeasonNumber && episode.EpisodeNumber == storedEpisode.EpisodeNumber))
                {
                    continue;
                }

                storedEpisode.Id = episode.Id;
                storedEpisode.SeasonNumber = episode.SeasonNumber;
                storedEpisode.EpisodeNumber = episode.EpisodeNumber;
                changed = true;
            }

            return changed;
        }

        /// <summary>Link main files to the episodes in our row that have no main file.</summary>
        private void LinkMainFiles(int seriesId)
        {
            var storedFiles = _multifileFileRepository.GetByOwner(seriesId);

            foreach (var officialFile in _mediaFileRepository.GetFilesBySeries(seriesId))
            {
                var storedFile = storedFiles.FirstOrDefault(s => IsSameFile(s, officialFile));

                if (storedFile != null)
                {
                    LinkFreeEpisodes(officialFile, storedFile.Episodes);
                }
            }
        }

        private void LinkFreeEpisodes(EpisodeFile officialFile, List<StoredEpisode> stored)
        {
            var officialFileIds = GetOfficialFileIds(officialFile.SeriesId);
            var freeEpisodes = GetEpisodes(officialFile.SeriesId).Find(stored).Where(e => !officialFileIds.Contains(e.EpisodeFileId)).ToList();

            if (freeEpisodes.Any())
            {
                _logger.Info("Linking '{0}' to {1} episodes that have no file", officialFile.RelativePath, freeEpisodes.Count);
                _mainEpisodeFileRepository.Link(officialFile.Id, freeEpisodes);
            }
        }

        private void MoveUnlinkedFiles(Series series)
        {
            var episodes = GetEpisodes(series.Id);
            var officialFiles = _mediaFileRepository.GetFilesBySeries(series.Id);
            var mainFiles = officialFiles.Where(f => episodes.LinkedTo(f.Id).Any()).ToList();

            foreach (var officialFile in officialFiles.Except(mainFiles))
            {
                var isStored = _multifileFileRepository.GetByOwner(series.Id).Any(s => IsSameFile(s, officialFile));
                var isMainFile = mainFiles.Any(f => RelativePaths.AreSame(f.RelativePath, officialFile.RelativePath));

                if (!isStored && !isMainFile)
                {
                    _logger.Info("Keeping '{0}' as an extra version, because no episode is linked to it", officialFile.RelativePath);
                    _multifileFileRepository.Save(EpisodeFileMapper.ToStoredFile(officialFile, ParseEpisodes(series, officialFile), false));
                }

                _mediaFileRepository.Delete(officialFile.Id);
            }
        }

        private IEnumerable<StoredEpisode> ParseEpisodes(Series series, EpisodeFile officialFile)
        {
            var parsed = Parser.Parser.ParsePath(Path.Combine(series.Path, officialFile.RelativePath));

            return parsed == null
                ? Enumerable.Empty<StoredEpisode>()
                : _parsingService.GetEpisodes(parsed, series, false).Select(SeriesEpisodes.ToStored);
        }

        /// <summary>
        /// Make extra versions main files, the best ones first. An extra version
        /// stays one when one of its episodes has a main file, because we never split
        /// the episodes of a file.
        /// </summary>
        private void Promote(Series series)
        {
            var episodes = GetEpisodes(series.Id);
            var officialFileIds = GetOfficialFileIds(series.Id);
            var filledIds = episodes.All.Where(e => officialFileIds.Contains(e.EpisodeFileId)).Select(e => e.Id).ToHashSet();
            var comparer = new QualityModelComparer(series.QualityProfile);

            var candidates = _versionReader.GetVersions(series)
                .Where(v => !v.IsMain && episodes.Find(v.Episodes).Any())
                .Where(v => !episodes.Find(v.Episodes).Any(e => filledIds.Contains(e.Id)))
                .OrderByDescending(v => v.StoredFile.Quality, comparer)
                .ThenByDescending(v => v.Size)
                .ToList();

            foreach (var version in candidates)
            {
                var versionEpisodes = episodes.Find(version.Episodes);

                if (versionEpisodes.Any(e => filledIds.Contains(e.Id)) || !_versionFiles.HasSize(Path.Combine(series.Path, version.RelativePath), version.Size))
                {
                    continue;
                }

                _logger.Info("Making '{0}' the main file, because its episodes have no main file", version.RelativePath);
                MakeMain(series, version.StoredFile, versionEpisodes);
                filledIds.UnionWith(versionEpisodes.Select(e => e.Id));
            }
        }

        private void MakeMain(Series series, MultifileFile storedFile, List<Episode> episodes)
        {
            var episodeFile = _mainEpisodeFileRepository.InsertAndLink(EpisodeFileMapper.ToEpisodeFile(storedFile, series, episodes), episodes);

            if (!storedFile.Replaceable && storedFile.CopyId == null && storedFile.Episodes.Count == episodes.Count)
            {
                _multifileFileRepository.DeleteByPath(series.Id, storedFile.RelativePath);
            }

            _eventAggregator.PublishEvent(new EpisodeFileAddedEvent(episodeFile));
        }

        private bool HaveMainFile(int seriesId, List<Episode> episodes)
        {
            var officialFileIds = GetOfficialFileIds(seriesId);

            return episodes.Any(e => officialFileIds.Contains(e.EpisodeFileId));
        }

        private HashSet<int> GetOfficialFileIds(int seriesId)
        {
            return _mediaFileRepository.GetFilesBySeries(seriesId).Select(f => f.Id).ToHashSet();
        }

        private SeriesEpisodes GetEpisodes(int seriesId)
        {
            return new SeriesEpisodes(_episodeRepository.GetEpisodes(seriesId));
        }

        private static bool IsSameFile(MultifileFile storedFile, EpisodeFile officialFile)
        {
            return storedFile.Size == officialFile.Size && RelativePaths.AreSame(storedFile.RelativePath, officialFile.RelativePath);
        }
    }
}
