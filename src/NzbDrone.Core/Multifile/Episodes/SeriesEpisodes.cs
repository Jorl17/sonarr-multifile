using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// The episodes that a series has in the database at one moment. An episode that
    /// was removed and added again has a new id, and we find it by its numbers.
    /// </summary>
    public class SeriesEpisodes
    {
        private readonly Dictionary<int, Episode> _byId;
        private readonly Dictionary<(int Season, int Number), Episode> _byNumber = new ();

        public SeriesEpisodes(List<Episode> episodes)
        {
            All = episodes;
            _byId = episodes.ToDictionary(e => e.Id);

            foreach (var episode in episodes)
            {
                _byNumber.TryAdd((episode.SeasonNumber, episode.EpisodeNumber), episode);
            }
        }

        public List<Episode> All { get; }

        public static StoredEpisode ToStored(Episode episode)
        {
            return new StoredEpisode { Id = episode.Id, SeasonNumber = episode.SeasonNumber, EpisodeNumber = episode.EpisodeNumber };
        }

        public bool Contains(int episodeId)
        {
            return _byId.ContainsKey(episodeId);
        }

        /// <summary>Return the episode, or null when the series does not have it at the moment.</summary>
        public Episode Find(StoredEpisode stored)
        {
            return _byId.GetValueOrDefault(stored.Id) ?? _byNumber.GetValueOrDefault((stored.SeasonNumber, stored.EpisodeNumber));
        }

        public List<Episode> Find(IEnumerable<StoredEpisode> stored)
        {
            return stored.Select(Find).Where(e => e != null).DistinctBy(e => e.Id).ToList();
        }

        public List<Episode> LinkedTo(int episodeFileId)
        {
            return All.Where(e => e.EpisodeFileId == episodeFileId).ToList();
        }
    }
}
