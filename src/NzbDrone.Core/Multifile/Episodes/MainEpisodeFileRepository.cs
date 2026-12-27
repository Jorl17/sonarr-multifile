using System.Collections.Generic;
using System.Data;
using System.Linq;
using Dapper;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IMainEpisodeFileRepository
    {
        /// <summary>Insert the official row of a file and link the episodes to it, in one transaction.</summary>
        EpisodeFile InsertAndLink(EpisodeFile episodeFile, List<Episode> episodes);

        /// <summary>Link episodes to an official row that is already there.</summary>
        void Link(int episodeFileId, List<Episode> episodes);
    }

    public class MainEpisodeFileRepository : BasicRepository<EpisodeFile>, IMainEpisodeFileRepository
    {
        public MainEpisodeFileRepository(IMainDatabase database, IEventAggregator eventAggregator)
            : base(database, eventAggregator)
        {
        }

        public EpisodeFile InsertAndLink(EpisodeFile episodeFile, List<Episode> episodes)
        {
            using var connection = _database.OpenConnection();
            using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

            episodeFile = Insert(connection, transaction, episodeFile);
            Link(connection, transaction, episodeFile.Id, episodes);
            transaction.Commit();

            return episodeFile;
        }

        public void Link(int episodeFileId, List<Episode> episodes)
        {
            using var connection = _database.OpenConnection();
            using var transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted);

            Link(connection, transaction, episodeFileId, episodes);
            transaction.Commit();
        }

        private static void Link(IDbConnection connection, IDbTransaction transaction, int episodeFileId, List<Episode> episodes)
        {
            connection.Execute(
                @"UPDATE ""Episodes"" SET ""EpisodeFileId"" = @episodeFileId WHERE ""Id"" = @episodeId",
                episodes.Select(e => new { episodeFileId, episodeId = e.Id }),
                transaction);
        }
    }
}
