namespace WILLOWMAKER.Tests.Infrastructure;

/// <summary>
///     A minimal loopback HTTP server which answers every request with a fixed status code, and with a redirect's target when there is one, after an optional delay, and records the most recent request.
/// </summary>
public sealed class TestHTTPServer : IAsyncDisposable
{
    private HttpListener Listener { get; }

    private Task ListenTask { get; }

    public string BaseURL { get; }

    public string? LastRequestMethod { get; private set; }

    public string? LastRequestPath { get; private set; }

    /// <summary>
    ///     The target which the answers redirect to, or <see langword="null"/> for answers which name none.
    /// </summary>
    public string? RedirectTarget { get; set; }

    public TestHTTPServer(HttpStatusCode statusCode, TimeSpan responseDelay = default)
    {
        Listener = StartListener(out string baseURL);
        BaseURL  = baseURL;

        ListenTask = Task.Run(() => Listen(statusCode, responseDelay));
    }

    private async Task Listen(HttpStatusCode statusCode, TimeSpan responseDelay)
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

            LastRequestMethod = context.Request.HttpMethod;
            LastRequestPath   = context.Request.Url?.AbsolutePath;

            // Each Request Is Answered Independently, So That A Delayed Response Does Not Hold Up The Requests Which Follow It
            _ = Respond(context, statusCode, responseDelay);
        }
    }

    private async Task Respond(HttpListenerContext context, HttpStatusCode statusCode, TimeSpan responseDelay)
    {
        try
        {
            await Task.Delay(responseDelay);

            context.Response.StatusCode = (int) statusCode;

            if (RedirectTarget is not null)
                context.Response.RedirectLocation = RedirectTarget;

            context.Response.Close();
        }

        catch (Exception)
        {
            // The Client Abandoned The Request Before The Response Was Sent
        }
    }

    /// <summary>
    ///     Starts a listener on a loopback port which nothing else is listening on, and returns its address.
    ///     Another test can take the port between the search and the start, so a start which fails is tried again on another port.
    /// </summary>
    public static HttpListener StartListener(out string baseURL)
    {
        for (int attempt = 1; ; attempt++)
        {
            HttpListener listener = new ();

            baseURL = $"http://127.0.0.1:{GetAvailablePort()}/";

            listener.Prefixes.Add(baseURL);

            try
            {
                listener.Start();

                return listener;
            }

            catch (HttpListenerException) when (attempt < 10)
            {
                listener.Close();
            }
        }
    }

    /// <summary>
    ///     Returns a loopback port which nothing is listening on at the time of the call.
    /// </summary>
    public static int GetAvailablePort()
    {
        using TcpListener listener = new (IPAddress.Loopback, 0);

        listener.Start();

        return ((IPEndPoint) listener.LocalEndpoint).Port;
    }

    public async ValueTask DisposeAsync()
    {
        Listener.Stop();
        Listener.Close();

        await ListenTask;
    }
}
