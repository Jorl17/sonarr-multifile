using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NzbDrone.Core.MediaFiles.MediaInfo;

namespace NzbDrone.Core.Test.Multifile
{
    /// <summary>Reads the picture size from the first characters of a test file.</summary>
    public class TestVideoReader : IVideoFileInfoReader
    {
        /// <summary>
        /// The import accepts a file of this release group, but the check of the download
        /// folder takes it for a sample. In the app, this can happen to an episode that is
        /// much shorter than the usual runtime of its series.
        /// </summary>
        public const string ShortGroup = "BRIEF";

        /// <summary>A file of this release group is a sample for the import and for the check of the download folder.</summary>
        public const string SampleGroup = "TINY";

        public MediaInfoModel GetMediaInfo(string filename)
        {
            var size = File.ReadAllText(filename).Split('|').First().Split('x');

            if (size.Length != 2 || !int.TryParse(size[0], out var width) || !int.TryParse(size[1], out var height) || width == 0)
            {
                return null;
            }

            return new MediaInfoModel
            {
                SchemaRevision = VideoFileInfoReader.CURRENT_MEDIA_INFO_SCHEMA_REVISION,
                Width = width,
                Height = height,
                VideoFormat = "h264",
                AudioLanguages = new List<string> { "eng" },
                AudioFormat = "aac",
                AudioChannels = 2,
                AudioStreamCount = 1,
                Subtitles = new List<string>(),
                RunTime = TimeSpan.FromMinutes(File.ReadAllText(filename).Contains(SampleGroup) ? 1 : 45)
            };
        }

        public TimeSpan? GetRunTime(string filename)
        {
            return TimeSpan.FromMinutes(new[] { ShortGroup, SampleGroup }.Any(File.ReadAllText(filename).Contains) ? 1 : 45);
        }
    }
}
