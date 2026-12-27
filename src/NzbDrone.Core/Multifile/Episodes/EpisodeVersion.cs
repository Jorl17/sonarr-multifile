using System.Collections.Generic;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>A video file of a series, with its rows in the official table and in ours.</summary>
    public class EpisodeVersion : ExistingVersion
    {
        public long Size { get; set; }

        /// <summary>The official row, or null for an extra version.</summary>
        public EpisodeFile OfficialFile { get; set; }

        /// <summary>Our row, or null for a kept main file.</summary>
        public MultifileFile StoredFile { get; set; }

        /// <summary>All episodes in the file, also the ones that are not in the database any more.</summary>
        public List<StoredEpisode> Episodes { get; set; } = new ();

        /// <summary>
        /// Whether all episodes in the file are in the database and, for a main file,
        /// linked to it. Without that, the file must be kept.
        /// </summary>
        public bool HasEveryEpisode { get; set; }
    }
}
