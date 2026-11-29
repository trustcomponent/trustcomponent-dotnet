using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of Analytics.</summary>
    public class AnalyticsModule
    {
        public AnalyticsServerEventsApi ServerEvents { get; }
        public AnalyticsWebsitesApi Websites { get; }

        public AnalyticsModule(HttpClient client, Configuration configuration)
        {
            ServerEvents = new AnalyticsServerEventsApi(client, configuration);
            Websites = new AnalyticsWebsitesApi(client, configuration);
        }
    }
}
