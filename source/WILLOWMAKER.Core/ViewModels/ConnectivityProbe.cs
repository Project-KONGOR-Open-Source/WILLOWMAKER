namespace WILLOWMAKER.Core.ViewModels;

/// <summary>
///     Probes whether an address responds over HTTP, and exposes the outcome as observable state for the status message displayed beneath an address input.
///     Starting a new probe supersedes the one in progress, whose result is then discarded.
/// </summary>
/// <param name="subject">The name of what is being probed, as shown in the status messages (e.g. "CDN").</param>
/// <param name="log">Writes a line to the application log.</param>
/// <param name="followsRedirects">Whether a redirect is followed, or is an answer like any other which is not a success.</param>
public sealed partial class ConnectivityProbe(string subject, Action<string> log, bool followsRedirects) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Failed))]
    public partial bool InProgress { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Failed))]
    public partial bool Succeeded { get; set; } = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Failed))]
    public partial string StatusMessage { get; set; } = string.Empty;

    public bool Failed => InProgress is false && Succeeded is false && string.IsNullOrEmpty(StatusMessage) is false;

    private CancellationTokenSource? cancellationTokenSource;

    /// <summary>
    ///     Cancels the probe in progress, if any, and clears the previous result.
    /// </summary>
    public void Reset()
    {
        Cancel();

        Succeeded     = false;
        StatusMessage = string.Empty;
    }

    /// <summary>
    ///     Cancels the probe in progress, if any, and reports that the address is invalid, unless no address has been entered.
    /// </summary>
    public void ReportInvalidAddress(string? address)
    {
        Cancel();

        Succeeded     = false;
        StatusMessage = string.IsNullOrWhiteSpace(address) ? string.Empty : $"Invalid {subject} Address";
    }

    /// <summary>
    ///     Probes the specified URL with an HTTP HEAD request once the specified delay has elapsed.
    ///     The previous result is cleared straight away, so that it is never shown for the new address while the delay elapses.
    /// </summary>
    public void Start(string probeURL, TimeSpan delay)
    {
        Reset();

        cancellationTokenSource = new CancellationTokenSource();

        CancellationToken cancellationToken = cancellationTokenSource.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

                await Probe(probeURL, cancellationToken).ConfigureAwait(false);
            }

            catch (OperationCanceledException)
            {
            }
        }, cancellationToken);
    }

    private void Cancel()
    {
        cancellationTokenSource?.Cancel();
        cancellationTokenSource?.Dispose();
        cancellationTokenSource = null;

        InProgress = false;
    }

    private async Task Probe(string probeURL, CancellationToken cancellationToken)
    {
        SetState(inProgress: true, succeeded: false, statusMessage: $"Probing {subject} Connectivity ...", cancellationToken);

        bool succeeded = false;
        string result;
        string? failureDetail = null;
        string? advice = null;

        try
        {
            using HttpClient client = new (new HttpClientHandler { AllowAutoRedirect = followsRedirects });
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"WILLOWMAKER/{VersionChecker.CurrentVersionDisplay}");
            client.Timeout = TimeSpan.FromSeconds(5);

            using HttpRequestMessage request = new (HttpMethod.Head, probeURL);
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            succeeded = response.IsSuccessStatusCode;
            result    = $"HTTP {(int) response.StatusCode} ({response.StatusCode})";

            // The Rest Of A Redirect's Target Can Hold A Token, So Only Its Scheme, Its Host, And Its Port Are Shown And Logged
            if (request.RequestUri is Uri requestURL && ReadRedirectTarget(requestURL, response) is Uri targetURL)
            {
                if (RedirectAsksForHTTPS(requestURL, targetURL))
                    advice = failureDetail = $@"{subject} Asks For HTTPS: Put ""https://"" In Front Of The Address";

                else
                    result += $", Which Leads To {targetURL.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)}";
            }
        }

        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        catch (Exception exception)
        {
            result = DescribeFailure(exception);

            // The Outer Message Of A Refused Secure Connection Only Points At The Innermost One, Which Gives The Reason
            failureDetail = exception is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } ? exception.GetBaseException().Message : exception.Message;
        }

        // The Final State Is Applied Before Anything Is Logged, So That A Failure To Write To The Log Can Neither Leave The Probe In Progress Nor Change Its Result
        SetState(inProgress: false, succeeded: succeeded, statusMessage: succeeded ? $"{subject} Is Online: {result}" : advice ?? $"{subject} Is Unreachable: {result}", cancellationToken);

        log($@"INIT: Probing {subject} At ""{probeURL}""");
        log(succeeded ? $"INIT: {subject} Probe Succeeded: {result}" : $"WARN: {subject} Probe Failed: {result}" + (failureDetail is null ? string.Empty : $" :: {failureDetail}"));
    }

    private static Uri? ReadRedirectTarget(Uri requestURL, HttpResponseMessage response)
    {
        if ((int) response.StatusCode is < 300 or >= 400 || response.Headers.Location is not Uri location)
            return null;

        return Uri.TryCreate(requestURL, location, out Uri? targetURL) ? targetURL : null;
    }

    /// <summary>
    ///     Determines whether a redirect leads from plain HTTP to HTTPS at the same host and port, so that asking for HTTPS is all that is missing.
    ///     The default port of plain HTTP and the default port of HTTPS count as the same port, since an address without a port means either.
    /// </summary>
    internal static bool RedirectAsksForHTTPS(Uri requestURL, Uri targetURL)
        => requestURL.Scheme == Uri.UriSchemeHttp && targetURL.Scheme == Uri.UriSchemeHttps
            && HasSameHost(requestURL, targetURL)
            && (requestURL.IsDefaultPort ? targetURL.IsDefaultPort : requestURL.Port == targetURL.Port);

    private static bool HasSameHost(Uri requestURL, Uri targetURL)
    {
        try
        {
            return requestURL.IdnHost.Equals(targetURL.IdnHost, StringComparison.OrdinalIgnoreCase);
        }

        catch (UriFormatException)
        {
            // An International Name Which Cannot Be Converted Into The Form Which DNS Uses Is Not The Host Which Has Just Answered
            return false;
        }
    }

    // The Status Message Has Room For A Short Reason Only, So The Common Network Failures Are Described Briefly; The Full Exception Message Is Written To The Log Instead
    private static string DescribeFailure(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: not null } httpRequestException                => $"HTTP {(int) httpRequestException.StatusCode} ({httpRequestException.StatusCode})",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }    => "Host Not Found",
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError }        => "Connection Failed",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }  => "Secure Connection Failed",
        TaskCanceledException                                                              => "Timed Out",
        _                                                                                  => exception.Message
    };

    private void SetState(bool inProgress, bool succeeded, string statusMessage, CancellationToken cancellationToken)
    {
        void Apply()
        {
            // A Probe Which Was Superseded While Its Result Was Being Dispatched Must Not Overwrite The State Of The Probe Which Replaced It
            if (cancellationToken.IsCancellationRequested)
                return;

            InProgress    = inProgress;
            Succeeded     = succeeded;
            StatusMessage = statusMessage;
        }

        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
    }
}
