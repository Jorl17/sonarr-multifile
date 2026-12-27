using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;
using Sonarr.Http;
using Sonarr.Http.REST;

namespace Sonarr.Api.V3.Multifile
{
    public class CopyResource
    {
        /// <summary>Null for a new copy in a request.</summary>
        public int? Id { get; set; }

        public string Name { get; set; }

        /// <summary>2160, 1080, 720, or 0 for the lowest.</summary>
        public int Start { get; set; }

        /// <summary>The start of the next higher copy, or null for the highest one.</summary>
        public int? UpTo { get; set; }
    }

    public class CopyListResource
    {
        public string Token { get; set; }
        public List<CopyResource> Copies { get; set; }
    }

    public class CopyPreviewResource
    {
        public string Token { get; set; }

        /// <summary>The first files that are in another copy afterwards.</summary>
        public List<CopyPreviewFileResource> ChangesCopy { get; set; }

        /// <summary>The first files that are replaceable at the moment and kept afterwards.</summary>
        public List<CopyPreviewFileResource> BecomesKept { get; set; }

        public int TotalChangesCopy { get; set; }
        public int TotalBecomesKept { get; set; }
    }

    public class CopyPreviewFileResource
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }

        /// <summary>Null when we know no episode of the file.</summary>
        public int? SeasonNumber { get; set; }

        public List<int> EpisodeNumbers { get; set; }
        public string RelativePath { get; set; }
        public int? FromCopyId { get; set; }

        /// <summary>The name of the copy after the change. A new copy has no id yet.</summary>
        public string ToName { get; set; }
    }

    [V3ApiController("multifile/copy")]
    public class MultifileCopyController : Controller
    {
        private const int MaximumFiles = 200;

        private readonly ICopyListService _copyListService;
        private readonly ISeriesService _seriesService;

        public MultifileCopyController(ICopyListService copyListService, ISeriesService seriesService)
        {
            _copyListService = copyListService;
            _seriesService = seriesService;
        }

        [HttpGet]
        [Produces("application/json")]
        public List<CopyResource> GetCopies()
        {
            return ToResource(_copyListService.Get());
        }

        [HttpPost("preview")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public CopyPreviewResource Preview([FromBody] CopyListResource resource)
        {
            var change = _copyListService.Preview(ToModel(resource));
            var titles = _seriesService.GetAllSeries().ToDictionary(s => s.Id, s => s.Title);

            return new CopyPreviewResource
            {
                Token = change.Token,
                ChangesCopy = Sort(change.Moves, m => m.File, titles).Take(MaximumFiles).Select(m => ToResource(m.File, titles, m)).ToList(),
                BecomesKept = Sort(change.BecomesKept, f => f, titles).Take(MaximumFiles).Select(f => ToResource(f, titles, null)).ToList(),
                TotalChangesCopy = change.Moves.Count,
                TotalBecomesKept = change.BecomesKept.Count
            };
        }

        [HttpPut]
        [Consumes("application/json")]
        [Produces("application/json")]
        public List<CopyResource> Update([FromBody] CopyListResource resource)
        {
            return ToResource(_copyListService.Save(ToModel(resource), resource.Token));
        }

        private static IEnumerable<T> Sort<T>(IEnumerable<T> items, Func<T, CopyFile> getFile, Dictionary<int, string> titles)
        {
            return items
                .OrderBy(i => titles.GetValueOrDefault(getFile(i).OwnerId), StringComparer.OrdinalIgnoreCase)
                .ThenBy(i => getFile(i).OwnerId)
                .ThenBy(i => GetFirstEpisode(getFile(i))?.SeasonNumber)
                .ThenBy(i => GetFirstEpisode(getFile(i))?.EpisodeNumber)
                .ThenByDescending(i => PictureSizes.GetPixels(getFile(i).MediaInfo))
                .ThenBy(i => getFile(i).RelativePath, StringComparer.OrdinalIgnoreCase);
        }

        private static StoredEpisode GetFirstEpisode(CopyFile file)
        {
            return ((EpisodeCopyFile)file).Episodes.OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).FirstOrDefault();
        }

        private static List<MultifileCopy> ToModel(CopyListResource resource)
        {
            if (resource?.Copies == null || resource.Copies.Contains(null))
            {
                throw new BadRequestException("copies can't be empty or contain null");
            }

            return resource.Copies.Select(c => new MultifileCopy { Id = c.Id ?? 0, Name = c.Name, Start = (CopyStart)c.Start }).ToList();
        }

        private static List<CopyResource> ToResource(CopyList list)
        {
            return list.Copies.Select(c => new CopyResource
            {
                Id = c.Id,
                Name = c.Name,
                Start = (int)c.Start,
                UpTo = (int?)list.GetRange(c).UpTo
            }).ToList();
        }

        private static CopyPreviewFileResource ToResource(CopyFile file, Dictionary<int, string> titles, CopyMove move)
        {
            var episodes = ((EpisodeCopyFile)file).Episodes;

            return new CopyPreviewFileResource
            {
                SeriesId = file.OwnerId,
                Title = titles.GetValueOrDefault(file.OwnerId),
                SeasonNumber = episodes.FirstOrDefault()?.SeasonNumber,
                EpisodeNumbers = episodes.Select(e => e.EpisodeNumber).Distinct().OrderBy(n => n).ToList(),
                RelativePath = file.RelativePath,
                FromCopyId = move?.From?.Id,
                ToName = move?.To?.Name
            };
        }
    }
}
