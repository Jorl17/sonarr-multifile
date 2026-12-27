using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface ISeriesFolderImport
    {
        /// <summary>
        /// Return whether the file is in the folder of the series. When the file has
        /// another path that leads there, change its path to the one in the folder.
        /// </summary>
        bool IsInSeriesFolder(LocalEpisode localEpisode);

        /// <summary>
        /// Add a file that is already in the folder of the series, or update its rows
        /// when it has some. We never move or replace a file here. A new file is
        /// always kept.
        /// </summary>
        EpisodeVersionImport Import(EpisodeFile episodeFile, LocalEpisode localEpisode);
    }

    public class SeriesFolderImportService : ISeriesFolderImport
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IEpisodeVersionDecisions _decisions;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IFileIdentities _identities;
        private readonly IOwnerLocks _ownerLocks;

        public SeriesFolderImportService(ISeriesRepository seriesRepository,
                                        IMultifileFileRepository multifileFileRepository,
                                        IMultifileStateRepository stateRepository,
                                        IEpisodeVersionDecisions decisions,
                                        IEpisodeReconciler reconciler,
                                        IFileIdentities identities,
                                        IOwnerLocks ownerLocks)
        {
            _seriesRepository = seriesRepository;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _decisions = decisions;
            _reconciler = reconciler;
            _identities = identities;
            _ownerLocks = ownerLocks;
        }

        public bool IsInSeriesFolder(LocalEpisode localEpisode)
        {
            localEpisode.Path = _identities.GetPathBelow(localEpisode.Series.Path, localEpisode.Path);

            return localEpisode.Series.Path.IsParentPath(localEpisode.Path);
        }

        public EpisodeVersionImport Import(EpisodeFile episodeFile, LocalEpisode localEpisode)
        {
            var ownerLock = _ownerLocks.Enter(episodeFile.SeriesId);

            try
            {
                _reconciler.Reconcile(episodeFile.SeriesId);

                if (_seriesRepository.Get(episodeFile.SeriesId).Path != localEpisode.Series.Path)
                {
                    throw new ImportRefusedException("The folder of the series changed during the import");
                }

                var outcome = Store(episodeFile, localEpisode);

                RemoveVanishedEntry(episodeFile, localEpisode.Episodes);

                // A person can move a file to other episodes, and then another file can
                // become the main file of the previous ones.
                return new EpisodeVersionImport(outcome, () => _reconciler.Reconcile(episodeFile.SeriesId), _ => ownerLock.Dispose());
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        private ReplacementOutcome Store(EpisodeFile episodeFile, LocalEpisode localEpisode)
        {
            var outcome = _decisions.DecideImport(localEpisode).Outcome;
            var episodes = localEpisode.Episodes.Select(SeriesEpisodes.ToStored).ToList();
            var storedFile = _multifileFileRepository.GetByOwner(episodeFile.SeriesId).FirstOrDefault(f => RelativePaths.AreSame(f.RelativePath, episodeFile.RelativePath));

            episodeFile.MediaInfo ??= localEpisode.MediaInfo;

            if (storedFile == null)
            {
                if (outcome == ReplacementOutcome.Extra)
                {
                    _multifileFileRepository.Save(EpisodeFileMapper.ToStoredFile(episodeFile, episodes, false));
                }

                return outcome;
            }

            episodeFile.DateAdded = storedFile.DateAdded;

            // The mark is for the file and the episodes that we imported, so it does
            // not apply to another file under the same name or to other episodes. A
            // file with the same size can still have another picture.
            var isSameFile = storedFile.Size == episodeFile.Size && HasSamePicture(storedFile.MediaInfo, episodeFile.MediaInfo);
            var hasSameEpisodes = episodes.Select(e => e.Id).ToHashSet().SetEquals(storedFile.Episodes.Select(e => e.Id));
            var isReplaceable = storedFile.Replaceable && isSameFile && hasSameEpisodes;

            var updatedFile = EpisodeFileMapper.ToStoredFile(episodeFile, episodes, isReplaceable);

            updatedFile.CopyId = isSameFile ? storedFile.CopyId : null;
            _multifileFileRepository.Save(updatedFile);

            return outcome;
        }

        private static bool HasSamePicture(MediaInfoModel first, MediaInfoModel second)
        {
            return first?.Width == second?.Width && first?.Height == second?.Height;
        }

        /// <summary>
        /// Forget a vanished file that returned. We recognise it by its size and
        /// episodes, because a person can also have renamed it.
        /// </summary>
        private void RemoveVanishedEntry(EpisodeFile episodeFile, List<Episode> episodes)
        {
            var fileEpisodes = new SeriesEpisodes(episodes);

            var returned = _stateRepository.GetVanishedFiles(episodeFile.SeriesId)
                .Where(v => v.Value.Size == episodeFile.Size)
                .Where(v => RelativePaths.AreSame(v.Value.RelativePath, episodeFile.RelativePath) || fileEpisodes.Find(v.Value.Episodes).Any())
                .Select(v => v.Key)
                .ToList();

            returned.ForEach(id => _stateRepository.DeleteVanishedFile(episodeFile.SeriesId, id));
        }
    }
}
