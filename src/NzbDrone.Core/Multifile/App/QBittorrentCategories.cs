namespace NzbDrone.Core.Download.Clients.QBittorrent
{
    public partial class QBittorrent
    {
        private string GrabCategory => Settings.TvCategory;
        private string ImportedCategory => Settings.TvImportedCategory;

        private static void SetCategory(QBittorrentSettings settings, string category)
        {
            settings.TvCategory = category;
        }
    }
}
