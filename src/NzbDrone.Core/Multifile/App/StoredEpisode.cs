using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Datastore;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>
    /// An episode in a stored file. With the numbers we can find the episode again
    /// when it gets a new id.
    /// </summary>
    public class StoredEpisode : IEmbeddedDocument
    {
        public int Id { get; set; }
        public int SeasonNumber { get; set; }
        public int EpisodeNumber { get; set; }

        /// <summary>
        /// Return two keys for each episode, one for its id and one for its numbers. Two
        /// files have an episode in common when they share a key.
        /// </summary>
        public static HashSet<string> GetKeys(IEnumerable<StoredEpisode> episodes)
        {
            return episodes.SelectMany(e => new[] { $"id {e.Id}", $"{e.SeasonNumber}x{e.EpisodeNumber}" }).ToHashSet();
        }
    }
}
