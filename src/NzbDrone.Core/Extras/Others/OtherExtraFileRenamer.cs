using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Extras.Others
{
    public interface IOtherExtraFileRenamer
    {
        void RenameOtherExtraFile(Series series, string path);
    }

    public class OtherExtraFileRenamer : IOtherExtraFileRenamer
    {
        private readonly Logger _logger;
        private readonly IDiskProvider _diskProvider;
        private readonly ISeriesService _seriesService;
        private readonly IOtherExtraFileService _otherExtraFileService;

        public OtherExtraFileRenamer(IOtherExtraFileService otherExtraFileService,
                                     ISeriesService seriesService,
                                     IDiskProvider diskProvider,
                                     Logger logger)
        {
            _logger = logger;
            _diskProvider = diskProvider;
            _seriesService = seriesService;
            _otherExtraFileService = otherExtraFileService;
        }

        public void RenameOtherExtraFile(Series series, string path)
        {
            if (!_diskProvider.FileExists(path))
            {
                return;
            }

            var relativePath = series.Path.GetRelativePath(path);
            var otherExtraFile = _otherExtraFileService.FindByPath(series.Id, relativePath);

            if (otherExtraFile != null)
            {
                var suffix = "-orig";

                while (_diskProvider.FileExists(path + suffix))
                {
                    suffix += "-orig";
                }

                // Rename the file to .*-orig
                _diskProvider.MoveFile(path, path + suffix);
                otherExtraFile.RelativePath = relativePath + suffix;
                otherExtraFile.Extension += suffix;
                _otherExtraFileService.Upsert(otherExtraFile);
            }
        }
    }
}
