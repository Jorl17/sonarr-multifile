using System;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Multifile.Files;
using NzbDrone.Core.Multifile.Storage;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeRenames
    {
        /// <summary>
        /// Lock the series for a rename, and link only the extra files that belong to
        /// the main file, so only those are renamed with it.
        /// </summary>
        IDisposable Start(int seriesId);
    }

    public class EpisodeRenames : IEpisodeRenames, IHandle<EpisodeFileRenamedEvent>
    {
        private readonly IMultifileFileRepository _multifileFileRepository;
        private readonly IEpisodeReconciler _reconciler;
        private readonly IEpisodeExtraFiles _extraFiles;
        private readonly IOwnerLocks _ownerLocks;

        public EpisodeRenames(IMultifileFileRepository multifileFileRepository,
                            IEpisodeReconciler reconciler,
                            IEpisodeExtraFiles extraFiles,
                            IOwnerLocks ownerLocks)
        {
            _multifileFileRepository = multifileFileRepository;
            _reconciler = reconciler;
            _extraFiles = extraFiles;
            _ownerLocks = ownerLocks;
        }

        public IDisposable Start(int seriesId)
        {
            var ownerLock = _ownerLocks.Enter(seriesId);

            try
            {
                _reconciler.Reconcile(seriesId);
                _extraFiles.CorrectLinks(seriesId);

                return ownerLock;
            }
            catch
            {
                ownerLock.Dispose();
                throw;
            }
        }

        public void Handle(EpisodeFileRenamedEvent message)
        {
            var series = message.Series;
            var previousPath = series.Path.GetRelativePath(message.OriginalPath);

            var storedFile = _multifileFileRepository.GetByOwner(series.Id)
                .FirstOrDefault(f => RelativePaths.AreSame(f.RelativePath, previousPath));

            if (storedFile == null)
            {
                return;
            }

            storedFile.RelativePath = message.EpisodeFile.RelativePath;
            _multifileFileRepository.Update(storedFile);
        }
    }
}
