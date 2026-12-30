using AlctClient.Core;
using System.Net;
using System.Text;
using Xunit;

namespace AlctClient.Tests;

public class UpdateCheckerTests
{
    // 배포된 앱은 github.io 주소를 알고 있고, 그 주소는 지금 개인 도메인으로 넘어간다
    [Theory]
    [InlineData("0.1.1", true)]
    [InlineData("0.2.0", false)]
    [InlineData("0.3.0", false)]
    public async Task FindsNewerVersion_ThroughRedirect(string current, bool expected)
    {
        using var server = Serve(out var url, """{ "latest_version": "0.2.0", "download_url": "https://example.com/ALCT.exe", "release_notes": "노트" }""");

        var info = await UpdateChecker.CheckAsync(url + "old", Version.Parse(current));

        Assert.Equal(expected, info is not null);
        if (expected) Assert.Equal("0.2.0", info!.LatestVersion);
    }

    [Theory]
    [InlineData("""{ "latest_version": "0.2.0", "download_url": "http://example.com/ALCT.exe", "release_notes": "" }""")]  // https가 아님
    [InlineData("""{ "latest_version": "0.2.0" }""")]
    [InlineData("<html></html>")]
    public async Task IgnoresUnusableResponses(string body)
    {
        using var server = Serve(out var url, body);
        Assert.Null(await UpdateChecker.CheckAsync(url + "new", new Version(0, 1, 1)));
    }

    private static HttpListener Serve(out string url, string body)
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        url = $"http://localhost:{port}/";
        var listener = new HttpListener();
        listener.Prefixes.Add(url);
        listener.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var context = await listener.GetContextAsync();
                    if (context.Request.Url!.AbsolutePath == "/old/update/version.json")
                        context.Response.Redirect($"http://localhost:{port}/new/update/version.json");
                    else
                        await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
                    context.Response.Close();
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        });
        return listener;
    }
}
