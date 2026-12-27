using System.IO;
using System.Linq;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface ISeriesLibraryFiles
    {
        /// <summary>
        /// Return whether the path leads to a file of the library, also through a link or
        /// another mount. Return true when we cannot find out.
        /// </summary>
        bool Contains(string path);
    }

    public class SeriesLibraryFiles : ISeriesLibraryFiles
    {
        private readonly IRootFolderService _rootFolderService;
        private readonly ISeriesRepository _seriesRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IVersionFiles _versionFiles;
        private readonly IFileIdentities _identities;

        public SeriesLibraryFiles(IRootFolderService rootFolderService,
                                  ISeriesRepository seriesRepository,
                                  IMediaFileRepository mediaFileRepository,
                                  IMultifileFileRepository multifileFileRepository,
                                  IVersionFiles versionFiles,
                                  IFileIdentities identities)
        {
            _rootFolderService = rootFolderService;
            _seriesRepository = seriesRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _versionFiles = versionFiles;
            _identities = identities;
        }

        public bool Contains(string path)
        {
            var realPath = LinkResolver.Resolve(path);

            return realPath == null || IsInLibraryFolder(realPath) || IsKnownFile(realPath);
        }

        private bool IsInLibraryFolder(string path)
        {
            return _rootFolderService.All().Select(r => r.Path)
                .Concat(_seriesRepository.AllSeriesPaths().Values)
                .Where(_versionFiles.FolderExists)
                .Any(folder => _identities.IsInside(folder, path) != false);
        }

        /// <summary>
        /// Compare the file with every known file. When a season folder is also mounted
        /// at another place, no parent folder of that place is a library folder.
        /// </summary>
        private bool IsKnownFile(string path)
        {
            var seriesPaths = _seriesRepository.AllSeriesPaths();

            return _mediaFileRepository.All().Select(f => (f.SeriesId, f.RelativePath))
                .Concat(_multifileFileRepository.All().Select(f => (SeriesId: f.OwnerId, f.RelativePath)))
                .Where(f => seriesPaths.ContainsKey(f.SeriesId))
                .Select(f => Path.Combine(seriesPaths[f.SeriesId], f.RelativePath))
                .Where(_versionFiles.EntryExists)
                .Any(knownPath => _identities.IsSameEntry(knownPath, path) != false);
        }
    }
}
