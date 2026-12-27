namespace NzbDrone.Core.Test.Multifile
{
    public partial class TestRelease
    {
        /// <summary>The start of a release name for the first episode of the series that MultifileTestApp adds.</summary>
        public const string DefaultName = "Quiet.Harbour.S01E01";

        /// <summary>The names for random releases.</summary>
        public static readonly string[] Names =
        {
            DefaultName,
            DefaultName,
            "Quiet.Harbour.S01E02",
            "Quiet.Harbour.S01E03",
            "Quiet.Harbour.S01E04",
            "Quiet.Harbour.S01E01E02",
            "Quiet.Harbour.S01E02E03",
            "Quiet.Harbour.S01E03E04"
        };
    }
}
