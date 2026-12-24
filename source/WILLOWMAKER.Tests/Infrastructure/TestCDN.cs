namespace WILLOWMAKER.Tests.Infrastructure;

/// <summary>
///     A loopback CDN which answers a request for one of its files, by the file's relative path in any variant, with the file's content, and every other request with "Not Found".
/// </summary>
public sealed class TestCDN : IAsyncDisposable
{
    private HttpListener Listener { get; } = new ();

    private Task ListenTask { get; }

    private IReadOnlyDictionary<string, byte[]> Files { get; }

    public string BaseURL { get; }

    /// <summary>
    ///     Called with the relative path of every requested file, in the order in which the requests arrive, before the request is answered.
    /// </summary>
    public Action<string>? RequestReceived { get; init; }

    public TestCDN(IReadOnlyDictionary<string, byte[]> files)
    {
        Files   = files;
        BaseURL = $"http://127.0.0.1:{TestHTTPServer.GetAvailablePort()}/";

        Listener.Prefixes.Add(BaseURL);
        Listener.Start();

        ListenTask = Task.Run(Listen);
    }

    private async Task Listen()
    {
        while (Listener.IsListening)
        {
            HttpListenerContext context;

            try
            {
                context = await Listener.GetContextAsync();
            }

            catch (Exception)
            {
                // The Listener Was Stopped While Waiting For A Request
                return;
            }

            // The First Segment Of The Address Is The Variant
            string path = Uri.UnescapeDataString(context.Request.Url?.AbsolutePath ?? string.Empty).Split('/', 3)[^1];

            // Each Request Is Answered Independently, So That A File Which Is Still Being Sent Does Not Hold Up The Requests Which Follow It
            _ = Respond(context.Response, path);
        }
    }

    private async Task Respond(HttpListenerResponse response, string path)
    {
        try
        {
            RequestReceived?.Invoke(path);

            if (Files.TryGetValue(path, out byte[]? content) is false)
            {
                response.StatusCode = (int) HttpStatusCode.NotFound;
                response.Close();

                return;
            }

            response.ContentLength64 = content.Length;

            await response.OutputStream.WriteAsync(content);

            response.Close();
        }

        catch (Exception)
        {
            // The Client Abandoned The Request Before The Response Was Sent, Or The Test's Own Callback Failed, Which The Client Must Not Wait For
            response.Abort();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Listener.Stop();
        Listener.Close();

        await ListenTask;
    }
}
