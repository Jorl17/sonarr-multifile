using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeVersionReader
    {
        /// <summary>Return every main file and extra version of a series.</summary>
        List<EpisodeVersion> GetVersions(Series series);

        /// <summary>
        /// Return the relative paths of the videos that a scan would import and that
        /// we cannot link to an episode yet, when they can belong to one of the
        /// seasons.
        /// </summary>
        List<string> GetUnknownVideos(Series series, List<EpisodeVersion> versions, HashSet<int> seasonNumbers);

        /// <summary>
        /// Return the relative path of every video that uses a name in the folder:
        /// the files on disk, the stored files and the vanished ones.
        /// </summary>
        List<string> GetNamedVideos(Series series);
    }

    public class EpisodeVersionReader : IEpisodeVersionReader
    {
        private readonly IEpisodeRepository _episodeRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly Lazy<IDiskScanService> _diskScanService;
        private readonly IParsingService _parsingService;
        private readonly IBuildFileNames _buildFileNames;
        private readonly IVersionFiles _versionFiles;
        private readonly ICopyRepository _copyRepository;

        public EpisodeVersionReader(IEpisodeRepository episodeRepository,
                                    IMediaFileRepository mediaFileRepository,
                                    IMultifileFileRepository multifileFileRepository,
                                    IMultifileStateRepository stateRepository,
                                    Lazy<IDiskScanService> diskScanService,
                                    IParsingService parsingService,
                                    IBuildFileNames buildFileNames,
                                    IVersionFiles versionFiles,
                                    ICopyRepository copyRepository)
        {
            _episodeRepository = episodeRepository;
            _mediaFileRepository = mediaFileRepository;
            _multifileFileRepository = multifileFileRepository;
            _stateRepository = stateRepository;
            _diskScanService = diskScanService;
            _parsingService = parsingService;
            _buildFileNames = buildFileNames;
            _versionFiles = versionFiles;
            _copyRepository = copyRepository;
        }

        public List<EpisodeVersion> GetVersions(Series series)
        {
            var episodes = new SeriesEpisodes(_episodeRepository.GetEpisodes(series.Id));
            var officialFiles = _mediaFileRepository.GetFilesBySeries(series.Id);
            var storedFiles = _multifileFileRepository.GetByOwner(series.Id);
            var copies = _copyRepository.GetList();

            var mainVersions = officialFiles.Select(officialFile => CreateVersion(series, officialFile, storedFiles, episodes, copies)).ToList();

            var extraVersions = storedFiles
                .Where(s => !officialFiles.Any(o => RelativePaths.AreSame(o.RelativePath, s.RelativePath)))
                .Select(storedFile => CreateVersion(series, storedFile, storedFiles, episodes, copies));

            return mainVersions.Concat(extraVersions).ToList();
        }

        public List<string> GetUnknownVideos(Series series, List<EpisodeVersion> versions, HashSet<int> seasonNumbers)
        {
            var withoutEpisodes = versions.Where(v => v.Episodes.Count == 0).Select(v => v.RelativePath);
            var withoutRow = Enumerable.Empty<string>();

            if (_versionFiles.FolderExists(series.Path))
            {
                var videos = _diskScanService.Value.FilterPaths(series.Path, _diskScanService.Value.GetVideoFiles(series.Path));

                withoutRow = videos.Select(series.Path.GetRelativePath)
                    .Where(path => !versions.Any(v => RelativePaths.AreSame(v.RelativePath, path)));
            }

            return withoutEpisodes.Concat(withoutRow)
                .Where(path => CanBelongTo(Path.Combine(series.Path, path), series, seasonNumbers))
                .ToList();
        }

        public List<string> GetNamedVideos(Series series)
        {
            var videosOnDisk = _versionFiles.FolderExists(series.Path)
                ? _diskScanService.Value.GetVideoFiles(series.Path).Select(series.Path.GetRelativePath)
                : Enumerable.Empty<string>();

            return videosOnDisk
                .Where(path => !path.StartsWith(ReplacementRecordStore.FolderName + Path.DirectorySeparatorChar))
                .Concat(_mediaFileRepository.GetFilesBySeries(series.Id).Select(f => f.RelativePath))
                .Concat(_multifileFileRepository.GetByOwner(series.Id).Select(f => f.RelativePath))
                .Concat(_stateRepository.GetVanishedFiles(series.Id).Values.Select(f => f.RelativePath))
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Return whether the video can belong to one of the seasons. Without a season
        /// in the name, the season folder decides. When a name has only an absolute
        /// number or a date that we cannot find, the video can belong to any season.
        /// </summary>
        private bool CanBelongTo(string path, Series series, HashSet<int> seasonNumbers)
        {
            var isInSeasonFolder = series.SeasonFolder &&
                                   seasonNumbers.Any(s => _buildFileNames.BuildSeasonPath(series, s).IsParentPath(path));

            if (isInSeasonFolder)
            {
                return true;
            }

            var parsed = Parser.Parser.ParsePath(path);

            if (parsed == null)
            {
                return false;
            }

            var episodes = _parsingService.GetEpisodes(parsed, series, false);

            if (episodes.Any())
            {
                return episodes.Any(e => seasonNumbers.Contains(e.SeasonNumber));
            }

            return parsed.IsAbsoluteNumbering || parsed.IsDaily || seasonNumbers.Contains(parsed.SeasonNumber);
        }

        private EpisodeVersion CreateVersion(Series series, EpisodeFile officialFile, List<MultifileFile> storedFiles, SeriesEpisodes episodes, CopyList copies)
        {
            var samePath = storedFiles.Where(s => RelativePaths.AreSame(s.RelativePath, officialFile.RelativePath)).ToList();
            var storedFile = samePath.FirstOrDefault(s => s.Size == officialFile.Size);
            var linkedEpisodes = episodes.LinkedTo(officialFile.Id);
            var linkedIds = linkedEpisodes.Select(e => e.Id).ToHashSet();
            var hasStoredEpisodes = storedFile != null && linkedIds.SetEquals(storedFile.Episodes.Select(e => e.Id));

            var allEpisodes = linkedEpisodes.Select(SeriesEpisodes.ToStored)
                .Concat(storedFile?.Episodes ?? new List<StoredEpisode>())
                .DistinctBy(e => (e.SeasonNumber, e.EpisodeNumber))
                .ToList();

            var items = GetItems(allEpisodes, episodes);
            var copyId = copies.GetCopyId(storedFile?.CopyId, officialFile.MediaInfo);

            return new EpisodeVersion
            {
                RelativePath = officialFile.RelativePath,
                Items = items,
                Episodes = allEpisodes,
                HasEveryEpisode = linkedIds.Count > 0 && linkedIds.SetEquals(items),
                CopyId = copyId,
                IsMain = true,
                IsMarked = storedFile is { Replaceable: true },
                IsReplaceable = copyId != null && storedFile is { Replaceable: true } && hasStoredEpisodes && samePath.Count == 1 && IsOnDisk(series, storedFile),
                Size = officialFile.Size,
                OfficialFile = officialFile,
                StoredFile = storedFile
            };
        }

        private EpisodeVersion CreateVersion(Series series, MultifileFile storedFile, List<MultifileFile> storedFiles, SeriesEpisodes episodes, CopyList copies)
        {
            var isOnlyRow = storedFiles.Count(s => RelativePaths.AreSame(s.RelativePath, storedFile.RelativePath)) == 1;
            var hasEveryEpisode = storedFile.Episodes.Any() && storedFile.Episodes.All(e => episodes.Contains(e.Id));
            var copyId = copies.GetCopyId(storedFile.CopyId, storedFile.MediaInfo);

            return new EpisodeVersion
            {
                RelativePath = storedFile.RelativePath,
                Items = GetItems(storedFile.Episodes, episodes),
                Episodes = storedFile.Episodes,
                HasEveryEpisode = hasEveryEpisode,
                CopyId = copyId,
                IsMain = false,
                IsMarked = storedFile.Replaceable,
                IsReplaceable = copyId != null && storedFile.Replaceable && hasEveryEpisode && isOnlyRow && IsOnDisk(series, storedFile),
                Size = storedFile.Size,
                StoredFile = storedFile
            };
        }

        private static HashSet<int> GetItems(List<StoredEpisode> stored, SeriesEpisodes episodes)
        {
            return stored.Select(s => episodes.Find(s)?.Id ?? s.Id).ToHashSet();
        }

        private bool IsOnDisk(Series series, MultifileFile storedFile)
        {
            return _versionFiles.HasSize(Path.Combine(series.Path, storedFile.RelativePath), storedFile.Size);
        }
    }
}
