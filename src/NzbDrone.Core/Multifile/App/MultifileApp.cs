using System.Collections.Generic;
using Dapper;
using NzbDrone.Core.Datastore.Converters;
using NzbDrone.Core.Profiles.Qualities;

namespace NzbDrone.Core.Multifile.Storage
{
    /// <summary>What is different in this app for the shared code.</summary>
    public static class MultifileApp
    {
        /// <summary>The official table that the owner ids belong to.</summary>
        public const string OwnerTable = "Series";

        /// <summary>The columns of MultifileFiles that only this app has.</summary>
        public const string FileColumns = @"""Episodes"" TEXT NOT NULL,
                    ""ReleaseHash"" TEXT,
                    ""ReleaseType"" INTEGER NOT NULL";

        /// <summary>Register the converters for the types in these columns.</summary>
        public static void MapTypes()
        {
            SqlMapper.AddTypeHandler(new EmbeddedDocumentConverter<List<StoredEpisode>>());
        }

        public static QualityProfile CloneProfile(QualityProfile profile)
        {
            return new QualityProfile
            {
                Id = profile.Id,
                Name = profile.Name,
                UpgradeAllowed = profile.UpgradeAllowed,
                Cutoff = profile.Cutoff,
                MinFormatScore = profile.MinFormatScore,
                CutoffFormatScore = profile.CutoffFormatScore,
                MinUpgradeFormatScore = profile.MinUpgradeFormatScore,
                FormatItems = profile.FormatItems,
                Items = profile.Items
            };
        }
    }
}
