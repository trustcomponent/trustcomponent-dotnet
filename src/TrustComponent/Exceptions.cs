using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace TrustComponent
{
    /// <summary>
    /// Every error the SDK raises. <see cref="Status"/> is the HTTP status (0 when no response arrived), <see cref="Code"/> the stable reason of the API,
    /// <see cref="Extensions"/> the further members of the problem body, e.g. <c>scanId</c> on <c>409 scan_running</c>.
    /// </summary>
    public class TrustComponentException : Exception
    {
        private static readonly HashSet<string> StandardProblemMembers = new HashSet<string> { "type", "title", "status", "detail", "instance", "code" };
        private static readonly IReadOnlyDictionary<string, object> NoExtensions = new ReadOnlyDictionary<string, object>(new Dictionary<string, object>());

        public int Status { get; }
        public string Code { get; }
        public string Detail { get; }

        /// <summary>The further members of the problem body, never null; values as Json.NET decodes them (string, long, double, bool, JObject, JArray).</summary>
        public IReadOnlyDictionary<string, object> Extensions { get; private set; } = NoExtensions;

        public TrustComponentException(string message, int status, string code, string detail, Exception inner = null) : base(message, inner)
        {
            Status = status;
            Code = code;
            Detail = detail;
        }

        internal static TrustComponentException Of(int status, IDictionary<string, object> problem, int? retryAfterSeconds)
        {
            var exception = ByStatus(status, problem, retryAfterSeconds);
            if (problem != null)
                exception.Extensions = new ReadOnlyDictionary<string, object>(problem.Where(member => !StandardProblemMembers.Contains(member.Key)).ToDictionary(member => member.Key, member => member.Value));
            return exception;
        }

        private static TrustComponentException ByStatus(int status, IDictionary<string, object> problem, int? retryAfterSeconds)
        {
            var code = problem != null && problem.TryGetValue("code", out var c) ? c as string : null;
            var detail = problem != null && problem.TryGetValue("detail", out var d) ? d as string : null;
            var message = status == 407 ? "The proxy answered 407 Proxy Authentication Required: check the proxy credentials" : $"TrustComponent API answered {status}" + (code != null ? $" ({code})" : "") + (detail != null ? $": {detail}" : "");
            if (status == 410 && code == "operation_retired") return new OperationRetiredException(message + ". Update the TrustComponent SDK.", status, code, detail);
            switch (status)
            {
                case 400: case 422: return new InvalidRequestException(message, status, code, detail);
                case 401: return new AuthenticationException(message, status, code, detail);
                case 402: return new PaymentRequiredException(message, status, code, detail);
                case 403: return new PermissionException(message, status, code, detail);
                case 404: return new NotFoundException(message, status, code, detail);
                case 409: case 412: return new ConflictException(message, status, code, detail);
                case 423: return new LockedException(message, status, code, detail);
                case 410: return new GoneException(message, status, code, detail);
                case 429: return new RateLimitException(message, status, code, detail, retryAfterSeconds);
                default: return status >= 500 ? new ServerException(message, status, code, detail) : new TrustComponentException(message, status, code, detail);
            }
        }
    }

    public class InvalidRequestException : TrustComponentException { public InvalidRequestException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class AuthenticationException : TrustComponentException { public AuthenticationException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class PermissionException : TrustComponentException { public PermissionException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class PaymentRequiredException : TrustComponentException { public PaymentRequiredException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class LockedException : TrustComponentException { public LockedException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class NotFoundException : TrustComponentException { public NotFoundException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class ConflictException : TrustComponentException { public ConflictException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class GoneException : TrustComponentException { public GoneException(string m, int s, string c, string d) : base(m, s, c, d) { } }
    public class ServerException : TrustComponentException { public ServerException(string m, int s, string c, string d) : base(m, s, c, d) { } }

    /// <summary>The operation was switched off after its sunset. A newer SDK calls its successor.</summary>
    public class OperationRetiredException : TrustComponentException { public OperationRetiredException(string m, int s, string c, string d) : base(m, s, c, d) { } }

    /// <summary>No usable response arrived: timeout, DNS, connection refused, TLS failure, or an answer that is not one of the API (e.g. the page of a proxy). The original exception is the <see cref="Exception.InnerException"/>.</summary>
    public class ConnectionException : TrustComponentException { public ConnectionException(string m, Exception inner) : base(m, 0, null, null, inner) { } }

    /// <summary>The string is not a token of the TrustCaptcha widget.</summary>
    public class VerificationTokenInvalidException : TrustComponentException { public VerificationTokenInvalidException(string m) : base(m, 0, "verification_token_invalid", null) { } }

    public class RateLimitException : TrustComponentException
    {
        /// <summary>Seconds the API asked to wait, or null when the limit is final (the captcha retrieval limit).</summary>
        public int? RetryAfterSeconds { get; }

        public RateLimitException(string m, int s, string c, string d, int? retryAfterSeconds) : base(m, s, c, d) { RetryAfterSeconds = retryAfterSeconds; }
    }
}
