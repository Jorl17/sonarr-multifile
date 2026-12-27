using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Extras.Files;
using NzbDrone.Core.Extras.Metadata;
using NzbDrone.Core.Extras.Metadata.Files;
using NzbDrone.Core.Extras.Others;
using NzbDrone.Core.Extras.Subtitles;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeExtraFiles
    {
        /// <summary>
        /// Return the known subtitles, metadata and other extra files that belong to
        /// one of the videos. Call this while the videos are still in the folder.
        /// </summary>
        List<string> FindFor(Series series, List<string> videoPaths);

        /// <summary>
        /// Move extra files to the recycle bin and remove their rows. Without a
        /// recycle bin, or after a failed move, the files stay in the folder.
        /// </summary>
        void Recycle(Series series, List<string> extraPaths);

        /// <summary>
        /// Link each known extra file to a main file only when it belongs to it. In
        /// the official code, every extra file of an episode is linked to the main
        /// file, and linked files are renamed together with it.
        /// </summary>
        void CorrectLinks(int seriesId);
    }

    public class EpisodeExtraFiles : IEpisodeExtraFiles
    {
        /// <summary>
        /// The file id of a subtitle or other extra file that does not belong to a main
        /// file. The columns do not allow null, and 0 is the id of every extra version.
        /// </summary>
        public const int NoMainFile = -1;

        private readonly ISubtitleFileService _subtitleFileService;
        private readonly IMetadataFileService _metadataFileService;
        private readonly IOtherExtraFileService _otherExtraFileService;
        private readonly ISeriesRepository _seriesRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IVersionFiles _versionFiles;
        private readonly Logger _logger;

        public EpisodeExtraFiles(ISubtitleFileService subtitleFileService,
                               IMetadataFileService metadataFileService,
                               IOtherExtraFileService otherExtraFileService,
                               ISeriesRepository seriesRepository,
                               IMediaFileRepository mediaFileRepository,
                               IEpisodeVersionReader versionReader,
                               IRecycleBinPaths recycleBinPaths,
                               IVersionFiles versionFiles,
                               Logger logger)
        {
            _subtitleFileService = subtitleFileService;
            _metadataFileService = metadataFileService;
            _otherExtraFileService = otherExtraFileService;
            _seriesRepository = seriesRepository;
            _mediaFileRepository = mediaFileRepository;
            _versionReader = versionReader;
            _recycleBinPaths = recycleBinPaths;
            _versionFiles = versionFiles;
            _logger = logger;
        }

        public List<string> FindFor(Series series, List<string> videoPaths)
        {
            var allVideos = _versionReader.GetNamedVideos(series);

            return GetKnownFiles(series)
                .Where(extra =>
                {
                    var match = Match(extra, allVideos);

                    return match.Kind == ExtraFileMatchKind.Video && videoPaths.Any(v => RelativePaths.AreSame(v, match.VideoPath));
                })
                .Select(extra => extra.RelativePath)
                .Distinct()
                .ToList();
        }

        public void Recycle(Series series, List<string> extraPaths)
        {
            if (extraPaths.Count == 0)
            {
                return;
            }

            var recycleBin = _recycleBinPaths.Find();

            if (recycleBin == null)
            {
                _logger.Info("Leaving {0} extra files in '{1}', because no recycle bin is available", extraPaths.Count, series.Path);
                return;
            }

            foreach (var extraPath in extraPaths)
            {
                try
                {
                    Recycle(series, recycleBin, extraPath);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _logger.Warn(e, "Unable to move '{0}' to the recycle bin", extraPath);
                }
            }
        }

        public void CorrectLinks(int seriesId)
        {
            var series = _seriesRepository.Get(seriesId);

            CorrectLinks(_subtitleFileService, series, _subtitleFileService.GetFilesBySeries(seriesId));
            CorrectLinks(_otherExtraFileService, series, _otherExtraFileService.GetFilesBySeries(seriesId));
            CorrectLinks(_metadataFileService, series, _metadataFileService.GetFilesBySeries(seriesId).Where(IsForEpisode).ToList());
        }

        private void CorrectLinks<TExtraFile>(IExtraFileService<TExtraFile> service, Series series, List<TExtraFile> extraFiles)
            where TExtraFile : ExtraFile, new()
        {
            if (extraFiles.Count == 0)
            {
                return;
            }

            var mainFiles = _mediaFileRepository.GetFilesBySeries(series.Id);
            var allVideos = _versionReader.GetNamedVideos(series);
            var changed = new List<TExtraFile>();

            // The official cleanup removes metadata rows that share a file id. Null is allowed there.
            int? noLink = typeof(TExtraFile) == typeof(MetadataFile) ? null : NoMainFile;

            foreach (var extraFile in extraFiles)
            {
                var link = FindMainFile(extraFile, mainFiles, allVideos)?.Id ?? noLink;

                if (extraFile.EpisodeFileId != link)
                {
                    extraFile.EpisodeFileId = link;
                    changed.Add(extraFile);
                }
            }

            service.Upsert(changed);
        }

        /// <summary>Return the main file that the extra file belongs to, or null.</summary>
        private static EpisodeFile FindMainFile(ExtraFile extraFile, List<EpisodeFile> mainFiles, List<string> allVideos)
        {
            var match = Match(extraFile, allVideos);

            return match.Kind switch
            {
                ExtraFileMatchKind.Video => mainFiles.FirstOrDefault(f => RelativePaths.AreSame(f.RelativePath, match.VideoPath)),
                ExtraFileMatchKind.None => FindOnlyVideoOfEpisode(extraFile, mainFiles, allVideos),
                ExtraFileMatchKind.Ambiguous => FindMainFileWithMetadata(extraFile, mainFiles, match.VideoPaths),
                _ => throw new NotImplementedException($"Unknown match: {match.Kind}")
            };
        }

        /// <summary>
        /// The app writes metadata only for main files, and it writes the file again after
        /// every scan when the main file has no link. A subtitle or other extra file can
        /// belong to each of the videos, so it gets no link and stays where it is.
        /// </summary>
        private static EpisodeFile FindMainFileWithMetadata(ExtraFile extraFile, List<EpisodeFile> mainFiles, List<string> videoPaths)
        {
            if (extraFile is not MetadataFile)
            {
                return null;
            }

            return mainFiles
                .Where(f => videoPaths.Any(v => RelativePaths.AreSame(v, f.RelativePath)))
                .MaxBy(f => f.Id == extraFile.EpisodeFileId);
        }

        /// <summary>
        /// The official code links an extra file with another name to the main file of
        /// the same episode. We keep that link only when no other video can belong to
        /// the extra file.
        /// </summary>
        private static EpisodeFile FindOnlyVideoOfEpisode(ExtraFile extraFile, List<EpisodeFile> mainFiles, List<string> allVideos)
        {
            var mainFile = mainFiles.FirstOrDefault(f => f.Id == extraFile.EpisodeFileId);
            var parsedExtra = Parser.Parser.ParsePath(extraFile.RelativePath);
            var parsedMain = mainFile == null ? null : Parser.Parser.ParsePath(mainFile.RelativePath);

            if (parsedExtra == null || parsedMain == null || !IsSameEpisode(parsedExtra, parsedMain))
            {
                return null;
            }

            var isOnlyVideo = allVideos
                .Where(v => !RelativePaths.AreSame(v, mainFile.RelativePath))
                .Select(Parser.Parser.ParsePath)
                .All(v => v != null && !MayShareEpisode(v, parsedMain));

            return isOnlyVideo ? mainFile : null;
        }

        private static bool IsSameEpisode(ParsedEpisodeInfo first, ParsedEpisodeInfo second)
        {
            return first.SeasonNumber == second.SeasonNumber &&
                   first.EpisodeNumbers.SequenceEqual(second.EpisodeNumbers) &&
                   first.AbsoluteEpisodeNumbers.SequenceEqual(second.AbsoluteEpisodeNumbers) &&
                   first.AirDate == second.AirDate;
        }

        private static bool MayShareEpisode(ParsedEpisodeInfo first, ParsedEpisodeInfo second)
        {
            if (first.EpisodeNumbers.Empty() || second.EpisodeNumbers.Empty())
            {
                return true;
            }

            return first.SeasonNumber == second.SeasonNumber && first.EpisodeNumbers.Intersect(second.EpisodeNumbers).Any();
        }

        /// <summary>
        /// Kodi episode pictures have "-thumb" between the name of the video and the
        /// extension.
        /// </summary>
        private static ExtraFileMatch Match(ExtraFile extraFile, List<string> allVideos)
        {
            const string thumbSuffix = "-thumb";

            var name = RelativePaths.WithoutExtension(extraFile.RelativePath);
            var isThumb = extraFile is MetadataFile { Type: MetadataType.EpisodeImage } && name.EndsWith(thumbSuffix);
            var path = isThumb ? name[..^thumbSuffix.Length] + Path.GetExtension(extraFile.RelativePath) : extraFile.RelativePath;

            return ExtraFileMatcher.Match(path, allVideos);
        }

        private static bool IsForEpisode(MetadataFile file)
        {
            return file.Type is MetadataType.EpisodeMetadata or MetadataType.EpisodeImage;
        }

        private void Recycle(Series series, RecycleBin recycleBin, string extraPath)
        {
            var path = Path.Combine(series.Path, extraPath);

            if (_versionFiles.EntryExists(path))
            {
                var recycleBinPath = _recycleBinPaths.GetFreePath(recycleBin, series.Path, extraPath, Enumerable.Empty<string>());

                _versionFiles.RefreshDate(path);
                _versionFiles.Move(path, recycleBinPath);
            }

            DeleteRows(_subtitleFileService, series, extraPath);
            DeleteRows(_metadataFileService, series, extraPath);
            DeleteRows(_otherExtraFileService, series, extraPath);
        }

        private IEnumerable<ExtraFile> GetKnownFiles(Series series)
        {
            return _subtitleFileService.GetFilesBySeries(series.Id).Cast<ExtraFile>()
                .Concat(_metadataFileService.GetFilesBySeries(series.Id))
                .Concat(_otherExtraFileService.GetFilesBySeries(series.Id));
        }

        private static void DeleteRows<TExtraFile>(IExtraFileService<TExtraFile> service, Series series, string extraPath)
            where TExtraFile : ExtraFile, new()
        {
            var ids = service.GetFilesBySeries(series.Id).Where(f => f.RelativePath == extraPath).Select(f => f.Id);

            service.DeleteMany(ids.ToList());
        }
    }
}
