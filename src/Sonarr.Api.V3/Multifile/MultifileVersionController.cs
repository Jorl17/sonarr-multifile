using System.Collections.Generic;
using System.Linq;
using System.Net;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Disk;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;
using Sonarr.Http;
using BadRequestException = Sonarr.Http.REST.BadRequestException;

namespace Sonarr.Api.V3.Multifile
{
    [V3ApiController("multifile")]
    public class MultifileVersionController : Controller
    {
        private readonly ISeriesService _seriesService;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IDeleteMediaFiles _mediaFileDeletionService;
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IEpisodeVersionEditor _versionEditor;
        private readonly IEpisodeService _episodeService;
        private readonly IUpgradableSpecification _upgradableSpecification;
        private readonly ICustomFormatCalculationService _formatCalculator;
        private readonly IDiskProvider _diskProvider;
        private readonly ICopyListService _copyListService;

        public MultifileVersionController(ISeriesService seriesService,
                                          IMediaFileRepository mediaFileRepository,
                                          IDeleteMediaFiles mediaFileDeletionService,
                                          IMultifileFileRepository multifileFileRepository,
                                          IEpisodeVersionReader versionReader,
                                          IEpisodeVersionEditor versionEditor,
                                          IEpisodeService episodeService,
                                          IUpgradableSpecification upgradableSpecification,
                                          ICustomFormatCalculationService formatCalculator,
                                          IDiskProvider diskProvider,
                                          ICopyListService copyListService)
        {
            _seriesService = seriesService;
            _mediaFileRepository = mediaFileRepository;
            _mediaFileDeletionService = mediaFileDeletionService;
            _multifileFileRepository = multifileFileRepository;
            _versionReader = versionReader;
            _versionEditor = versionEditor;
            _episodeService = episodeService;
            _upgradableSpecification = upgradableSpecification;
            _formatCalculator = formatCalculator;
            _diskProvider = diskProvider;
            _copyListService = copyListService;
        }

        [HttpGet("version")]
        [Produces("application/json")]
        public List<EpisodeVersionResource> GetVersions([FromQuery] int seriesId, [FromQuery] int? episodeId = null)
        {
            var series = _seriesService.GetSeries(seriesId);
            var versions = _versionReader.GetVersions(series).Where(v => episodeId == null || v.Items.Contains(episodeId.Value));

            return ToResources(series, versions);
        }

        /// <summary>Return the episodes with more than one file.</summary>
        [HttpGet("overview")]
        [Produces("application/json")]
        public List<EpisodeOverviewResource> GetOverview()
        {
            var seriesIds = _multifileFileRepository.All().Select(f => f.OwnerId).Distinct().ToList();

            return _seriesService.GetSeries(seriesIds)
                .OrderBy(s => s.SortTitle)
                .SelectMany(GetOverview)
                .ToList();
        }

        [HttpPut("version/{id}/keep")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public EpisodeVersionResource SetKeep(string id, [FromBody] KeepResource resource)
        {
            if (resource?.Keep == null)
            {
                throw new BadRequestException("keep must be true or false");
            }

            var (series, version) = Find(id);

            _versionEditor.SetKeep(series.Id, version.RelativePath, resource.Keep.Value, resource.Size ?? version.Size);

            return GetVersion(series.Id, version.RelativePath);
        }

        [HttpPut("version/{id}/copy")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public EpisodeVersionResource SetCopy(string id, [FromBody] CopyChangeResource resource)
        {
            if (resource == null)
            {
                throw new BadRequestException("Request body can't be empty");
            }

            var (series, version) = Find(id);

            _versionEditor.SetCopy(series.Id, version.RelativePath, resource.CopyId);

            return GetVersion(series.Id, version.RelativePath);
        }

        [HttpDelete("version/{id}")]
        public void DeleteVersion(string id)
        {
            var (series, version) = Find(id);

            if (version.IsMain)
            {
                _mediaFileDeletionService.DeleteEpisodeFile(series, version.OfficialFile);
            }
            else
            {
                _versionEditor.Delete(series.Id, version);
            }
        }

        private EpisodeVersionResource GetVersion(int seriesId, string relativePath)
        {
            var series = _seriesService.GetSeries(seriesId);
            var version = _versionReader.GetVersions(series).First(v => RelativePaths.AreSame(v.RelativePath, relativePath));

            return ToResources(series, new[] { version }).Single();
        }

        private IEnumerable<EpisodeOverviewResource> GetOverview(NzbDrone.Core.Tv.Series series)
        {
            return GroupByEpisodes(_versionReader.GetVersions(series))
                .Where(versions => versions.Count > 1)
                .Select(versions => new EpisodeOverviewResource
                {
                    SeriesId = series.Id,
                    Title = series.Title,
                    SeasonNumber = versions.SelectMany(v => v.Episodes).Min(e => e.SeasonNumber),
                    EpisodeNumbers = versions.SelectMany(v => v.Episodes).Select(e => e.EpisodeNumber).Distinct().OrderBy(n => n).ToList(),
                    Versions = ToResources(series, versions)
                })
                .OrderBy(o => o.SeasonNumber)
                .ThenBy(o => o.EpisodeNumbers.First());
        }

        /// <summary>Put versions into one group when they have an episode in common, directly or through another version.</summary>
        private static List<List<EpisodeVersion>> GroupByEpisodes(List<EpisodeVersion> versions)
        {
            var groups = new List<List<EpisodeVersion>>();

            foreach (var version in versions.Where(v => v.Episodes.Any()))
            {
                var related = groups.Where(g => g.Any(v => v.Items.Overlaps(version.Items))).ToList();

                groups = groups.Except(related)
                    .Append(related.SelectMany(g => g).Append(version).ToList())
                    .ToList();
            }

            return groups;
        }

        private List<EpisodeVersionResource> ToResources(NzbDrone.Core.Tv.Series series, IEnumerable<EpisodeVersion> versions)
        {
            var episodes = _episodeService.GetEpisodeBySeries(series.Id);
            var copies = _copyListService.Get();

            return versions
                .OrderByDescending(v => copies.Find(v.CopyId)?.Start)
                .ThenBy(v => v.Episodes.FirstOrDefault()?.SeasonNumber)
                .ThenBy(v => v.Episodes.FirstOrDefault()?.EpisodeNumber)
                .ThenByDescending(v => PictureSizes.GetPixels(v.OfficialFile?.MediaInfo ?? v.StoredFile?.MediaInfo))
                .ThenBy(v => v.RelativePath)
                .Select(v => v.ToResource(series, episodes, _upgradableSpecification, _formatCalculator, _diskProvider))
                .ToList();
        }

        private (NzbDrone.Core.Tv.Series Series, EpisodeVersion Version) Find(string id)
        {
            if (!EpisodeVersionResourceMapper.TryParseId(id, out var isMain, out var number))
            {
                throw new BadRequestException($"'{id}' is not a valid version id");
            }

            var seriesId = isMain ? _mediaFileRepository.Find(number)?.SeriesId : _multifileFileRepository.Find(number)?.OwnerId;
            var series = seriesId.HasValue ? _seriesService.GetSeries(seriesId.Value) : null;
            var version = series == null ? null : _versionReader.GetVersions(series).FirstOrDefault(v => EpisodeVersionResourceMapper.GetId(v) == id);

            if (version == null)
            {
                throw new NzbDroneClientException(HttpStatusCode.NotFound, "This file is not in the library any more. Reload the page");
            }

            return (series, version);
        }
    }
}
