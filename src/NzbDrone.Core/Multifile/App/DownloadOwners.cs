using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Multifile.Episodes;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Downloads
{
    public class DownloadOwners : IDownloadOwners
    {
        private readonly ISeriesRepository _seriesRepository;
        private readonly IEpisodeVersionReader _versionReader;
        private readonly IDetectSample _detectSample;

        public DownloadOwners(ISeriesRepository seriesRepository, IEpisodeVersionReader versionReader, IDetectSample detectSample)
        {
            _seriesRepository = seriesRepository;
            _versionReader = versionReader;
            _detectSample = detectSample;
        }

        public List<string> GetPaths(OwnerHistory import, long size)
        {
            var series = _seriesRepository.Find(import.SeriesId);

            if (series == null)
            {
                return new List<string>();
            }

            return _versionReader.GetVersions(series)
                .Where(v => v.Size == size)
                .Select(v => Path.Combine(series.Path, v.RelativePath))
                .ToList();
        }

        public bool IsSample(OwnerHistory import, string path)
        {
            var series = _seriesRepository.Find(import.SeriesId);

            return series != null && _detectSample.IsSample(series, path, false) == DetectSampleResult.Sample;
        }
    }
}
