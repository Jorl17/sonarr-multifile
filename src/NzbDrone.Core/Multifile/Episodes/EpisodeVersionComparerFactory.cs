using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.DecisionEngine.Specifications.RssSync;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.MediaFiles.EpisodeImport.Specifications;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Multifile.Decisions;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Tv;

namespace NzbDrone.Core.Multifile.Episodes
{
    public interface IEpisodeVersionComparerFactory
    {
        IVersionComparer ForGrab(RemoteEpisode remoteEpisode, SearchCriteriaBase searchCriteria);
        IVersionComparer ForImport(LocalEpisode localEpisode);
    }

    /// <summary>
    /// Makes comparers that call the official specifications. We call them with a
    /// copy of the series and one episode, in which the main file is the version to
    /// compare with and the profile has the settings of its copy.
    /// </summary>
    public class EpisodeVersionComparerFactory : IEpisodeVersionComparerFactory
    {
        private readonly UpgradeDiskSpecification _upgradeDiskSpecification;
        private readonly UpgradeAllowedSpecification _upgradeAllowedSpecification;
        private readonly ProperSpecification _properSpecification;
        private readonly RepackSpecification _repackSpecification;
        private readonly AnimeVersionUpgradeSpecification _animeVersionUpgradeSpecification;
        private readonly UpgradeSpecification _importUpgradeSpecification;
        private readonly IProfileCopies _profileCopies;

        public EpisodeVersionComparerFactory(UpgradeDiskSpecification upgradeDiskSpecification,
                                             UpgradeAllowedSpecification upgradeAllowedSpecification,
                                             ProperSpecification properSpecification,
                                             RepackSpecification repackSpecification,
                                             AnimeVersionUpgradeSpecification animeVersionUpgradeSpecification,
                                             UpgradeSpecification importUpgradeSpecification,
                                             IProfileCopies profileCopies)
        {
            _upgradeDiskSpecification = upgradeDiskSpecification;
            _upgradeAllowedSpecification = upgradeAllowedSpecification;
            _properSpecification = properSpecification;
            _repackSpecification = repackSpecification;
            _animeVersionUpgradeSpecification = animeVersionUpgradeSpecification;
            _importUpgradeSpecification = importUpgradeSpecification;
            _profileCopies = profileCopies;
        }

        public IVersionComparer ForGrab(RemoteEpisode remoteEpisode, SearchCriteriaBase searchCriteria)
        {
            var localEpisode = new LocalEpisode
            {
                Series = remoteEpisode.Series,
                Quality = remoteEpisode.ParsedEpisodeInfo.Quality,
                CustomFormats = remoteEpisode.CustomFormats,
                CustomFormatScore = remoteEpisode.CustomFormatScore
            };

            return new Comparer(this, remoteEpisode, localEpisode, searchCriteria, true);
        }

        public IVersionComparer ForImport(LocalEpisode localEpisode)
        {
            var remoteEpisode = new RemoteEpisode
            {
                Series = localEpisode.Series,
                ParsedEpisodeInfo = new ParsedEpisodeInfo { Quality = localEpisode.Quality, ReleaseGroup = localEpisode.ReleaseGroup },
                CustomFormats = localEpisode.CustomFormats,
                CustomFormatScore = localEpisode.CustomFormatScore
            };

            return new Comparer(this, remoteEpisode, localEpisode, null, false);
        }

        private static Series CreateSeriesWith(Series series, QualityProfile profile)
        {
            return new Series
            {
                Id = series.Id,
                TvdbId = series.TvdbId,
                Title = series.Title,
                CleanTitle = series.CleanTitle,
                SeriesType = series.SeriesType,
                Path = series.Path,
                Year = series.Year,
                Tags = series.Tags,
                Monitored = series.Monitored,
                OriginalLanguage = series.OriginalLanguage,
                QualityProfileId = series.QualityProfileId,
                QualityProfile = profile
            };
        }

        private static Episode CreateEpisodeWith(Series series, EpisodeVersion version)
        {
            return new Episode
            {
                SeriesId = series.Id,
                Series = series,

                // The specifications skip episodes without a file id, and an extra
                // version has none.
                EpisodeFileId = version.OfficialFile?.Id ?? int.MaxValue,
                EpisodeFile = EpisodeFileMapper.ToEpisodeFile(version.StoredFile, series, new List<Episode>())
            };
        }

        private sealed class Comparer : IVersionComparer
        {
            private readonly EpisodeVersionComparerFactory _factory;
            private readonly RemoteEpisode _remoteEpisode;
            private readonly LocalEpisode _localEpisode;
            private readonly SearchCriteriaBase _searchCriteria;
            private readonly bool _isGrab;

            public Comparer(EpisodeVersionComparerFactory factory, RemoteEpisode remoteEpisode, LocalEpisode localEpisode, SearchCriteriaBase searchCriteria, bool isGrab)
            {
                _factory = factory;
                _remoteEpisode = remoteEpisode;
                _localEpisode = localEpisode;
                _searchCriteria = searchCriteria;
                _isGrab = isGrab;
            }

            public string GetUpgradeRejection(ExistingVersion existing)
            {
                var series = CreateSeries(existing);

                if (!series.QualityProfile.Value.UpgradeAllowed)
                {
                    return "Upgrades are off for this copy in the quality profile";
                }

                var remoteEpisode = new RemoteEpisode
                {
                    Series = series,
                    Episodes = new List<Episode> { CreateEpisodeWith(series, (EpisodeVersion)existing) },
                    Release = _remoteEpisode.Release,
                    ParsedEpisodeInfo = _remoteEpisode.ParsedEpisodeInfo,
                    CustomFormats = _remoteEpisode.CustomFormats,
                    CustomFormatScore = _remoteEpisode.CustomFormatScore,
                    Languages = _remoteEpisode.Languages
                };

                return Evaluate(remoteEpisode).FirstOrDefault(decision => !decision.Accepted)?.Message;
            }

            public string GetLowerReason(ExistingVersion existing)
            {
                var series = CreateSeries(existing);

                var localEpisode = new LocalEpisode
                {
                    Series = series,
                    Episodes = new List<Episode> { CreateEpisodeWith(series, (EpisodeVersion)existing) },
                    Path = _localEpisode.Path,
                    Quality = _localEpisode.Quality,
                    CustomFormats = _localEpisode.CustomFormats,
                    CustomFormatScore = _localEpisode.CustomFormatScore
                };

                var decision = _factory._importUpgradeSpecification.IsSatisfiedBy(localEpisode, null);

                return decision.Accepted ? null : decision.Message;
            }

            private Series CreateSeries(ExistingVersion existing)
            {
                var profile = _factory._profileCopies.GetProfileFor(_localEpisode.Series.QualityProfile, existing.CopyId.Value);

                return CreateSeriesWith(_localEpisode.Series, profile);
            }

            private IEnumerable<DownloadSpecDecision> Evaluate(RemoteEpisode remoteEpisode)
            {
                yield return _factory._upgradeDiskSpecification.IsSatisfiedBy(remoteEpisode, _searchCriteria);
                yield return _factory._upgradeAllowedSpecification.IsSatisfiedBy(remoteEpisode, _searchCriteria);

                if (_isGrab)
                {
                    yield return _factory._properSpecification.IsSatisfiedBy(remoteEpisode, _searchCriteria);
                    yield return _factory._repackSpecification.IsSatisfiedBy(remoteEpisode, _searchCriteria);
                    yield return _factory._animeVersionUpgradeSpecification.IsSatisfiedBy(remoteEpisode, _searchCriteria);
                }
            }
        }
    }
}
