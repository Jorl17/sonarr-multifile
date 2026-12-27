using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Disk;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using Sonarr.Api.V3.CustomFormats;
using Sonarr.Api.V3.EpisodeFiles;

namespace Sonarr.Api.V3.Multifile
{
    public class EpisodeVersionResource
    {
        /// <summary>For example "main-12" with the id of the official episode file, or "extra-7" with the id in our table.</summary>
        public string Id { get; set; }

        public int SeriesId { get; set; }
        public List<int> EpisodeIds { get; set; }
        public bool IsMain { get; set; }
        public string RelativePath { get; set; }
        public string Path { get; set; }
        public long Size { get; set; }
        public DateTime DateAdded { get; set; }

        /// <summary>Null when the copy is unknown.</summary>
        public int? CopyId { get; set; }

        public bool CopySetByUser { get; set; }
        public bool Keep { get; set; }
        public QualityModel Quality { get; set; }
        public List<CustomFormatResource> CustomFormats { get; set; }
        public int? CustomFormatScore { get; set; }
        public List<Language> Languages { get; set; }
        public string ReleaseGroup { get; set; }
        public MediaInfoResource MediaInfo { get; set; }
        public bool Missing { get; set; }
    }

    /// <summary>Episodes with more than one file. They are together when one file contains several of them.</summary>
    public class EpisodeOverviewResource
    {
        public int SeriesId { get; set; }
        public string Title { get; set; }
        public int SeasonNumber { get; set; }
        public List<int> EpisodeNumbers { get; set; }
        public List<EpisodeVersionResource> Versions { get; set; }
    }

    public class KeepResource
    {
        public bool? Keep { get; set; }

        /// <summary>The size of the file on the page. We do not turn Keep off for another file.</summary>
        public long? Size { get; set; }
    }

    public class CopyChangeResource
    {
        /// <summary>Null to use the picture size again.</summary>
        public int? CopyId { get; set; }
    }

    public static class EpisodeVersionResourceMapper
    {
        private const string MainPrefix = "main-";
        private const string ExtraPrefix = "extra-";

        public static EpisodeVersionResource ToResource(this EpisodeVersion version, NzbDrone.Core.Tv.Series series, List<Episode> seriesEpisodes, IUpgradableSpecification upgradableSpecification, ICustomFormatCalculationService formatCalculator, IDiskProvider diskProvider)
        {
            var episodes = seriesEpisodes.Where(e => version.Items.Contains(e.Id)).ToList();
            var episodeFile = version.OfficialFile ?? EpisodeFileMapper.ToEpisodeFile(version.StoredFile, series, episodes);
            var fileResource = episodeFile.ToResource(series, upgradableSpecification, formatCalculator);

            return new EpisodeVersionResource
            {
                Id = GetId(version),
                SeriesId = series.Id,
                EpisodeIds = episodes.Select(e => e.Id).ToList(),
                IsMain = version.IsMain,
                RelativePath = version.RelativePath,
                Path = fileResource.Path,
                Size = version.Size,
                DateAdded = fileResource.DateAdded,
                CopyId = version.CopyId,
                CopySetByUser = version.StoredFile?.CopyId != null,
                Keep = !version.IsReplaceable,
                Quality = fileResource.Quality,
                CustomFormats = fileResource.CustomFormats,
                CustomFormatScore = fileResource.CustomFormatScore,
                Languages = fileResource.Languages,
                ReleaseGroup = fileResource.ReleaseGroup,
                MediaInfo = fileResource.MediaInfo,
                Missing = !diskProvider.FileExists(fileResource.Path)
            };
        }

        public static string GetId(EpisodeVersion version)
        {
            return version.IsMain ? MainPrefix + version.OfficialFile.Id : ExtraPrefix + version.StoredFile.Id;
        }

        /// <summary>Split an id into the kind and the number, or return false when it is not valid.</summary>
        public static bool TryParseId(string id, out bool isMain, out int number)
        {
            isMain = id.StartsWith(MainPrefix, StringComparison.Ordinal);
            number = 0;

            return (isMain || id.StartsWith(ExtraPrefix, StringComparison.Ordinal)) &&
                   int.TryParse(id[(isMain ? MainPrefix : ExtraPrefix).Length..], out number);
        }
    }
}
