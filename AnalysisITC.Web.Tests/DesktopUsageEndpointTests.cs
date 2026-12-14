using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AnalysisITC.Web.Tests;

public sealed class DesktopUsageEndpointTests
{
    const string Route = "/api/usage/launch";
    const string Fields = """
        "installationId":"54b42f20-c5cf-450c-8e93-601bc8874e43","platform":"macos-native","version":"1.5.2"
        """;

    [Fact]
    public async Task EndpointAcceptsOnlyTheThreeDeclaredFieldsAndBoundsThePayload()
    {
        var directory = Directory.CreateTempSubdirectory("ftitc-launch-");
        try
        {
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                WebTestHostIsolation.ConfigureIsolatedHost(builder, directory.FullName);
                builder.UseSetting("DesktopUsage:Enabled", "true");
                builder.UseSetting("DesktopUsage:DatabasePath", Path.Combine(directory.FullName, "usage.db"));
            });
            using var client = factory.CreateClient();
            foreach (var (payload, expected) in new (string, HttpStatusCode)[]
            {
                ("{" + Fields + "}", HttpStatusCode.NoContent),
                ("{" + Fields + "}", HttpStatusCode.NoContent),
                ("{" + Fields + ",\"name\":\"sample\"}", HttpStatusCode.BadRequest),
                ("{" + Fields + ",\"version\":\"1.5.3\"}", HttpStatusCode.BadRequest),
                ("{" + Fields.Replace("macos-native", "invalid") + "}", HttpStatusCode.BadRequest),
                ("{" + Fields.Replace("1.5.2", "nightly") + "}", HttpStatusCode.BadRequest),
                ("{" + Fields.Replace("54b42f20-c5cf-450c-8e93-601bc8874e43", "abc") + "}", HttpStatusCode.BadRequest),
                ("{}", HttpStatusCode.BadRequest),
                ("[]", HttpStatusCode.BadRequest),
                ("{", HttpStatusCode.BadRequest),
                (new string(' ', 513), HttpStatusCode.RequestEntityTooLarge)
            })
            {
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(Route, content);
                Assert.Equal(expected, response.StatusCode);
                Assert.Empty(await response.Content.ReadAsStringAsync());
            }
            using var plain = new StringContent("{" + Fields + "}");
            using var wrongType = await client.PostAsync(Route, plain);
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);

            var report = factory.Services.GetRequiredService<DesktopUsageStore>().ReadReportSnapshot();
            Assert.Equal(2, report.AllTimeLaunches);
            Assert.Equal(1, Assert.Single(report.Periods, p => p.Kind == "7d").UniqueInstallations);
        }
        finally { directory.Delete(recursive: true); }
    }
}
