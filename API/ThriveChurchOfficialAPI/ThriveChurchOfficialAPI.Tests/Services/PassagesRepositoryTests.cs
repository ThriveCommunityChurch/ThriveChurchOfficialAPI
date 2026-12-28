using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Serilog;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using ThriveChurchOfficialAPI.Repositories;
using ThriveChurchOfficialAPI.Tests.Utilities;

namespace ThriveChurchOfficialAPI.Tests.Services
{
    [TestClass]
    [DoNotParallelize]
    public class PassagesRepositoryTests
    {
        [TestMethod]
        public async Task EsvFailure_WarnsWithTheStatusOnly()
        {
            using var esv = StartServer(out var address);
            var answer = Task.Run(async () =>
            {
                var context = await esv.GetContextAsync();
                context.Response.StatusCode = 503;
                context.Response.Close();
            });

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["MongoConnectionString"] = "mongodb://127.0.0.1:1",
                ["EsvApiKey"] = "key-secret",
                ["OverrideEsvApiKey"] = "false"
            }).Build();

            var previousLogger = Log.Logger;
            var output = new CollectingSink();
            Log.Logger = new LoggerConfiguration().WriteTo.Sink(output).CreateLogger();
            try
            {
                var result = await new PassagesRepository(configuration).GetPassages($"{address}?q=query-secret", "key-secret");
                await answer;

                Assert.IsNull(result);
            }
            finally
            {
                Log.Logger = previousLogger;
            }

            Assert.AreEqual("ESV API request failed with status 503", output.ToString().Trim());
        }

        private static HttpListener StartServer(out string address)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            probe.Stop();

            var server = new HttpListener();
            server.Prefixes.Add(address);
            server.Start();
            return server;
        }
    }
}
