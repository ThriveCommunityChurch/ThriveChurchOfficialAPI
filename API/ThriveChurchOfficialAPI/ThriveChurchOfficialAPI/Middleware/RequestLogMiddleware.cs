using Microsoft.AspNetCore.Http;
using Serilog;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace ThriveChurchOfficialAPI.Middleware
{
    /// <summary>
    /// Prints one line for every finished request. Never add query values, headers or bodies here
    /// </summary>
    public class RequestLogMiddleware
    {
        private const int MaxLength = 256;

        private static readonly PathString[] HealthPaths = { "/health", "/api/health", "/api/health/live", "/api/health/ready" };

        private readonly RequestDelegate _next;

        /// <summary>
        /// Request log C'tor
        /// </summary>
        /// <param name="next"></param>
        public RequestLogMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        /// <summary>
        /// Run the request, then print its line
        /// </summary>
        /// <param name="context"></param>
        /// <returns></returns>
        public async Task InvokeAsync(HttpContext context)
        {
            var start = Stopwatch.GetTimestamp();
            var path = context.Request.Path;

            try
            {
                await _next(context);
            }
            finally
            {
                var status = context.Response.StatusCode;

                if (status != StatusCodes.Status200OK || !HealthPaths.Contains(new PathString(path.Value?.TrimEnd('/'))))
                {
                    // The user agent stays last: it is the only value that can contain spaces
                    Log.Information("{Method} {Path} {Status} {Elapsed:0.0}ms {Caller} \"{UserAgent}\"",
                        Clean(context.Request.Method),
                        Clean(path.ToUriComponent()),
                        status,
                        Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                        GetCaller(context),
                        Clean(context.Request.Headers.UserAgent));
                }
            }
        }

        /// <summary>
        /// App Runner adds the real address as the last X-Forwarded-For entry. The caller can send any earlier ones
        /// </summary>
        private static string GetCaller(HttpContext context)
        {
            var last = context.Request.Headers["X-Forwarded-For"].ToString().Split(',')[^1].Trim();

            return IPEndPoint.TryParse(last, out var endpoint)
                ? endpoint.Address.ToString()
                : context.Connection.RemoteIpAddress?.ToString() ?? "-";
        }

        /// <summary>
        /// Cut to the maximum length and replace line breaks and other control characters
        /// </summary>
        private static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "-";
            }

            var characters = value
                .Take(MaxLength)
                .Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);

            return string.Concat(characters);
        }
    }
}
