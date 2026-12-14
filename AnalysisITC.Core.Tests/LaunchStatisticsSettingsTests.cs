using AnalysisITC.Core.Application;
using System.IO;
using System.Linq;
using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace AnalysisITC.Core.Tests
{
    public sealed class LaunchStatisticsSettingsTests : IDisposable
    {
        readonly string directory = Directory.CreateTempSubdirectory("ftitc-launch-id-").FullName;

        public void Dispose() => Directory.Delete(directory, recursive: true);

        [Fact]
        public void MacEditionsKeepSeparateInstallationIdsAcrossLaunches()
        {
            var native = Path.Combine(directory, "macos-native");
            var avalonia = Path.Combine(directory, "macos-avalonia");
            var nativeId = LaunchStatistics.InstallationId(native);
            var avaloniaId = LaunchStatistics.InstallationId(avalonia);

            Assert.NotEqual(Guid.Empty, nativeId);
            Assert.NotEqual(Guid.Empty, avaloniaId);
            Assert.NotEqual(nativeId, avaloniaId);
            Assert.Equal(nativeId, LaunchStatistics.InstallationId(native));
            Assert.Equal(avaloniaId, LaunchStatistics.InstallationId(avalonia));
        }

        [Theory]
        [InlineData(true, "macos-native", "1.5.2", true)]
        [InlineData(true, "macos-avalonia", "1.5.2", true)]
        [InlineData(true, "windows-avalonia", "1.5.2", true)]
        [InlineData(true, "linux-avalonia", "1.5.2", true)]
        [InlineData(false, "macos-native", "1.5.2", false)]
        [InlineData(true, "macos-native", "1.5.2-beta", false)]
        [InlineData(true, "unknown", "1.5.2", false)]
        public void SendingRequiresEnabledPreferenceSupportedPlatformAndNumericVersion(
            bool enabled, string platform, string version, bool expected)
            => Assert.Equal(expected, LaunchStatistics.ShouldSend(enabled, platform, version));

        [Fact]
        public async Task SendsExactThreeFieldPayloadOnlyOnce()
        {
            var sender = new LaunchStatistics();
            var handler = new CaptureHandler();
            var launches = Enumerable.Range(0, 4).Select(_ => sender.ReportOnceAsync(directory,
                "macos-native", "1.5.2", () => handler, TimeSpan.FromSeconds(2)));
            await Task.WhenAll(launches);
            Assert.Equal(1, handler.CallCount);
            Assert.Equal(HttpMethod.Post, handler.Method);
            Assert.Equal("https://ft-itc.org/api/usage/launch", handler.Uri.ToString());
            using var json = JsonDocument.Parse(handler.Body);
            var fields = json.RootElement;
            Assert.Equal(new[] { "installationId", "platform", "version" }, fields.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
            Assert.Equal(LaunchStatistics.InstallationId(directory), fields.GetProperty("installationId").GetGuid());
            Assert.Equal("macos-native", fields.GetProperty("platform").GetString());
            Assert.Equal("1.5.2", fields.GetProperty("version").GetString());
        }

        [Fact]
        public async Task TimedOutRequestIsNotRetried()
        {
            var sender = new LaunchStatistics();
            var handler = new TimeoutHandler();
            await sender.ReportOnceAsync(directory, "linux-avalonia", "1.5.2", () => handler, TimeSpan.FromMilliseconds(50));
            await sender.ReportOnceAsync(directory, "linux-avalonia", "1.5.2", () => handler, TimeSpan.FromMilliseconds(50));
            Assert.Equal(1, handler.CallCount);
        }

        sealed class CaptureHandler : HttpMessageHandler
        {
            public int CallCount { get; private set; }
            public HttpMethod Method { get; private set; }
            public Uri Uri { get; private set; }
            public string Body { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                Method = request.Method;
                Uri = request.RequestUri;
                Body = await request.Content.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        }

        sealed class TimeoutHandler : HttpMessageHandler
        {
            public int CallCount { get; private set; }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                CallCount++;
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        }
    }
}
