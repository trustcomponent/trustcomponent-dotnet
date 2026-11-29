using System.Net.Http;
using TrustComponent.Api;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>The resources of TaxValidation.</summary>
    public class TaxValidationModule
    {
        public TaxValidationValidationsApi Validations { get; }
        public TaxValidationSchedulesApi Schedules { get; }
        public TaxValidationValidationResultsApi ValidationResults { get; }

        public TaxValidationModule(HttpClient client, Configuration configuration)
        {
            Validations = new TaxValidationValidationsApi(client, configuration);
            Schedules = new TaxValidationSchedulesApi(client, configuration);
            ValidationResults = new TaxValidationValidationResultsApi(client, configuration);
        }
    }
}
