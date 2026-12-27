using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;
using Sonarr.Http;
using Sonarr.Http.REST;

namespace Sonarr.Api.V3.Multifile
{
    public class MultifileStatusResource
    {
        public FirstScanResource FirstScan { get; set; }
        public bool RecycleBinSet { get; set; }
        public List<BlockedOwnerResource> BlockedOwners { get; set; }
        public List<VanishedFileResource> VanishedFiles { get; set; }
        public List<WarningResource> Warnings { get; set; }
        public string Version { get; set; }
        public string ModifiedBuild { get; set; }
    }

    public class FirstScanResource
    {
        public bool Running { get; set; }
        public int Done { get; set; }
        public int Total { get; set; }
    }

    /// <summary>A series for which we refuse automatic grabs or every import.</summary>
    public class BlockedOwnerResource
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public string Reason { get; set; }
    }

    public class VanishedFileResource
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public string RelativePath { get; set; }
    }

    /// <summary>An interrupted import that we closed because files were changed in the meantime.</summary>
    public class WarningResource
    {
        public int Id { get; set; }
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public string Message { get; set; }
    }

    public class KeepAllResource
    {
        /// <summary>The number of files that were replaceable before.</summary>
        public int Changed { get; set; }
    }

    public class PrepareForOfficialResource
    {
        public List<string> Changes { get; set; }
        public List<string> ExtraFiles { get; set; }
        public bool RecycleBinSet { get; set; }
    }

    [V3ApiController("multifile")]
    public class MultifileStatusController : Controller
    {
        private readonly ISeriesService _seriesService;
        private readonly IFirstScan _firstScan;
        private readonly IRecycleBinPaths _recycleBinPaths;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IMultifileStateRepository _stateRepository;
        private readonly IEpisodeVersionEditor _versionEditor;
        private readonly IPrepareForOfficialService _prepareForOfficialService;

        public MultifileStatusController(ISeriesService seriesService,
                                         IFirstScan firstScan,
                                         IRecycleBinPaths recycleBinPaths,
                                         IEpisodeReconciler reconciler,
                                         IMultifileStateRepository stateRepository,
                                         IEpisodeVersionEditor versionEditor,
                                         IPrepareForOfficialService prepareForOfficialService)
        {
            _seriesService = seriesService;
            _firstScan = firstScan;
            _recycleBinPaths = recycleBinPaths;
            _reconciler = reconciler;
            _stateRepository = stateRepository;
            _versionEditor = versionEditor;
            _prepareForOfficialService = prepareForOfficialService;
        }

        [HttpGet("status")]
        [Produces("application/json")]
        public MultifileStatusResource GetStatus()
        {
            var state = _firstScan.GetState();
            var seriesIds = _seriesService.GetAllSeriesPaths().Keys.ToList();
            var vanishedFiles = _stateRepository.GetAllVanishedFiles();
            var openImports = _reconciler.GetBlockedSeriesIds();
            var skipped = state is { HasFinished: true } ? state.SkippedOwnerIds.ToList() : new List<int>();
            var waiting = vanishedFiles.Where(f => f.File.BlocksAutomatic).Select(f => f.OwnerId).Distinct().ToList();
            var warnings = _stateRepository.GetWarnings();
            var listedIds = vanishedFiles.Select(f => f.OwnerId).Concat(openImports).Concat(skipped).Concat(warnings.Select(w => w.OwnerId)).Distinct();
            var allSeries = _seriesService.GetSeries(listedIds.Intersect(seriesIds).ToList()).ToDictionary(s => s.Id);

            return new MultifileStatusResource
            {
                FirstScan = GetFirstScan(state, seriesIds),
                RecycleBinSet = _recycleBinPaths.Find() != null,
                BlockedOwners = Block(allSeries, openImports, "An earlier import is not finished or a disk is missing. Check that the disk of the series and the recycle bin are mounted, then scan the series")
                    .Concat(Block(allSeries, skipped, "The folder could not be scanned, so automatic grabs wait. Check the disk, then scan the series"))
                    .Concat(Block(allSeries, waiting, "A file disappeared from the disk, so automatic grabs wait. Restore the file, pick a release or remove the entry"))
                    .ToList(),
                VanishedFiles = vanishedFiles.Where(f => allSeries.ContainsKey(f.OwnerId)).Select(f => new VanishedFileResource
                {
                    SeriesId = f.OwnerId,
                    Title = allSeries[f.OwnerId].Title,
                    RelativePath = f.File.RelativePath
                }).ToList(),
                Warnings = warnings.Select(w => new WarningResource
                {
                    Id = w.Id,
                    SeriesId = w.OwnerId,
                    Title = allSeries.GetValueOrDefault(w.OwnerId)?.Title,
                    Message = w.Value
                }).ToList(),
                Version = BuildInfo.Version.ToString(),
                ModifiedBuild = NzbDrone.Common.EnvironmentInfo.ModifiedBuild.Name
            };
        }

        [HttpPost("actions/keep-all")]
        [Produces("application/json")]
        public KeepAllResource KeepAll()
        {
            return new KeepAllResource { Changed = _versionEditor.KeepAll() };
        }

        [HttpPost("actions/prepare-for-official")]
        [Produces("application/json")]
        public PrepareForOfficialResource PrepareForOfficial()
        {
            var result = _prepareForOfficialService.Prepare();

            return new PrepareForOfficialResource
            {
                Changes = result.Changes,
                ExtraFiles = result.ExtraFiles,
                RecycleBinSet = true
            };
        }

        /// <summary>Remove the entry of a missing file, so automatic grabs for the series can continue.</summary>
        [HttpDelete("vanished")]
        public void DeleteVanishedFile([FromQuery] int seriesId, [FromQuery] string relativePath)
        {
            if (relativePath.IsNullOrWhiteSpace())
            {
                throw new BadRequestException("relativePath must be provided");
            }

            _versionEditor.RemoveVanishedFile(seriesId, relativePath);
        }

        [HttpDelete("warning/{id:int}")]
        public void DeleteWarning(int id)
        {
            _stateRepository.DeleteWarning(id);
        }

        private static FirstScanResource GetFirstScan(FirstScanState state, List<int> seriesIds)
        {
            return new FirstScanResource
            {
                Running = state is { HasFinished: false },
                Done = state == null ? seriesIds.Count : seriesIds.Count(id => (state.HasFinished || id <= state.LastOwnerId) && !state.SkippedOwnerIds.Contains(id)),
                Total = seriesIds.Count
            };
        }

        private static IEnumerable<BlockedOwnerResource> Block(Dictionary<int, NzbDrone.Core.Tv.Series> allSeries, List<int> seriesIds, string reason)
        {
            return seriesIds.Where(allSeries.ContainsKey).Select(id => new BlockedOwnerResource { SeriesId = id, Title = allSeries[id].Title, Reason = reason });
        }
    }
}
