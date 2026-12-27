using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Multifile.Downloads;
using Sonarr.Http;
using Sonarr.Http.REST;

namespace Sonarr.Api.V3.Multifile
{
    public class MultifileConfigResource
    {
        public bool RemoveDownloads { get; set; }
        public int? RemoveAfterDays { get; set; }
        public double? RemoveAtRatio { get; set; }
    }

    [V3ApiController("multifile/config")]
    public class MultifileConfigController : Controller
    {
        private readonly IRemovalRuleService _removalRuleService;

        public MultifileConfigController(IRemovalRuleService removalRuleService)
        {
            _removalRuleService = removalRuleService;
        }

        [HttpGet]
        [Produces("application/json")]
        public MultifileConfigResource GetConfig()
        {
            var rule = _removalRuleService.Get();

            return new MultifileConfigResource
            {
                RemoveDownloads = rule.IsOn,
                RemoveAfterDays = rule.Days,
                RemoveAtRatio = rule.Ratio
            };
        }

        [HttpPut]
        [Consumes("application/json")]
        [Produces("application/json")]
        public MultifileConfigResource UpdateConfig([FromBody] MultifileConfigResource resource)
        {
            if (resource == null || resource.RemoveAfterDays < 0 || resource.RemoveAtRatio <= 0)
            {
                throw new BadRequestException("The number of days must be 0 or higher, and the ratio must be higher than 0. Both can be null");
            }

            if (resource is { RemoveDownloads: true, RemoveAfterDays: null, RemoveAtRatio: null })
            {
                throw new BadRequestException("Set a number of days or a ratio to remove downloads");
            }

            _removalRuleService.Save(new RemovalRule
            {
                IsOn = resource.RemoveDownloads,
                Days = resource.RemoveAfterDays,
                Ratio = resource.RemoveAtRatio
            });

            return GetConfig();
        }
    }
}
