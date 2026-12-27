using System;
using NzbDrone.Core.Multifile.Decisions;

namespace NzbDrone.Core.Multifile.Episodes
{
    /// <summary>
    /// The import of one file, from the moment its files are in place until the
    /// rows and the history are complete. The series stays locked until Dispose.
    /// </summary>
    public sealed class EpisodeVersionImport : IDisposable
    {
        private readonly Action _complete;
        private readonly Action<bool> _release;
        private bool _isCompleted;

        /// <param name="outcome">Whether the new file is the main file or an extra version.</param>
        /// <param name="complete">Closes the operation record.</param>
        /// <param name="release">Releases the lock. The argument is true when the import was completed.</param>
        public EpisodeVersionImport(ReplacementOutcome outcome, Action complete, Action<bool> release)
        {
            IsExtraVersion = outcome == ReplacementOutcome.Extra;
            _complete = complete;
            _release = release;
        }

        /// <summary>Whether the file is only in our table, so it gets no official row.</summary>
        public bool IsExtraVersion { get; }

        public void Complete()
        {
            _complete();
            _isCompleted = true;
        }

        public void Dispose()
        {
            _release(_isCompleted);
        }
    }
}
