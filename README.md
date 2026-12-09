# TrustComponent SDK for .NET

The official SDK for the TrustComponent API: TrustCaptcha, TrustConsent, TrustAnalytics, TrustMonitoring,
Trust VAT Checker and the platform API, in one package. Developed and hosted in the EU.

Targets .NET 8 and .NET Standard 2.0, so it runs on .NET 8 or newer and on every .NET Standard 2.0 runtime (.NET Framework 4.6.2+, .NET Core 2.0+); works from C#, F# and VB.

## Install

```sh
dotnet add package TrustComponent
```

## Check a TrustCaptcha result

The widget writes a verification token into your form. One call turns it into the result:

```csharp
using TrustComponent;

using var tc = new TrustComponentClient("ak_…");
var result = await tc.Captcha.GetVerificationResultAsync(Request.Form["tc-verification-token"]);
if (result.IsVerificationPassed) { /* … */ }
```

The class is `TrustComponentClient`, because `TrustComponent` is the namespace.

Create the API key (`ak_…`) in the dashboard under the project's API keys, or under the agency's API keys to reach its client projects. The key decides which projects and modules the client can use.

## Every module

The client is `module → resource → operation`, with the same names in every language:

```csharp
using TrustComponent.Model;

var projectId = (await tc.Platform.Projects.GetProjectsAsync()).Content[0].Id;
await tc.Analytics.Websites.GetWebsitesAsync(projectId);
await tc.TaxValidation.Validations.CreateValidationAsync(projectId, new TaxValidationValidationCreateParams(countryCode: "DE", rawValue: "DE811569869"));
await tc.Monitoring.Monitors.PingHeartbeatAsync(monitorId);
await tc.Platform.Events.GetEventsOfProjectAsync(projectId);
```

The full reference of every operation is at https://docs.trustcomponent.com/api/overview/. Guides per module:
[TrustCaptcha](https://docs.trustcomponent.com/captcha/server/overview/), [TrustConsent](https://docs.trustcomponent.com/api/consent/),
[TrustAnalytics](https://docs.trustcomponent.com/api/analytics/), [TrustMonitoring](https://docs.trustcomponent.com/api/monitoring/),
[Trust VAT Checker](https://docs.trustcomponent.com/api/tax-validation/) (`taxValidation` in the client), [platform](https://docs.trustcomponent.com/api/platform/). Changes of every release: https://docs.trustcomponent.com/api/release-notes/.

## Configuration

```csharp
using var tc = TrustComponentClient.Builder("ak_…")
    .Timeout(TimeSpan.FromSeconds(5)).MaxRetries(1).Integration("my-plugin/1.0")
    .Build();
```

Options: `Host`, `Timeout`, `Proxy`, `MaxRetries`, `DeprecationWarnings`, `Integration`, `Logger`, `HttpMessageHandler`. Every operation also exists synchronously (`GetVerificationResult`).

The SDK retries only what the API reserves for retries: `429` with `Retry-After`, `502`, `503`, `504` and a lost
connection (2 retries by default). When the API marks an operation as deprecated, it logs one warning per operation.

Every write (`POST`, `PUT`, `PATCH`, `DELETE`) carries an `Idempotency-Key`, a new one per call and the same one on each of
its retries. The VAT Checker answers a retried write with the stored first answer (`Idempotent-Replayed: true`), so a retry
after a lost answer never creates or deletes twice; a server event batch is deduplicated by the id of each event, and a
repeated heartbeat ping does no harm. Pass your own key to make a call idempotent beyond one process, e.g. with your order number:
`using (TrustComponentClient.WithIdempotencyKey("order-4711")) { await tc.TaxValidation.Validations.CreateValidationAsync(projectId, parameters); }`.
Every request names the SDK in `User-Agent` and `TrustComponent-Sdk`, together with the integration you set.

## Errors

Every error is a `TrustComponent.TrustComponentException` carrying the HTTP status and the stable `code` of the API; `Extensions` holds the further members of the problem body, such as `scanId` on `409 scan_running`:
`InvalidRequestException`, `AuthenticationException`, `PermissionException`, `PaymentRequiredException`, `LockedException`, `NotFoundException`, `ConflictException`, `GoneException`, `RateLimitException`, `ServerException`, `ConnectionException`, `OperationRetiredException`, `VerificationTokenInvalidException`.
`ConnectionException` means no usable answer arrived (timeout, DNS, connection refused, TLS failure, or an answer that is not one of the API, e.g. the page of a proxy); the original exception is `InnerException`.

```csharp
try
{
    var result = await tc.Captcha.GetVerificationResultAsync(token);
    // evaluate the result
}
catch (Exception e) when (e is ConnectionException or ServerException)
{
    // TrustCaptcha unreachable: apply your failover decision
}
catch (TrustComponentException e)
{
    // not verified: reject (e.Status and e.Code tell why)
}
```

`OperationRetired` means the operation was switched off after its sunset: update the SDK.

## Support

The GitHub repository of this SDK is a read-only mirror of the released source, so pull requests and
issues are not processed there. For questions and bug reports, write to mail@trustcomponent.com or contact support
through https://www.trustcomponent.com.

## License

MIT
