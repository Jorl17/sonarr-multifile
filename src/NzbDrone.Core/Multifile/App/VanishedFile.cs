using System.Collections.Generic;

namespace NzbDrone.Core.Multifile.Storage
{
    public partial class VanishedFile
    {
        public List<StoredEpisode> Episodes { get; set; } = new List<StoredEpisode>();

        /// <summary>The details of the file. We store them again when the same file returns.</summary>
        public MultifileFile Details { get; set; }
    }
}
