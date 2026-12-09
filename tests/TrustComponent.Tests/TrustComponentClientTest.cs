using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TrustComponent.Model;
using Xunit;

namespace TrustComponent.Tests
{
    public class TrustComponentClientTest
    {
        private const string Id = "cc2e2d5e-d1ef-4a7f-a7bd-dec5b37df47a";
        private const string T = "2020-01-01T13:30:05.941Z";
        private static readonly string Result = "{\"captchaId\":\"" + Id + "\",\"verificationId\":\"" + Id + "\",\"isVerificationPassed\":true,\"score\":0.3,\"decisionType\":\"STANDARD\",\"decisionAction\":\"ALLOW\","
            + "\"isGatewayFailoverActive\":false,\"isRiskScoringEnabled\":true,\"isMinimalDataModeEnabled\":false,\"origin\":\"https://example.com\",\"ipAddress\":\"1.2.3.4\",\"countryCode\":\"DE\","
            + "\"deviceFamily\":\"Desktop\",\"operatingSystem\":\"Linux\",\"browser\":\"Firefox\",\"verificationStartedAt\":\"" + T + "\",\"verificationFinishedAt\":\"" + T + "\","
            + "\"resultExpiresAt\":\"" + T + "\",\"resultFirstFetchedAt\":\"" + T + "\",\"resultLastFetchedAt\":\"" + T + "\"}";

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<HttpResponseMessage>[] _answers;
            public readonly List<HttpRequestMessage> Requests = new List<HttpRequestMessage>();

