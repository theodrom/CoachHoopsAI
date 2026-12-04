using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using CoachHoopsAI.Api.Authorization;

namespace CoachHoopsAI.Api.Tests.Host;

// Regression guard for the owner key in error responses, through the REAL API pipeline.
//
// The repository has no in-process host (no WebApplicationFactory/TestServer package), so
// this test starts the built API (CoachHoopsAI.Api.dll, copied into this project's output by
// the project reference) as a child process in Development, on a free local port, with:
//   - one synthetic owner (only the hash of a key generated here);
//   - a connection string to a closed local port, so every database call fails with an
//     unexpected exception. No database is created, read or changed.
//
// In Development the framework's exception page answers an unhandled exception with the
// request's headers - including "Authorization: OwnerKey <key>". Owner routes have their own
// exception handler (Program.cs) that must answer with a plain 500 instead. A control request
// on a non-owner route shows the exception page is really active in this host, so the owner
// assertions cannot pass merely because the host is not in Development.
public sealed class OwnerRouteErrorResponseTests
{
    private const string GenericTitle = "The owner request failed.";

    [Fact]
    public async Task OwnerRoute_UnexpectedFailureInDevelopment_IsAGeneric500_WithoutTheKeyOrTheRequestHeaders()
    {
        var key = "synthetic-owner-key-" + Guid.NewGuid().ToString("N");
        var probe = "probe-" + Guid.NewGuid().ToString("N");

        await using var api = await RunningApi.StartAsync(OwnerAccess.HashKey(key));
        using var http = new HttpClient { BaseAddress = api.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };

        // Control: a non-owner route that hits the database gets the Development exception
        // page, which echoes the request headers (here the probe header).
        using (var control = new HttpRequestMessage(HttpMethod.Get, "api/game-sessions?page=1&pageSize=1"))
        {
            control.Headers.Add("X-Regression-Probe", probe);
            var controlResponse = await http.SendAsync(control);
            var controlBody = await controlResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.InternalServerError, controlResponse.StatusCode);
            Assert.Contains(probe, controlBody);
        }

        // Owner routes: a write and a read, both failing in the database with a valid key.
        var requests = new Func<HttpRequestMessage>[]
        {
            () => new HttpRequestMessage(HttpMethod.Post, "api/owner/competition-feeds")
            {
                Content = new StringContent(
                    """{"competitionName":"Synthetic League","country":"Nowhere","providerId":"synthetic-feed","externalCompetitionId":"SYN-1","enabled":false}""",
                    Encoding.UTF8, "application/json")
            },
            () => new HttpRequestMessage(HttpMethod.Get, "api/owner/competition-feeds")
        };

        foreach (var create in requests)
        {
            using var request = create();
            request.Headers.Authorization = new AuthenticationHeaderValue(OwnerAccess.Scheme, key);
            request.Headers.Add("X-Regression-Probe", probe);

            var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            var what = $"{request.Method} {request.RequestUri}";

            Assert.True(response.StatusCode == HttpStatusCode.InternalServerError, $"{what}: {(int)response.StatusCode}");
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains(GenericTitle, body);
            Assert.DoesNotContain(key, body);
            Assert.DoesNotContain(probe, body);
            Assert.DoesNotContain("Authorization", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("HEADERS", body);
            Assert.DoesNotContain("Exception", body);
        }

        // The failures are logged, but the key never is.
        Assert.DoesNotContain(key, api.Output);
    }

    // The built API as a child process, stopped (with its process tree) on dispose.
    private sealed class RunningApi : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _output = new();

        private RunningApi(Process process, Uri baseAddress)
        {
            _process = process;
            BaseAddress = baseAddress;
        }

        public Uri BaseAddress { get; }

        public string Output
        {
            get { lock (_output) return _output.ToString(); }
        }

        public static async Task<RunningApi> StartAsync(string ownerKeyHash)
        {
            var directory = AppContext.BaseDirectory;
            var dll = Path.Combine(directory, "CoachHoopsAI.Api.dll");
            Assert.True(File.Exists(dll), $"The built API was not found at {dll}.");

            var port = FreePort();
            var info = new ProcessStartInfo(DotnetHost(), $"\"{dll}\"")
            {
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            info.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            info.Environment["DOTNET_ENVIRONMENT"] = "Development";
            info.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
            info.Environment["ConnectionStrings__CoachHoopsAI"] =
                "Server=tcp:127.0.0.1,1;Database=CoachHoopsAI_Unreachable;Integrated Security=True;Connect Timeout=3;Encrypt=False";
            info.Environment["Ai__Provider"] = "Fake";
            info.Environment["OwnerAccess__Owners__0__Name"] = "Synthetic Owner";
            info.Environment["OwnerAccess__Owners__0__KeySha256"] = ownerKeyHash;
            info.Environment["CompetitionFeeds__Providers__synthetic-feed__DisplayName"] = "Synthetic feed";

            var process = Process.Start(info) ?? throw new InvalidOperationException("The API process did not start.");
            var api = new RunningApi(process, new Uri($"http://127.0.0.1:{port}/"));
            process.OutputDataReceived += (_, e) => api.Append(e.Data);
            process.ErrorDataReceived += (_, e) => api.Append(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await api.WaitUntilListeningAsync();
                return api;
            }
            catch
            {
                await api.DisposeAsync();
                throw;
            }
        }

        private void Append(string? line)
        {
            if (line is null) return;
            lock (_output) _output.AppendLine(line);
        }

        // Ready when an owner route answers (401 without a key needs no database).
        private async Task WaitUntilListeningAsync()
        {
            using var http = new HttpClient { BaseAddress = BaseAddress, Timeout = TimeSpan.FromSeconds(5) };
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline)
            {
                if (_process.HasExited)
                    throw new InvalidOperationException($"The API exited with code {_process.ExitCode}:\n{Output}");
                try
                {
                    var response = await http.GetAsync("api/owner/me");
                    if (response.StatusCode == HttpStatusCode.Unauthorized)
                        return;
                }
                catch (HttpRequestException)
                {
                    // Not listening yet.
                }
                catch (TaskCanceledException)
                {
                    // Not answering yet.
                }
                await Task.Delay(250);
            }
            throw new TimeoutException($"The API did not start listening within 60 seconds:\n{Output}");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process.WaitForExitAsync();
                }
            }
            finally
            {
                _process.Dispose();
            }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        // The dotnet host running these tests (set by the SDK), else "dotnet" on the PATH.
        private static string DotnetHost() =>
            Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host && File.Exists(host) ? host : "dotnet";
    }
}
