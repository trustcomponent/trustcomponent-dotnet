using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace TrustComponent
{
    /// <summary>
    /// The single HTTP path of the SDK: retries what the API reserves for retries (429 with Retry-After, 502/503/504,
    /// no response at all), warns once per deprecated operation and turns every other non-2xx answer into a typed
    /// <see cref="TrustComponentException"/> before the generated code sees it. Every write carries an Idempotency-Key
    /// (the caller's or a new one) that stays the same across the retries, so a retry never acts twice.
    /// </summary>
    internal sealed class SdkHttpHandler : DelegatingHandler
    {
        private static readonly HashSet<int> RetryableStatus = new HashSet<int> { 502, 503, 504 };
        private const int MaxRetryAfterSeconds = 60;
        private const string IdempotencyKey = "Idempotency-Key";
        internal static readonly AsyncLocal<string> ScopedIdempotencyKey = new AsyncLocal<string>();
        private static readonly HashSet<string> WriteMethods = new HashSet<string> { "POST", "PUT", "PATCH", "DELETE" };
        private static readonly ConcurrentDictionary<string, bool> WarnedOperations = new ConcurrentDictionary<string, bool>();
        private static readonly Regex Uuid = new Regex("[0-9a-f]{8}-[0-9a-f-]{27}", RegexOptions.IgnoreCase);
        private static readonly Random Jitter = new Random();

        private readonly string _apiKey;
        private readonly string _userAgent;
        private readonly string _sdkHeader;
        private readonly TimeSpan _timeout;
        private readonly int _maxRetries;
        private readonly bool _deprecationWarnings;
        private readonly Action<string> _logger;

        internal SdkHttpHandler(HttpMessageHandler inner, string apiKey, string userAgent, string sdkHeader, TimeSpan timeout, int maxRetries, bool deprecationWarnings, Action<string> logger) : base(inner)
        {
            _apiKey = apiKey;
            _userAgent = userAgent;
            _sdkHeader = sdkHeader;
            _timeout = timeout;
            _maxRetries = maxRetries;
            _deprecationWarnings = deprecationWarnings;
            _logger = logger;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove("Authorization");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);
            request.Headers.Remove("User-Agent");
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.Remove("TrustComponent-Sdk");
            request.Headers.TryAddWithoutValidation("TrustComponent-Sdk", _sdkHeader);
            if (WriteMethods.Contains(request.Method.Method.ToUpperInvariant()) && !request.Headers.Contains(IdempotencyKey))
                request.Headers.TryAddWithoutValidation(IdempotencyKey, ScopedIdempotencyKey.Value ?? Guid.NewGuid().ToString());
            var body = request.Content == null ? null : await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            var contentHeaders = request.Content?.Headers.ToList();

            for (var attempt = 0; ; attempt++)
            {
                if (attempt > 0) request = Clone(request, body, contentHeaders);
                HttpResponseMessage response;
                using (var attemptTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    attemptTimeout.CancelAfter(_timeout);
                    response = null;
                    try
                    {
                        response = await base.SendAsync(request, attemptTimeout.Token).ConfigureAwait(false);
                        // read here, so a connection lost in the middle of the answer is retried like one lost before it
                        if (response.IsSuccessStatusCode && response.Content != null) await response.Content.LoadIntoBufferAsync().ConfigureAwait(false);
                    }
                    catch (Exception e) when ((e is HttpRequestException || e is IOException || e is OperationCanceledException) && !cancellationToken.IsCancellationRequested)
                    {
                        response?.Dispose();
                        if (attempt < _maxRetries)
                        {
                            await Task.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                        throw new ConnectionException("TrustComponent API not reachable: " + e.Message, e);
                    }
                }

                WarnIfDeprecated(request, response);
                var status = (int)response.StatusCode;
                if (status >= 200 && status < 300) return response;

                var text = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var retryAfter = RetryAfterSeconds(response);
                var retryable = RetryableStatus.Contains(status) || (status == 429 && retryAfter.HasValue);
                if (retryable && attempt < _maxRetries && (retryAfter ?? 0) <= MaxRetryAfterSeconds)
                {
                    response.Dispose();
                    await Task.Delay(retryAfter.HasValue ? TimeSpan.FromSeconds(retryAfter.Value) : Backoff(attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                response.Dispose();
                throw TrustComponentException.Of(status, ProblemOf(text), retryAfter);
            }
        }

        private static HttpRequestMessage Clone(HttpRequestMessage original, byte[] body, List<KeyValuePair<string, IEnumerable<string>>> contentHeaders)
        {
            var copy = new HttpRequestMessage(original.Method, original.RequestUri);
            foreach (var header in original.Headers) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (body != null)
            {
                copy.Content = new ByteArrayContent(body);
                foreach (var header in contentHeaders) copy.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            return copy;
        }

        private static TimeSpan Backoff(int attempt)
        {
            int jitter;
            lock (Jitter) jitter = Jitter.Next(250);
            return TimeSpan.FromMilliseconds(Math.Min(500 * (1 << attempt), 8000) + jitter);
        }

        private static int? RetryAfterSeconds(HttpResponseMessage response)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter == null) return null;
            if (retryAfter.Delta.HasValue) return Math.Max(0, (int)retryAfter.Delta.Value.TotalSeconds);
            if (retryAfter.Date.HasValue) return Math.Max(0, (int)(retryAfter.Date.Value - DateTimeOffset.UtcNow).TotalSeconds);
            return null;
        }

        private static IDictionary<string, object> ProblemOf(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return JsonConvert.DeserializeObject<Dictionary<string, object>>(text); }
            catch (JsonException) { return null; }
        }

        private void WarnIfDeprecated(HttpRequestMessage request, HttpResponseMessage response)
        {
            if (!_deprecationWarnings || !response.Headers.Contains("Deprecation")) return;
            var operation = request.Method.Method + " " + Uuid.Replace(request.RequestUri.AbsolutePath, "{id}");
            if (!WarnedOperations.TryAdd(operation, true)) return;
            var sunset = response.Headers.TryGetValues("Sunset", out var values) ? " and will be switched off on " + values.First() : "";
            _logger(TrustComponentMessage(operation, sunset));
        }

        private static string TrustComponentMessage(string operation, string sunset) => $"TrustComponent: {operation} is deprecated{sunset}. Update the TrustComponent SDK.";
    }
}
