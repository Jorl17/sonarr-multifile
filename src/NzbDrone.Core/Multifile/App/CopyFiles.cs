using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Copies
{
    public class CopyFiles : ICopyFiles
    {
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IEpisodeRepository _episodeRepository;
        private readonly ISeriesRepository _seriesRepository;

        public CopyFiles(IMediaFileRepository mediaFileRepository,
                         IMultifileFileRepository multifileFileRepository,
                         IEpisodeRepository episodeRepository,
                         ISeriesRepository seriesRepository)
        {
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _episodeRepository = episodeRepository;
            _seriesRepository = seriesRepository;
        }

        public List<CopyFile> GetAll()
        {
            var episodeFiles = _mediaFileRepository.All().ToList();
            var episodeFilesBySeries = episodeFiles.ToLookup(f => f.SeriesId);
            var linkedEpisodes = _episodeRepository.All().Where(e => e.EpisodeFileId > 0).ToLookup(e => e.EpisodeFileId, SeriesEpisodes.ToStored);
            var episodeFilesWithRow = new HashSet<int>();
            var files = new List<CopyFile>();

            foreach (var storedFile in _multifileFileRepository.All())
            {
                var episodeFile = episodeFilesBySeries[storedFile.OwnerId]
                    .FirstOrDefault(f => RelativePaths.AreSame(f.RelativePath, storedFile.RelativePath) && f.Size == storedFile.Size);

                var episodes = storedFile.Episodes;

                if (episodeFile != null)
                {
                    episodeFilesWithRow.Add(episodeFile.Id);
                    episodes = episodes.Concat(linkedEpisodes[episodeFile.Id]).ToList();
                }

                files.Add(new EpisodeCopyFile
                {
                    OwnerId = storedFile.OwnerId,
                    RelativePath = storedFile.RelativePath,
                    RowId = storedFile.Id,
                    IsMarked = storedFile.Replaceable,
                    SetCopyId = storedFile.CopyId,
                    MediaInfo = episodeFile == null ? storedFile.MediaInfo : episodeFile.MediaInfo,
                    Episodes = episodes,
                    ItemKeys = StoredEpisode.GetKeys(episodes)
                });
            }

            foreach (var episodeFile in episodeFiles.Where(f => !episodeFilesWithRow.Contains(f.Id)))
            {
                var episodes = linkedEpisodes[episodeFile.Id].ToList();

                files.Add(new EpisodeCopyFile
                {
                    OwnerId = episodeFile.SeriesId,
                    RelativePath = episodeFile.RelativePath,
                    MediaInfo = episodeFile.MediaInfo,
                    Episodes = episodes,
                    ItemKeys = StoredEpisode.GetKeys(episodes)
                });
            }

            return files;
        }

        public string GetTitle(int ownerId)
        {
            return _seriesRepository.Find(ownerId)?.Title;
        }
    }
}
