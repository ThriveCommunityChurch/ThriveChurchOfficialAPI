using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Repositories;
using ThriveChurchOfficialAPI.Services;

namespace ThriveChurchOfficialAPI.Tests.Integration
{
    /// <summary>
    /// Runs the real pipeline with production settings and checks everything it prints
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class RequestLogTests
    {
        private const string Password = "Hunter2-Secret!";
        private const string BadToken = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzZWNyZXQifQ.c2VjcmV0LXNpZ25hdHVyZQ";

        private static readonly Dictionary<string, string> Settings = new()
        {
            ["JWT__SecretKey"] = "TestSecretKey123456789012345678901234567890",
            ["JWT__Issuer"] = "TestIssuer",
            ["JWT__Audience"] = "TestAudience",
            ["RedisConnectionString"] = null
        };

        private readonly Mock<IConfigService> _configService = new();
        private readonly Mock<IUserRepository> _userRepository = new();
        private readonly Mock<IRefreshTokenRepository> _refreshTokenRepository = new();
        private readonly Dictionary<string, string> _previousSettings = new();

        [TestInitialize]
        public void Setup()
        {
            foreach (var (key, value) in Settings)
            {
                _previousSettings[key] = Environment.GetEnvironmentVariable(key);
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var (key, value) in _previousSettings)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        [TestMethod]
        public async Task WrongToken_PrintsOneLine()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/config/all?key=query-secret");
            request.Headers.Add("Authorization", $"Bearer {BadToken}");
            request.Headers.Add("X-Forwarded-For", "203.0.113.7");
            request.Headers.TryAddWithoutValidation("User-Agent", "ThriveApp/1.0 (iPhone)");

            var (status, output) = await SendAsync(request);

            Assert.AreEqual(HttpStatusCode.Unauthorized, status);
            StringAssert.Matches(SingleLine(output), new Regex(
                @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z \[INF\] GET /api/config/all 401 \d+(\.\d+)?ms 203\.0\.113\.7 ""ThriveApp/1\.0 \(iPhone\)""$"));
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task Time_IsUtc()
        {
            var before = DateTime.UtcNow.AddSeconds(-1);

            var (_, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/nothing-here"));

            var printed = DateTimeOffset.Parse(SingleLine(output).Split(' ')[0]).UtcDateTime;
            Assert.IsTrue(printed >= before && printed <= DateTime.UtcNow.AddSeconds(1), $"{printed:O}");
        }

        [TestMethod]
        public async Task FailedLogin_UnknownUser_PrintsOneLine()
        {
            _userRepository.Setup(r => r.GetUserByUsernameAsync(It.IsAny<string>()))
                .ReturnsAsync(new SystemResponse<User>((User)null, "ok"));

            var (status, output) = await SendAsync(LoginRequest());

            Assert.AreEqual(HttpStatusCode.Unauthorized, status);
            StringAssert.Contains(SingleLine(output), "POST /api/authentication/login 401 ");
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task FailedLogin_WrongPassword_PrintsOneLine()
        {
            var user = new User
            {
                Id = "507f1f77bcf86cd799439011",
                IsActive = true,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("something else", 4)
            };
            _userRepository.Setup(r => r.GetUserByUsernameAsync(It.IsAny<string>()))
                .ReturnsAsync(new SystemResponse<User>(user, "ok"));
            _userRepository.Setup(r => r.RecordFailedLoginAttemptAsync(user.Id))
                .ReturnsAsync(new SystemResponse<User>(user, "ok"));

            var (status, output) = await SendAsync(LoginRequest());

            Assert.AreEqual(HttpStatusCode.Unauthorized, status);
            SingleLine(output);
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task UnknownRefreshToken_PrintsOneLine()
        {
            _refreshTokenRepository.Setup(r => r.GetRefreshTokenAsync(It.IsAny<string>()))
                .ReturnsAsync(() => new SystemResponse<RefreshToken>(true, "Refresh token not found"));

            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/authentication/refresh")
            {
                Content = Json($"{{\"RefreshToken\":\"{BadToken}\"}}")
            });

            Assert.AreEqual(HttpStatusCode.Unauthorized, status);
            SingleLine(output);
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task Ok_PrintsOneLine()
        {
            _configService.Setup(s => s.GetConfigValue("query-secret"))
                .ReturnsAsync(new SystemResponse<ConfigurationResponse>(new ConfigurationResponse(), "ok"));

            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/config?setting=query-secret"));

            Assert.AreEqual(HttpStatusCode.OK, status);
            StringAssert.Contains(SingleLine(output), "GET /api/config 200 ");
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task BadRequest_PrintsOneLine()
        {
            _configService.Setup(s => s.GetConfigValue("query-secret"))
                .ReturnsAsync(() => new SystemResponse<ConfigurationResponse>(true, "Unable to find query-secret"));

            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/config?setting=query-secret"));

            Assert.AreEqual(HttpStatusCode.BadRequest, status);
            SingleLine(output);
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task NotFound_PrintsOneLine()
        {
            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/nothing-here"));

            Assert.AreEqual(HttpStatusCode.NotFound, status);
            StringAssert.Contains(SingleLine(output), "GET /api/nothing-here 404 ");
        }

        [TestMethod]
        [DataRow("/health")]
        [DataRow("/api/health")]
        [DataRow("/api/health/live")]
        [DataRow("/api/health/ready")]
        [DataRow("/health/")]
        [DataRow("/api/health/live/")]
        public async Task HealthyHealthCheck_PrintsNothing(string path)
        {
            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

            Assert.AreEqual(HttpStatusCode.OK, status);
            Assert.AreEqual("", output);
        }

        [TestMethod]
        public async Task RefusedHealthCheck_PrintsOneLine()
        {
            var (status, output) = await SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/health/live"));

            Assert.AreEqual(HttpStatusCode.MethodNotAllowed, status);
            StringAssert.Contains(SingleLine(output), "POST /api/health/live 405 ");
        }

        [TestMethod]
        public async Task UnexpectedError_PrintsItsLineAndTheExceptionOnce()
        {
            // Headers, query values and bodies stay out, whatever the exception says
            _configService.Setup(s => s.GetConfigValue(It.IsAny<string>()))
                .ThrowsAsync(new InvalidOperationException("skipped a step"));

            var request = new HttpRequestMessage(HttpMethod.Get, "/api/config?setting=query-secret");
            request.Headers.Add("Authorization", $"Bearer {BadToken}");

            var (status, output) = await SendAsync(request);

            Assert.AreEqual(HttpStatusCode.InternalServerError, status);
            Assert.AreEqual(1, Regex.Matches(output, @"GET /api/config 500 ").Count, output);
            Assert.AreEqual(1, Regex.Matches(output, "InvalidOperationException: skipped a step").Count, output);
            StringAssert.Contains(output, "   at ThriveChurchOfficialAPI.Controllers.ConfigController.GetConfigValue");
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task CaughtDatabaseError_StillPrintsTheExceptionOnce()
        {
            _userRepository.Setup(r => r.GetUserByUsernameAsync(It.IsAny<string>()))
                .ReturnsAsync(() => new SystemResponse<User>(true, "Error finding user", new TimeoutException("database is down")));

            var (status, output) = await SendAsync(LoginRequest());

            Assert.AreEqual(HttpStatusCode.Unauthorized, status);
            Assert.AreEqual(1, Regex.Matches(output, "POST /api/authentication/login 401 ").Count, output);
            Assert.AreEqual(1, Regex.Matches(output, "TimeoutException: database is down").Count, output);
            AssertNoSecrets(output);
        }

        [TestMethod]
        public async Task CallerAddress_IgnoresWhatTheCallerMadeUp()
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/nothing-here");
            request.Headers.Add("X-Forwarded-For", "10.9.8.7, 10.9.8.6, 203.0.113.7");
            request.Headers.Add("X-Real-IP", "10.9.8.5");

            var (_, output) = await SendAsync(request);

            StringAssert.Contains(SingleLine(output), "ms 203.0.113.7 ");
            Assert.IsFalse(output.Contains("10.9.8."), output);
        }

        [TestMethod]
        public async Task CallerAddress_UsesTheLastOfSeveralHeaders()
        {
            var (_, output) = await SendAsync(context =>
            {
                context.Request.Headers["X-Forwarded-For"] = new[] { "10.9.8.7", "2001:db8::7" };
            });

            StringAssert.Contains(SingleLine(output), "ms 2001:db8::7 ");
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("not an address")]
        public async Task CallerAddress_FallsBackToTheConnection(string forwardedFor)
        {
            var (_, output) = await SendAsync(context =>
            {
                context.Request.Headers["X-Forwarded-For"] = forwardedFor;
                context.Request.Headers["X-Real-IP"] = "10.9.8.5";
                context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.4");
            });

            StringAssert.Contains(SingleLine(output), "ms 198.51.100.4 ");
        }

        [TestMethod]
        public async Task CallerText_CannotAddLinesAndIsCut()
        {
            var (_, output) = await SendAsync(context =>
            {
                context.Request.Path = "/a\r\nb\u2028c/" + new string('p', 5000);
                context.Request.Headers["User-Agent"] = "x\r\ny\u001b\u0085\u2028\u2029z" + new string('u', 5000);
            });

            var line = SingleLine(output);
            StringAssert.Contains(line, "GET /a%0D%0Ab%E2%80%A8c/ppp");
            StringAssert.Contains(line, "\"x  y    z" + new string('u', 247) + "\"");
            Assert.IsTrue(line.Length < 700, $"{line.Length}");
        }

        private static HttpRequestMessage LoginRequest() => new(HttpMethod.Post, "/api/authentication/login")
        {
            Content = Json($"{{\"Username\":\"someone@example.com\",\"Password\":\"{Password}\"}}")
        };

        private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

        private Task<(HttpStatusCode Status, string Output)> SendAsync(HttpRequestMessage request) =>
            CaptureAsync(async server =>
            {
                using var client = server.CreateClient();
                using var response = await client.SendAsync(request);
                await response.Content.ReadAsStringAsync();
                return response.StatusCode;
            });

        private Task<(HttpStatusCode Status, string Output)> SendAsync(Action<Microsoft.AspNetCore.Http.HttpContext> configure) =>
            CaptureAsync(async server =>
            {
                var context = await server.SendAsync(c =>
                {
                    c.Request.Method = "GET";
                    c.Request.Path = "/api/nothing-here";
                    configure(c);
                });
                return (HttpStatusCode)context.Response.StatusCode;
            });

        /// <summary>
        /// Everything printed for the request, by both Serilog and the framework, without the start and stop messages
        /// </summary>
        private async Task<(HttpStatusCode Status, string Output)> CaptureAsync(Func<TestServer, Task<HttpStatusCode>> send)
        {
            var console = Console.Out;
            var captured = new StringWriter();
            Console.SetOut(TextWriter.Synchronized(captured));

            HttpStatusCode status;
            try
            {
                // Disposing the factory flushes the framework's console queue
                await using var factory = new WebApplicationFactory<Startup>().WithWebHostBuilder(builder => builder
                    .UseEnvironment("Production")
                    .ConfigureTestServices(services =>
                    {
                        services.AddSingleton(_configService.Object);
                        services.AddSingleton(_userRepository.Object);
                        services.AddSingleton(_refreshTokenRepository.Object);
                        services.AddSingleton<IMfaRepository>(new Services.InMemoryMfaRepository());
                    }));
                status = await send(factory.Server);
            }
            finally
            {
                Console.SetOut(console);
            }

            var output = captured.ToString().Split("Service started." + Environment.NewLine, 2)[1];
            output = Regex.Replace(output, @"^info: Microsoft\.Hosting\.Lifetime\[\d+\]\r?\n.*\r?\n", "", RegexOptions.Multiline);
            return (status, output);
        }

        private static string SingleLine(string output)
        {
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(1, lines.Length, output);
            return lines.Single().TrimEnd('\r');
        }

        private static void AssertNoSecrets(string output)
        {
            foreach (var secret in new[] { BadToken, Password, "query-secret", "someone@example.com", "Bearer" })
            {
                Assert.IsFalse(output.Contains(secret, StringComparison.OrdinalIgnoreCase), output);
            }
        }
    }
}
