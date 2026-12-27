using System;
using System.Linq;
using NLog;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Storage;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// Scan every series once after a database is adopted or restored, so second
    /// copies in the folders get a row and are kept.
    /// </summary>
    public class SeriesFirstScanService : IHandle<ApplicationStartedEvent>, IExecute<FirstScanCommand>
    {
        private readonly IFirstScan _firstScan;
        private readonly ISeriesService _seriesService;
        private readonly IDiskScanService _diskScanService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;

        public SeriesFirstScanService(IFirstScan firstScan,
                                     ISeriesService seriesService,
                                     IDiskScanService diskScanService,
                                     IManageCommandQueue commandQueueManager,
                                     Logger logger)
        {
            _firstScan = firstScan;
            _seriesService = seriesService;
            _diskScanService = diskScanService;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        /// <summary>
        /// Queue the scan after CommandQueueManager has read the stored commands in
        /// the same event. In the other order, the new command is read and queued again.
        /// </summary>
        [EventHandleOrder(EventHandleOrder.Last)]
        public void Handle(ApplicationStartedEvent message)
        {
            if (_firstScan.GetState() != null)
            {
                _commandQueueManager.Push(new FirstScanCommand());
            }
        }

        public void Execute(FirstScanCommand message)
        {
            var state = _firstScan.GetState();

            if (state == null)
            {
                return;
            }

            var allSeries = _seriesService.GetAllSeries()
                .Where(m => m.Id > state.LastOwnerId || state.SkippedOwnerIds.Contains(m.Id))
                .OrderBy(m => m.Id)
                .ToList();

            for (var i = 0; i < allSeries.Count; i++)
            {
                _logger.ProgressInfo("Scanning the existing library: {0} of {1}", i + 1, allSeries.Count);
                Scan(allSeries[i]);
            }

            _firstScan.Finish();
        }

        private void Scan(Series series)
        {
            _firstScan.Start(series.Id);

            try
            {
                _diskScanService.Scan(series);
            }
            catch (Exception e)
            {
                _logger.Error(e, "Unable to scan '{0}'", series);
            }
        }
    }
}
