using NzbDrone.Core.Localization;

namespace NzbDrone.Core.HealthCheck
{
    public class ServerSideNotificationService : HealthCheckBase
    {
        public ServerSideNotificationService(ILocalizationService localizationService)
            : base(localizationService)
        {
        }

        /// <summary>The official notices are about official versions, so we do not request them.</summary>
        public override HealthCheck Check()
        {
            return new HealthCheck(GetType());
        }
    }
}
