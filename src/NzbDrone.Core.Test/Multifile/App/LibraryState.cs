using System.Collections.Generic;
using System.Linq;
using FluentAssertions;

namespace NzbDrone.Core.Test.Multifile
{
    public static partial class LibraryState
    {
        /// <summary>Check that every episode is linked to one of its files when it can have a main file.</summary>
        private static void CheckMainFiles(MultifileTestApp app, Owner owner, List<OwnerVersion> versions, string because)
        {
            var episodes = app.GetEpisodes(owner);

            foreach (var episode in episodes)
            {
                var ofEpisode = versions.Where(v => v.Items.Contains(episode.Id)).ToList();
                var mainFile = ofEpisode.SingleOrDefault(v => v.OfficialFile?.Id == episode.EpisodeFileId);

                if (episode.EpisodeFileId > 0)
                {
                    mainFile.Should().NotBeNull("{0} is linked to one of its files {1}", episode, because);
                }

                // A file with several episodes becomes the main file only when none of them has one.
                var canHaveMainFile = ofEpisode.Any(v => v.IsMain || v.Items.All(item => episodes.Any(e => e.Id == item && e.EpisodeFileId == 0)));

                (episode.EpisodeFileId > 0).Should().Be(canHaveMainFile, "{0} has a main file when it can have one {1}", episode, because);
            }

            versions.Where(v => v.IsMain).Should().OnlyContain(v => episodes.Any(e => e.EpisodeFileId == v.OfficialFile.Id), "every main file is linked {0}", because);
        }
    }
}
