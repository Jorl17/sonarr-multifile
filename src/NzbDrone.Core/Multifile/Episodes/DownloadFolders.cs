using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Multifile.Downloads;

namespace NzbDrone.Core.Multifile.Episodes
{
    public static class DownloadFolders
    {
        /// <summary>
        /// Return whether the folder has only samples after the import. The official
        /// check is not enough, because it takes every short video for a sample.
        /// </summary>
        public static bool HasOnlySamples(string folder, IEnumerable<ImportResult> results)
        {
            return DownloadFolder.HasOnlySamples(folder, results.Select(r => r.ImportDecision).Where(IsRefusedSample).Select(d => d.LocalEpisode.Path));
        }

        private static bool IsRefusedSample(ImportDecision decision)
        {
            return !decision.Approved && decision.Rejections.All(r => r.Reason == ImportRejectionReason.Sample);
        }
    }
}
