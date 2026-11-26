using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TrustComponent.Generated.Client;
using TrustComponent.Generated.Model;
using TrustComponent.Generated.Modules;

namespace TrustComponent
{
    public sealed class CaptchaModule : CaptchaModuleBase
    {
        internal CaptchaModule(HttpClient client, Configuration configuration) : base(client, configuration) { }

        /// <summary>
        /// Returns the result of the verification behind a widget token, the one call a form handler needs.
        /// When the widget could not reach TrustCaptcha (<c>clientFailover</c> in the token), the public gateway decides whether the visitor may pass.
        /// </summary>
        public Task<CaptchaVerificationResult> GetVerificationResultAsync(string verificationToken, CancellationToken cancellationToken = default)
        {
            var token = ParseVerificationToken(verificationToken);
            return Verifications.GetResultAsync(token.VerificationId, token.ClientFailover ? true : (bool?)null, cancellationToken);
        }

        public CaptchaVerificationResult GetVerificationResult(string verificationToken) => GetVerificationResultAsync(verificationToken).GetAwaiter().GetResult();

        public static VerificationToken ParseVerificationToken(string verificationToken)
        {
            try
            {
                var token = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(verificationToken.Trim())));
                return new VerificationToken(Guid.Parse((string)token["verificationId"]), token.Value<bool?>("clientFailover") == true);
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                throw new VerificationTokenInvalidException("The verification token is not a TrustCaptcha token");
            }
        }
    }

    public sealed class VerificationToken
    {
        public Guid VerificationId { get; }
        public bool ClientFailover { get; }

        public VerificationToken(Guid verificationId, bool clientFailover)
        {
            VerificationId = verificationId;
            ClientFailover = clientFailover;
        }
    }
}
