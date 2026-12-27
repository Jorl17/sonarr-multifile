using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DryIoc;
using FluentAssertions;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Test.Multifile
{
    public sealed partial class RandomSequence
    {
        private List<(int Weight, string Name, Action Act)> GetAppChanges()
        {
            return new List<(int Weight, string Name, Action Act)>
            {
                (3, "season pack", ImportSeasonPack),
                (2, "refresh", Refresh)
            };
        }

        private static void ReplaceServices(IContainer container)
        {
            // A series needs no other services than the shared ones.
        }

        /// <summary>A refresh can remove an episode, and then a file of it has no entry.</summary>
        private bool HasMissingItem(string path)
        {
            var owner = _app.GetOwners().Single(o => IsInFolder(o.Path, path));
            var numbers = _app.Get<IEpisodeRepository>().GetEpisodes(owner.Id).Select(e => e.EpisodeNumber);
            var parsed = Parser.Parser.ParseTitle(Path.GetFileNameWithoutExtension(path));

            return parsed != null && parsed.EpisodeNumbers.Except(numbers).Any();
        }

        /// <summary>A list sync of this app never removes a series, so it changes no file.</summary>
        private void SyncLists()
        {
            Log("nothing to do");
        }

        private void ImportSeasonPack()
        {
            var quality = Qualities[_random.Next(Qualities.Length)];
            var source = _random.Next(2) == 0 ? ReleaseSourceType.InteractiveSearch : ReleaseSourceType.Rss;
            var pack = TestRelease.Create(quality, "PACK", "Quiet.Harbour.S01");
            var folder = Path.Combine(_app.DownloadFolder, Guid.NewGuid().ToString("N"), pack.Title);
            var releases = Enumerable.Range(1, MultifileTestApp.EpisodeCount).Select(number => TestRelease.Create(quality, "PACK", $"Quiet.Harbour.S01E0{number}")).ToList();
            var paths = releases.Select(release => release.WriteTo(Path.Combine(folder, release.Title + ".mkv"))).ToList();

            Log($"{pack.Title} {source}");
            RememberDownloads(releases.Select(r => r.Content).ToList());
            _app.ImportExistingDownload(_owner, pack, paths.First(), _app.Grab(_owner, pack, source), _random.Next(2) == 0);
        }

        /// <summary>Remove an episode in a refresh. The next refresh adds it again with a new id.</summary>
        private void Refresh()
        {
            var removed = _random.Next(MultifileTestApp.EpisodeCount + 1);

            Log(removed == 0 ? "every episode" : $"without episode {removed}");

            if (removed != 0)
            {
                // A file of a missing episode is not replaceable.
                ExpectNoMarkOfOpenImports();
            }

            var pathsBefore = _app.GetVersions(_owner).Select(v => v.RelativePath).ToList();

            _app.Refresh(_owner, Enumerable.Range(1, MultifileTestApp.EpisodeCount).Where(number => number != removed));

            // A refresh can also finish an import, and then some files are replaced.
            pathsBefore.Except(_app.GetVersions(_owner).Select(v => v.RelativePath))
                .Where(path => File.Exists(_app.PathOf(_owner, path)))
                .Should().BeEmpty("a refresh hides no file");
        }
    }
}
