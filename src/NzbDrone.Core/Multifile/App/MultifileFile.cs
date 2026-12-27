using System.Collections.Generic;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Multifile.Storage
{
    public partial class MultifileFile
    {
        /// <summary>
        /// All episodes in the file, also the ones that are not in the database any
        /// more. A main file also has a row when some of them are not linked to it.
        /// </summary>
        public List<StoredEpisode> Episodes { get; set; } = new List<StoredEpisode>();

        public string ReleaseHash { get; set; }
        public ReleaseType ReleaseType { get; set; }
    }
}
