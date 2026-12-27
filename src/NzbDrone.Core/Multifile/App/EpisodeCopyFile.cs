using System.Collections.Generic;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Episodes
{
    public class EpisodeCopyFile : CopyFile
    {
        /// <summary>The episodes that are linked to the file and the ones that we stored for it.</summary>
        public List<StoredEpisode> Episodes { get; set; }
    }
}
