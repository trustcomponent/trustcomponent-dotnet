using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of Monitoring.</summary>
    public class MonitoringModule
    {
        public MonitoringMonitorsApi Monitors { get; }

        public MonitoringModule(HttpClient client, Configuration configuration)
        {
            Monitors = new MonitoringMonitorsApi(client, configuration);
        }
    }
}
