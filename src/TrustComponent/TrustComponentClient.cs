using System;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using TrustComponent.Client;

namespace TrustComponent
{
    /// <summary>
    /// Entry point of the SDK. <c>new TrustComponentClient("ak_…")</c> is all most integrations need;
    /// <see cref="Builder"/> changes host, timeouts, proxy, retries and the rest. One instance per application: it holds the connection pool.
    /// </summary>
    public sealed class TrustComponentClient : IDisposable
    {
        public const string Version = SdkVersion.Sdk;

        private readonly HttpClient _http;

        public CaptchaModule Captcha { get; }
        public ConsentModule Consent { get; }
        public AnalyticsModule Analytics { get; }
        public MonitoringModule Monitoring { get; }
        public TaxValidationModule TaxValidation { get; }
        public PlatformModule Platform { get; }

        public TrustComponentClient(string apiKey) : this(new TrustComponentClientBuilder(apiKey)) { }

        internal TrustComponentClient(TrustComponentClientBuilder s)
        {
            var apiKey = s.ApiKey?.Trim();
            if (string.IsNullOrEmpty(apiKey)) throw new ArgumentException("apiKey must not be empty", nameof(apiKey));
            if (s.IntegrationName != null && !System.Text.RegularExpressions.Regex.IsMatch(s.IntegrationName, @"^[a-z0-9][a-z0-9._-]{0,49}/\S{1,32}\z"))
                throw new ArgumentException("integration must look like name/version, e.g. my-plugin/1.2.0", "integration");
            var inner = s.MessageHandler ?? new HttpClientHandler { Proxy = s.ProxyValue, UseProxy = s.ProxyValue != null || s.MessageHandler == null };
            var handler = new SdkHttpHandler(inner, apiKey, "trustcomponent-dotnet/" + SdkVersion.Sdk, SdkHeader(s.IntegrationName), s.TimeoutValue, s.MaxRetriesValue, s.DeprecationWarningsEnabled, s.LoggerValue);
            _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
            var configuration = new Configuration { BasePath = s.HostValue.TrimEnd('/'), Timeout = TimeSpan.FromMilliseconds(int.MaxValue) };
            Captcha = new CaptchaModule(_http, configuration);
            Consent = new ConsentModule(_http, configuration);
            Analytics = new AnalyticsModule(_http, configuration);
            Monitoring = new MonitoringModule(_http, configuration);
            TaxValidation = new TaxValidationModule(_http, configuration);
            Platform = new PlatformModule(_http, configuration);
        }

        public static TrustComponentClientBuilder Builder(string apiKey) => new TrustComponentClientBuilder(apiKey);

        /// <summary>Sends the writes made until the scope is disposed with your own Idempotency-Key, e.g. your order number.</summary>
        public static IDisposable WithIdempotencyKey(string key) => new IdempotencyKeyScope(key);

        private sealed class IdempotencyKeyScope : IDisposable
        {
            private readonly string _outer = SdkHttpHandler.ScopedIdempotencyKey.Value;

            internal IdempotencyKeyScope(string key) => SdkHttpHandler.ScopedIdempotencyKey.Value = key;

            public void Dispose() => SdkHttpHandler.ScopedIdempotencyKey.Value = _outer;
        }

        public void Dispose() => _http.Dispose();

        private static string OsName() =>
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows" : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macos"
            : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux" : RuntimeInformation.IsOSPlatform(OSPlatform.Create("FREEBSD")) ? "freebsd" : "other";

        private static string SdkHeader(string integration)
        {
            var json = "{\"sdk\":\"dotnet\",\"version\":\"" + SdkVersion.Sdk + "\",\"api\":\"" + SdkVersion.Api + "\",\"runtime\":\"" + "dotnet/" + Environment.Version
                       + "\",\"os\":\"" + OsName() + "\"" + (integration != null ? ",\"integration\":\"" + Escape(integration) + "\"" : "") + "}";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }

        private static string Escape(string value) => (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    public sealed class TrustComponentClientBuilder
    {
        internal string ApiKey { get; }
        internal string HostValue { get; private set; } = "https://api.trustcomponent.com";
        internal TimeSpan TimeoutValue { get; private set; } = TimeSpan.FromSeconds(30);
        internal IWebProxy ProxyValue { get; private set; }
        internal int MaxRetriesValue { get; private set; } = 2;
        internal bool DeprecationWarningsEnabled { get; private set; } = true;
        internal string IntegrationName { get; private set; }
        internal Action<string> LoggerValue { get; private set; } = message => Console.Error.WriteLine(message);
        internal HttpMessageHandler MessageHandler { get; private set; }

        internal TrustComponentClientBuilder(string apiKey) => ApiKey = apiKey;

        /// <summary>Another API host, e.g. a local stack for tests.</summary>
        public TrustComponentClientBuilder Host(string host) { HostValue = host; return this; }
        /// <summary>Time for one attempt, from sending until the answer arrived.</summary>
        public TrustComponentClientBuilder Timeout(TimeSpan timeout) { TimeoutValue = timeout; return this; }
        public TrustComponentClientBuilder Proxy(IWebProxy proxy) { ProxyValue = proxy; return this; }
        /// <summary>HTTP proxy, e.g. <c>http://proxy.example.com:3128</c>; credentials in the url (<c>http://user:password@…</c>) are sent as proxy authentication.</summary>
        public TrustComponentClientBuilder Proxy(string proxyUrl)
        {
            var uri = new Uri(proxyUrl);
            var proxy = new WebProxy(new Uri(uri.GetLeftPart(UriPartial.Authority)));
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var userInfo = uri.UserInfo.Split(new[] { ':' }, 2);
                proxy.Credentials = new NetworkCredential(Uri.UnescapeDataString(userInfo[0]), userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : "");
            }
            ProxyValue = proxy;
            return this;
        }
        /// <summary>Retries after 429 with Retry-After, 502/503/504 and lost connections. 0 switches retries off.</summary>
        public TrustComponentClientBuilder MaxRetries(int maxRetries) { MaxRetriesValue = Math.Max(0, maxRetries); return this; }
        /// <summary>Logs a warning once per deprecated operation; off for quiet logs.</summary>
        public TrustComponentClientBuilder DeprecationWarnings(bool enabled) { DeprecationWarningsEnabled = enabled; return this; }
        /// <summary>Name and version of the plugin or application built on the SDK, e.g. <c>umbraco-plugin/1.2.0</c>.</summary>
        public TrustComponentClientBuilder Integration(string integration) { IntegrationName = integration; return this; }
        public TrustComponentClientBuilder Logger(Action<string> logger) { LoggerValue = logger; return this; }
        /// <summary>Own HTTP handler, e.g. from IHttpClientFactory or for tests.</summary>
        public TrustComponentClientBuilder HttpMessageHandler(HttpMessageHandler handler) { MessageHandler = handler; return this; }

        public TrustComponentClient Build() => new TrustComponentClient(this);
    }
}
