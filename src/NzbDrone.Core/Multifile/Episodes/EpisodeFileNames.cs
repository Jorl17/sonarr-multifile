using System;
using System.IO;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeFileNames
    {
        /// <summary>
        /// Return another path for a file that is renamed, when another video of the
        /// series uses the same name with any extension. Return null when the path is
        /// free.
        /// </summary>
        string FindOtherPath(Series series, EpisodeFile episodeFile, string path);
    }

    public class EpisodeFileNames : IEpisodeFileNames
    {
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IVersionFiles _versionFiles;

        public EpisodeFileNames(IEpisodeVersionReader versionReader, IVersionFiles versionFiles)
        {
            _versionReader = versionReader;
            _versionFiles = versionFiles;
        }

        public string FindOtherPath(Series series, EpisodeFile episodeFile, string path)
        {
            var otherVideos = _versionReader.GetNamedVideos(series)
                .Where(v => !RelativePaths.AreSame(v, episodeFile.RelativePath))
                .Select(RelativePaths.WithoutExtension)
                .ToList();

            var currentPath = Path.Combine(series.Path, episodeFile.RelativePath);
            var freePath = FreeName.ForPath(path, candidate => IsFree(series, candidate));

            return freePath == path ? null : freePath;

            bool IsFree(Series owner, string candidate)
            {
                var name = RelativePaths.WithoutExtension(owner.Path.GetRelativePath(candidate));

                return !otherVideos.Any(v => RelativePaths.AreSame(v, name)) &&
                       (string.Equals(candidate, currentPath, StringComparison.OrdinalIgnoreCase) || !_versionFiles.EntryExists(candidate));
            }
        }
    }
}
