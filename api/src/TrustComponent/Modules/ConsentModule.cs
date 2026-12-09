using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of Consent.</summary>
    public class ConsentModule
    {
        public ConsentBannersApi Banners { get; }
        public ConsentScansApi Scans { get; }

        public ConsentModule(HttpClient client, Configuration configuration)
        {
            Banners = new ConsentBannersApi(client, configuration);
            Scans = new ConsentScansApi(client, configuration);
        }
    }
}
