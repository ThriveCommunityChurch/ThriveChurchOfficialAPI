/*
    MIT License

    Copyright (c) 2026 Thrive Community Church

    Permission is hereby granted, free of charge, to any person obtaining a copy
    of this software and associated documentation files (the "Software"), to deal
    in the Software without restriction, including without limitation the rights
    to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
    copies of the Software, and to permit persons to whom the Software is
    furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all
    copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
    IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
    OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
    SOFTWARE.
*/

using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Hosting;

namespace ThriveChurchOfficialAPI
{
    #pragma warning disable CS1591

    public static class Program
    {
        // Defaults only: appsettings and environment variables (Logging__LogLevel__Microsoft) still win
        private static readonly Dictionary<string, string> LoggingDefaults = new()
        {
            ["Logging:LogLevel:Default"] = "Information",
            ["Logging:LogLevel:Microsoft"] = "Warning",
            ["Logging:LogLevel:Microsoft.Hosting.Lifetime"] = "Information",
            ["Logging:LogLevel:System"] = "Warning",
            ["Logging:LogLevel:AspNetCoreRateLimit"] = "Warning"
        };

        public static void Main(string[] args)
        {
            CreateHostBuilder(args).Build().Run();
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureAppConfiguration(config =>
                    config.Sources.Insert(0, new MemoryConfigurationSource { InitialData = LoggingDefaults }))
                .ConfigureWebHostDefaults(webBuilder => webBuilder
                    .UseKestrel(options => {
                        // Listen on all interfaces for container deployment
                        var port = int.Parse(Environment.GetEnvironmentVariable("PORT") ?? "8080");
                        options.Listen(IPAddress.Any, port);
                    })
                    .UseStartup<Startup>());
    }

    #pragma warning restore CS1591
}