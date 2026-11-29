using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of Platform.</summary>
    public class PlatformModule
    {
        public PlatformProjectsApi Projects { get; }
        public PlatformEventsApi Events { get; }

        public PlatformModule(HttpClient client, Configuration configuration)
        {
            Projects = new PlatformProjectsApi(client, configuration);
            Events = new PlatformEventsApi(client, configuration);
        }
    }
}
