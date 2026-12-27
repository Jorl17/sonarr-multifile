using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public static class EpisodeFileMapper
    {
        public static MultifileFile ToStoredFile(EpisodeFile episodeFile, IEnumerable<StoredEpisode> episodes, bool replaceable)
        {
            return new MultifileFile
            {
                OwnerId = episodeFile.SeriesId,
                Episodes = episodes.ToList(),
                RelativePath = episodeFile.RelativePath,
                Size = episodeFile.Size,
                Replaceable = replaceable,
                Quality = episodeFile.Quality,
                MediaInfo = episodeFile.MediaInfo,
                Languages = episodeFile.Languages ?? new List<Language>(),
                ReleaseGroup = episodeFile.ReleaseGroup,
                ReleaseHash = episodeFile.ReleaseHash,
                ReleaseType = episodeFile.ReleaseType,
                SceneName = episodeFile.SceneName,
                IndexerFlags = episodeFile.IndexerFlags,
                OriginalFilePath = episodeFile.OriginalFilePath,
                DateAdded = episodeFile.DateAdded
            };
        }

        public static EpisodeFile ToEpisodeFile(MultifileFile storedFile, Series series, List<Episode> episodes)
        {
            return new EpisodeFile
            {
                SeriesId = storedFile.OwnerId,
                Series = series,
                Episodes = episodes,
                SeasonNumber = episodes.FirstOrDefault()?.SeasonNumber ?? storedFile.Episodes.FirstOrDefault()?.SeasonNumber ?? 0,
                RelativePath = storedFile.RelativePath,
                Path = Path.Combine(series.Path, storedFile.RelativePath),
                Size = storedFile.Size,
                Quality = storedFile.Quality,
                MediaInfo = storedFile.MediaInfo,
                Languages = storedFile.Languages,
                ReleaseGroup = storedFile.ReleaseGroup,
                ReleaseHash = storedFile.ReleaseHash,
                ReleaseType = storedFile.ReleaseType,
                SceneName = storedFile.SceneName,
                IndexerFlags = storedFile.IndexerFlags,
                OriginalFilePath = storedFile.OriginalFilePath,
                DateAdded = storedFile.DateAdded
            };
        }
    }
}
