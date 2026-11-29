using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of Captcha.</summary>
    public abstract class CaptchaModuleBase
    {
        public CaptchaVerificationsApi Verifications { get; }

        protected CaptchaModuleBase(HttpClient client, Configuration configuration)
        {
            Verifications = new CaptchaVerificationsApi(client, configuration);
        }
    }
}