            public StubHandler(params Func<HttpResponseMessage>[] answers) => _answers = answers;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                return Task.FromResult(_answers[Math.Min(Requests.Count - 1, _answers.Length - 1)]());
            }
        }

        private static Func<HttpResponseMessage> Answer(int status, string body = "", params (string, string)[] headers) => () =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            foreach (var (name, value) in headers) response.Headers.TryAddWithoutValidation(name, value);
            return response;
        };

        private static Func<HttpResponseMessage> Ok(params (string, string)[] headers) => Answer(200, Result, headers);
        private static Func<HttpResponseMessage> Problem(int status, string code) => Answer(status, "{\"status\":" + status + ",\"code\":\"" + code + "\",\"detail\":\"detail\"}");
        private static string Token(bool clientFailover) => Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"verificationId\":\"" + Id + "\",\"clientFailover\":" + (clientFailover ? "true" : "false") + "}"));

        private readonly List<string> _warnings = new List<string>();

        private TrustComponentClient Client(StubHandler stub) =>
            TrustComponentClient.Builder("ak_test").Host("http://localhost").Integration("test-suite/1.0").Logger(_warnings.Add).HttpMessageHandler(stub).Build();

        [Fact]
        public async Task AnEnumValueThisSdkDoesNotKnowYetArrivesAsTheUnknownCase()
        {
            var project = "{\"id\":\"" + Id + "\",\"name\":\"My company\",\"modules\":[\"CAPTCHA\",\"SOMETHING_NEW\"],\"roles\":[\"MEMBER\",\"SOMETHING_NEW\"]}";
            var page = await Client(new StubHandler(Answer(200, "{\"content\":[" + project + "],\"page\":0,\"pageSize\":25,\"totalElements\":1}"))).Platform.Projects.GetProjectsAsync();

            Assert.Equal(new[] { PlatformProjectModuleEnum.CAPTCHA, PlatformProjectModuleEnum.UnknownDefaultOpenApi }, page.Content[0].Modules);
            Assert.Equal(new[] { PlatformProjectRoleEnum.MEMBER, PlatformProjectRoleEnum.UnknownDefaultOpenApi }, page.Content[0].Roles);
        }

        [Fact]
        public void AnIntegrationThatIsNotNameSlashVersionFailsWhenTheClientIsBuilt()
        {
            var e = Assert.Throws<ArgumentException>(() => TrustComponentClient.Builder("ak_test").Integration("My Plugin").Build());
            Assert.StartsWith("integration must look like name/version", e.Message);
            TrustComponentClient.Builder("ak_test").Integration("trustcomponent-wordpress-plugin/1.2.3").Build().Dispose();
        }

        [Fact]
        public async Task EveryWriteCarriesOneIdempotencyKeyTheSameOnEveryRetryAndAKeyOfTheCallerWins()
        {
            var created = Answer(201, "{\"validationRequestId\":\"" + Id + "\",\"taxIdentifierId\":\"" + Id + "\",\"status\":\"PENDING\","
                + "\"input\":{\"countryCode\":\"DE\",\"rawValue\":\"DE123456789\",\"scheme\":\"EU_VAT\",\"normalizedValue\":\"DE123456789\",\"customerMetadata\":{}}}");
            var stub = new StubHandler(Answer(503), Answer(502), created, created, created, Ok());
            var client = Client(stub);
            var parameters = new Model.TaxValidationValidationCreateParams(countryCode: "DE", rawValue: "DE123456789");

            await client.TaxValidation.Validations.CreateValidationAsync(Guid.Parse(Id), parameters);
            await client.TaxValidation.Validations.CreateValidationAsync(Guid.Parse(Id), parameters);
            using (TrustComponentClient.WithIdempotencyKey("order-4711")) await client.TaxValidation.Validations.CreateValidationAsync(Guid.Parse(Id), parameters);
            await client.Captcha.Verifications.GetResultAsync(Guid.Parse(Id));

            var keys = stub.Requests.Select(r => r.Headers.TryGetValues("Idempotency-Key", out var v) ? v.Single() : null).ToList();
            Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", keys[0]);
            Assert.Equal(new[] { keys[0], keys[0], keys[0] }, keys.Take(3));
            Assert.NotEqual(keys[0], keys[3]);
            Assert.Equal("order-4711", keys[4]);
            Assert.Null(keys[5]);
        }

        [Fact]
        public async Task SendsKeyUserAgentAndMetadataAndDecodesTheWidgetToken()
        {
            var stub = new StubHandler(Ok());
            var result = await Client(stub).Captcha.GetVerificationResultAsync(Token(true));

            Assert.True(result.IsVerificationPassed);
            var request = stub.Requests[0];
            Assert.Equal($"/captcha/v3/verifications/{Id}/results", request.RequestUri.AbsolutePath);
            Assert.Equal("?clientFailover=true", request.RequestUri.Query);
            Assert.Equal("Bearer ak_test", request.Headers.GetValues("Authorization").Single());
            Assert.StartsWith("trustcomponent-dotnet/", string.Join(" ", request.Headers.GetValues("User-Agent")));
            var metadata = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(request.Headers.GetValues("TrustComponent-Sdk").Single())));
            Assert.Equal("dotnet", (string)metadata["sdk"]);
            Assert.Equal("test-suite/1.0", (string)metadata["integration"]);
        }

        [Fact]
        public async Task AnInvalidWidgetTokenFailsBeforeAnyRequest()
        {
            var stub = new StubHandler(Ok());
            await Assert.ThrowsAsync<VerificationTokenInvalidException>(() => Client(stub).Captcha.GetVerificationResultAsync("not-a-token"));
            Assert.Empty(stub.Requests);
        }

        [Fact]
        public async Task Retries503And429WithRetryAfterThenSucceeds()
        {
            var stub = new StubHandler(Answer(503), Answer(429, "", ("Retry-After", "0")), Ok());
            await Client(stub).Captcha.Verifications.GetResultAsync(Guid.Parse(Id));
            Assert.Equal(3, stub.Requests.Count);
        }

        [Fact]
        public async Task A429WithoutRetryAfterIsFinalAndNotRetried()
        {
            var stub = new StubHandler(Answer(429), Ok());
            var e = await Assert.ThrowsAsync<RateLimitException>(() => Client(stub).Captcha.Verifications.GetResultAsync(Guid.Parse(Id)));
            Assert.Null(e.RetryAfterSeconds);
            Assert.Single(stub.Requests);
        }

        [Fact]
        public async Task ProblemDetailsBecomeTypedExceptionsWithTheCodeOfTheApi()
        {
            var e = await Assert.ThrowsAsync<NotFoundException>(() => Client(new StubHandler(Problem(404, "validation_result_not_found"))).TaxValidation.ValidationResults.GetValidationResultAsync(Guid.Parse(Id)));
            Assert.Equal("validation_result_not_found", e.Code);
        }

        [Fact]
        public async Task FurtherMembersOfTheProblemBodyAreKeptOnTheException()
        {
            var body = "{\"title\":\"Conflict\",\"status\":409,\"code\":\"scan_running\",\"detail\":\"A scan is running\",\"instance\":\"/consent/v1/x\",\"scanId\":\"" + Id + "\"}";
            var e = await Assert.ThrowsAsync<ConflictException>(() => Client(new StubHandler(Answer(409, body))).TaxValidation.ValidationResults.GetValidationResultAsync(Guid.Parse(Id)));
            Assert.Equal("scan_running", e.Code);
            Assert.Equal("scanId", Assert.Single(e.Extensions).Key);
            Assert.Equal(Id, e.Extensions["scanId"]);
        }

        [Fact]
        public async Task AProjectLockedByTrustComponentIsItsOwnException()
        {
            var e = await Assert.ThrowsAsync<LockedException>(() => Client(new StubHandler(Problem(423, "project_locked"))).TaxValidation.ValidationResults.GetValidationResultAsync(Guid.Parse(Id)));
            Assert.Equal("project_locked", e.Code);
        }

        [Fact]
        public async Task AClientFailoverRejectedByTheGatewayIsAConflict()
        {
            await Assert.ThrowsAsync<ConflictException>(() => Client(new StubHandler(Answer(412, "{\"reason\":\"CLIENT_FAILOVER_REJECTED\"}"))).Captcha.GetVerificationResultAsync(Token(true)));
        }

        [Fact]
        public async Task ADeprecatedOperationWarnsOnceARetiredOneAsksForAnUpdate()
        {
            var deprecated = new[] { ("Deprecation", "@1799971200"), ("Sunset", "Thu, 15 Jul 2027 00:00:00 GMT") };
            var tc = Client(new StubHandler(Ok(deprecated), Ok(deprecated), Problem(410, "operation_retired")));
            await tc.Captcha.Verifications.GetResultAsync(Guid.Parse(Id));
            await tc.Captcha.Verifications.GetResultAsync(Guid.Parse(Id));

            Assert.Single(_warnings);
            Assert.Contains("15 Jul 2027", _warnings[0]);
            await Assert.ThrowsAsync<OperationRetiredException>(() => tc.Platform.Projects.GetProjectsAsync());
        }
    
        [Fact]
        public async Task ATlsFailureIsRetriedAndThenAConnectionExceptionWithTheOriginalAsInnerException()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var accepted = 0;
            var server = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using (var socket = await listener.AcceptTcpClientAsync())
                        {
                            Interlocked.Increment(ref accepted);
                            var stream = socket.GetStream();
                            await stream.ReadAtLeastAsync(new byte[1], 1);
                            var answer = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n");
                            await stream.WriteAsync(answer, 0, answer.Length);
                        }
                    }
                }
                catch (Exception) { }
            });
            try
            {
                var tc = TrustComponentClient.Builder("ak_test").Host("https://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port).MaxRetries(1).Build();
                var e = await Assert.ThrowsAsync<ConnectionException>(() => tc.Captcha.Verifications.GetResultAsync(Guid.Parse(Id)));
                Assert.NotNull(e.InnerException);
                Assert.Equal(2, accepted);
            }
            finally
            {
                listener.Stop();
            }
        }

        [Fact]
        public async Task AnUnreachableHostIsAConnectionException()
        {
            // No test server is ever given port 1 and an unprivileged process cannot take it, so the connection is always refused.
            var tc = TrustComponentClient.Builder("ak_test").Host("http://127.0.0.1:1").MaxRetries(0).Build();
            var e = await Assert.ThrowsAsync<ConnectionException>(() => tc.Captcha.Verifications.GetResultAsync(Guid.Parse(Id)));
            Assert.IsType<HttpRequestException>(e.InnerException);
        }

        [Fact]
        public async Task AnAnswerThatCannotBeReadIsAConnectionExceptionAndNotRetried()
        {
            var stub = new StubHandler(Answer(200, "<html>proxy login</html>"), Ok());
            var e = await Assert.ThrowsAsync<ConnectionException>(() => Client(stub).Captcha.Verifications.GetResultAsync(Guid.Parse(Id)));
            Assert.NotNull(e.InnerException);
            Assert.Equal(0, e.Status);
            Assert.Single(stub.Requests);
        }
    }
}
