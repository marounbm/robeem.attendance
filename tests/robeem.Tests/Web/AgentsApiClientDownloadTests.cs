using System.Net;
using System.Net.Http.Headers;
using System.Text;
using robeem.Web.ApiClients;

namespace robeem.Tests.Web;

/// <summary>Downloading an agent's package through the Web's client: the file is read as it is sent on, never held whole first.</summary>
public sealed class AgentsApiClientDownloadTests
{
    [Fact]
    public async Task APackage_IsHandedOverAsAStream_NamedByTheApi_AndTheResponseIsKeptOpenUntilItIsDisposed()
    {
        var handler = new PackageHandler(HttpStatusCode.OK, [1, 2, 3, 4], "robeem-agent-demo-key1-win-x64.zip");
        var client = new AgentsApiClient(handler.CreateClient());

        using var package = await client.DownloadPackageAsync(7, "win-x64", CancellationToken.None);

        Assert.NotNull(package);
        Assert.True(package.Succeeded);
        Assert.Null(package.Content);
        Assert.Equal("robeem-agent-demo-key1-win-x64.zip", package.FileName);
        Assert.Equal(4, package.Length);
        using var copy = new MemoryStream();
        await package.Stream!.CopyToAsync(copy);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, copy.ToArray());
        Assert.Equal("/api/attendance/agents/7/package", handler.Requests.Single().RequestUri!.AbsolutePath);
        Assert.Equal("platform=win-x64", handler.Requests.Single().RequestUri!.Query.TrimStart('?'));
    }

    [Fact]
    public async Task ARefusal_IsTheReasonTheApiGave_AndHasNoFile()
    {
        var handler = new PackageHandler(HttpStatusCode.Conflict, Encoding.UTF8.GetBytes("{\"title\":\"No published agent.\",\"detail\":\"Run publish-agent.ps1.\"}"), null, "application/problem+json");
        var client = new AgentsApiClient(handler.CreateClient());

        using var package = await client.DownloadPackageAsync(7, "win-x64", CancellationToken.None);

        Assert.NotNull(package);
        Assert.False(package.Succeeded);
        Assert.Equal("No published agent. Run publish-agent.ps1.", package.Problem);
    }

    [Fact]
    public async Task AnUnknownAgent_IsNull()
    {
        var client = new AgentsApiClient(new PackageHandler(HttpStatusCode.NotFound, [], null).CreateClient());

        Assert.Null(await client.DownloadConfigurationAsync(9, CancellationToken.None));
    }

    private sealed class PackageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly byte[] _body;
        private readonly string? _fileName;
        private readonly string _mediaType;

        public PackageHandler(HttpStatusCode status, byte[] body, string? fileName, string mediaType = "application/zip")
        {
            _status = status;
            _body = body;
            _fileName = fileName;
            _mediaType = mediaType;
        }

        public List<HttpRequestMessage> Requests { get; } = new();

        public HttpClient CreateClient() => new(this) { BaseAddress = new Uri("http://api.test/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var content = new ByteArrayContent(_body);
            content.Headers.ContentType = new MediaTypeHeaderValue(_mediaType);
            if (_fileName is not null)
            {
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = _fileName };
            }

            return Task.FromResult(new HttpResponseMessage(_status) { Content = content, RequestMessage = request });
        }
    }
}
