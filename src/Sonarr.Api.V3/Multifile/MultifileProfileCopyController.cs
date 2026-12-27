using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Multifile.Copies;
using NzbDrone.Core.Profiles.Qualities;
using Sonarr.Http;
using Sonarr.Http.REST;

namespace Sonarr.Api.V3.Multifile
{
    public class ProfileCopiesResource
    {
        public int QualityProfileId { get; set; }

        /// <summary>The official switch. When it is off, the switches of the copies have no effect.</summary>
        public bool UpgradeAllowed { get; set; }

        public List<ProfileCopyResource> Copies { get; set; }
    }

    public class ProfileCopyResource
    {
        public int CopyId { get; set; }

        /// <summary>False when the profile has no allowed quality in this copy.</summary>
        public bool Available { get; set; }

        public bool UpgradesEnabled { get; set; }

        /// <summary>The id of the quality or group that a person chose, or null when the copy follows the cutoff.</summary>
        public int? StopQualityId { get; set; }

        /// <summary>The stop quality in use, or null when upgrades stop with any file of this copy.</summary>
        public int? EffectiveStopQualityId { get; set; }

        public bool StopQualityIsDefault { get; set; }
        public bool IsDefault { get; set; }
    }

    [V3ApiController("multifile/profilecopy")]
    public class MultifileProfileCopyController : Controller
    {
        private readonly IQualityProfileService _qualityProfileService;
        private readonly IProfileCopies _profileCopies;

        public MultifileProfileCopyController(IQualityProfileService qualityProfileService, IProfileCopies profileCopies)
        {
            _qualityProfileService = qualityProfileService;
            _profileCopies = profileCopies;
        }

        [HttpGet]
        [Produces("application/json")]
        public List<ProfileCopiesResource> GetAll()
        {
            return _qualityProfileService.All().Select(ToResource).ToList();
        }

        [HttpPut("{qualityProfileId:int}")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public ProfileCopiesResource Update(int qualityProfileId, [FromBody] ProfileCopiesResource resource)
        {
            if (resource?.Copies == null || resource.Copies.Contains(null))
            {
                throw new BadRequestException("copies can't be empty or contain null");
            }

            var profile = _qualityProfileService.Get(qualityProfileId);

            _profileCopies.Save(profile, resource.Copies.Select(c => new ProfileCopySettings
            {
                CopyId = c.CopyId,
                UpgradesOn = c.UpgradesEnabled,
                StopQuality = c.StopQualityId
            }).ToList());

            return ToResource(profile);
        }

        private ProfileCopiesResource ToResource(QualityProfile profile)
        {
            return new ProfileCopiesResource
            {
                QualityProfileId = profile.Id,
                UpgradeAllowed = profile.UpgradeAllowed,
                Copies = _profileCopies.GetSettings(profile).Select(s => new ProfileCopyResource
                {
                    CopyId = s.CopyId,
                    Available = s.IsAvailable,
                    UpgradesEnabled = s.UpgradesOn,
                    StopQualityId = s.StopQuality,
                    EffectiveStopQualityId = s.EffectiveStopQuality,
                    StopQualityIsDefault = s.StopQuality == null,
                    IsDefault = s.UpgradesOn && s.StopQuality == null
                }).ToList()
            };
        }
    }
}
