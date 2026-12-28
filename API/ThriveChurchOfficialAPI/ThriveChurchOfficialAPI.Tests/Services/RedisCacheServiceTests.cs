using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Serilog;
using StackExchange.Redis;
using System;
using System.Net;
using ThriveChurchOfficialAPI.Core;
using ThriveChurchOfficialAPI.Tests.Utilities;

namespace ThriveChurchOfficialAPI.Tests.Services
{
    [TestClass]
    [DoNotParallelize]
    public class RedisCacheServiceTests
    {
        [TestMethod]
        public void ConnectionError_WarnsWithoutTheKeyValue()
        {
            var error = new RedisConnectionException(ConnectionFailureType.SocketFailure, "socket closed");
            var database = new Mock<IDatabase>();
            database.Setup(d => d.StringGet(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).Throws(error);
            database.Setup(d => d.KeyDelete(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).Throws(error);

            var redis = new Mock<IConnectionMultiplexer>();
            redis.Setup(r => r.IsConnected).Returns(true);
            redis.Setup(r => r.GetEndPoints(It.IsAny<bool>())).Returns(Array.Empty<EndPoint>());
            redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database.Object);

            var previousLogger = Log.Logger;
            var output = new CollectingSink();
            Log.Logger = new LoggerConfiguration().WriteTo.Sink(output).CreateLogger();
            try
            {
                var cache = new RedisCacheService(redis.Object, new ConfigurationBuilder().Build());
                cache.ReadFromCache<string>("thrive:blogs:search:query-secret:1:10");
                cache.RemoveFromCache("thrive:blogs:search:query-secret:1:10");
            }
            finally
            {
                Log.Logger = previousLogger;
            }

            StringAssert.Contains(output.ToString(), "ReadFromCache for thrive:blogs: socket closed");
            StringAssert.Contains(output.ToString(), "RemoveFromCache for thrive:blogs: socket closed");
            Assert.IsFalse(output.ToString().Contains("query-secret"), output.ToString());
        }
    }
}
