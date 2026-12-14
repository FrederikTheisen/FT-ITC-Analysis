using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AnalysisITC.Core.Application
{
    public sealed class LaunchStatistics
    {
        const string Endpoint = "https://ft-itc.org/api/usage/launch";
        static readonly LaunchStatistics ProcessReporter = new LaunchStatistics();
        int attempted;

        internal LaunchStatistics() { }

        public static void CheckInBackground(string platform)
        {
#if !DEBUG
            var version = AppVersion.FullVersionString;
            if (!ShouldSend(AppSettings.PerformOnlineChecksOnLaunch, platform, version)) return;
            _ = Task.Run(() => ProcessReporter.ReportOnceAsync(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnalysisITC", platform),
                platform, version, () => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false },
                TimeSpan.FromSeconds(2)));
#endif
        }

        static bool Supported(string platform) => platform == "macos-native" || platform == "macos-avalonia"
            || platform == "windows-avalonia" || platform == "linux-avalonia";

        internal static bool ShouldSend(bool enabled, string platform, string version) =>
            enabled && Supported(platform) && Version.TryParse(version, out var release)
            && release.Build >= 0 && release.Revision == -1 && release.ToString() == version;

        internal async Task ReportOnceAsync(string directory, string platform, string version,
            Func<HttpMessageHandler> createHandler, TimeSpan timeout)
        {
            if (Interlocked.Exchange(ref attempted, 1) != 0) return;
            try
            {
                var installationId = InstallationId(directory);
                using (var client = new HttpClient(createHandler()) { Timeout = timeout })
                using (var request = new HttpRequestMessage(HttpMethod.Post, Endpoint))
                {
                    request.Content = new StringContent(JsonSerializer.Serialize(new { installationId, platform, version }),
                        Encoding.UTF8, "application/json");
                    using (await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false)) { }
                }
            }
            catch (Exception)
            {
                // Optional reporting must not interrupt startup or queue a later attempt.
            }
        }

        internal static Guid InstallationId(string directory)
        {
            var path = Path.Combine(directory, "installation-id");
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(directory);
                var id = Guid.NewGuid();
                var temporary = Path.Combine(directory, id.ToString("N") + ".tmp");
                try
                {
                    File.WriteAllText(temporary, id.ToString("D"));
                    try { File.Move(temporary, path); }
                    catch (IOException) when (File.Exists(path)) { /* Another process published the ID first. */ }
                }
                finally { File.Delete(temporary); }
            }
            return Guid.ParseExact(File.ReadAllText(path), "D");
        }
    }
}
