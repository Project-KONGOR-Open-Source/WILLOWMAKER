namespace WILLOWMAKER.Tests.ViewModels;

/// <summary>
///     Verifies what <see cref="ConnectivityProbe"/> writes to the log when an address does not answer with a success, against listeners on this computer.
/// </summary>
public sealed class ConnectivityProbeTests
{
    [Test]
    public async Task A_Refused_Certificate_Is_Logged_With_Its_Reason()
    {
        using TcpListener listener = new (IPAddress.Loopback, 0);
        using X509Certificate2 certificate = CreateSelfSignedCertificate();

        listener.Start();

        async Task Serve()
        {
            using TcpClient connection = await listener.AcceptTcpClientAsync();

            await using SslStream stream = new (connection.GetStream());

            // The Probe Gives The Connection Up, Which May Reach This End As An Error
            try { await stream.AuthenticateAsServerAsync(certificate); }
            catch (Exception exception) when (exception is IOException or AuthenticationException) { }
        }

        Task server = Serve();

        string outcome = await ReadLoggedOutcome($"https://{listener.LocalEndpoint}/health");

        await server.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(outcome).IsEqualTo("WARN: Master Server Probe Failed: Secure Connection Failed :: The remote certificate is invalid because of errors in the certificate chain: UntrustedRoot");
    }

    [Test]
    [Arguments("http://host/health", "https://host/health", true)]
    [Arguments("http://host/health", "https://HOST:443/", true)]
    [Arguments("http://host:5555/health", "https://host:5555/login", true)]
    [Arguments("http://b\u00FCcher.example/health", "https://xn--bcher-kva.example/health", true)]
    [Arguments("http://host/health", "https://login.example.net/", false)]
    [Arguments("http://example.com/health", "https://www.example.com/health", false)]
    [Arguments("http://host:5555/health", "https://host/health", false)]
    [Arguments("http://host/health", "https://host:8443/health", false)]
    [Arguments("http://host/health", "https://host:80/health", false)]
    [Arguments("http://host/health", "http://host/login", false)]
    [Arguments("https://host/health", "https://host/login", false)]
    public async Task A_Redirect_Asks_For_HTTPS_Only_When_It_Leads_From_Plain_HTTP_To_HTTPS_At_The_Same_Host_And_Port(string requestURL, string targetURL, bool asksForHTTPS)
        => await Assert.That(ConnectivityProbe.RedirectAsksForHTTPS(new Uri(requestURL), new Uri(targetURL))).IsEqualTo(asksForHTTPS);

    [Test]
    public async Task A_Redirect_To_The_Same_Server_Over_HTTPS_Is_Logged_With_Its_Status_And_The_Advice()
    {
        await using TestHTTPServer server = new (HttpStatusCode.MovedPermanently);

        server.RedirectTarget = $"{server.BaseURL.Replace("http://", "https://")}health?token=secret";

        string outcome = await ReadLoggedOutcome($"{server.BaseURL}health");

        await Assert.That(outcome).IsEqualTo(@"WARN: Master Server Probe Failed: HTTP 301 (MovedPermanently) :: Master Server Asks For HTTPS: Put ""https://"" In Front Of The Address");
    }

    [Test]
    [Arguments("https://user:secret@login.example.net/secret?token=secret#secret", "https://login.example.net")]
    [Arguments("https://127.0.0.1:8443/health", "https://127.0.0.1:8443")]
    [Arguments("//login.example.net/secret?token=secret", "http://login.example.net")]
    public async Task Another_Redirect_Is_Logged_With_Its_Status_And_No_More_Of_Its_Target_Than_The_Scheme_The_Host_And_The_Port(string redirectTarget, string shownTarget)
    {
        await using TestHTTPServer server = new (HttpStatusCode.Found) { RedirectTarget = redirectTarget };

        string outcome = await ReadLoggedOutcome($"{server.BaseURL}health");

        await Assert.That(outcome).IsEqualTo($"WARN: Master Server Probe Failed: HTTP 302 (Found), Which Leads To {shownTarget}");
    }

    // .NET Cannot Convert This International Name, Whose Label Ends With A Hyphen, Into The Form Which DNS Uses
    [Test]
    public async Task A_Redirect_To_A_Host_Which_Cannot_Be_Read_Is_Logged_With_Its_Status_Like_Any_Other()
    {
        using TcpListener listener = new (IPAddress.Loopback, 0);

        listener.Start();

        async Task Serve()
        {
            using TcpClient connection = await listener.AcceptTcpClientAsync();

            NetworkStream stream = connection.GetStream();

            // Closing The Connection With The Request Unread Would Reset It Before The Answer Arrives
            await stream.ReadAtLeastAsync(new byte[4096], 1);
            await stream.WriteAsync("HTTP/1.1 302 Found\r\nLocation: https://\u00FC-.example/secret?token=secret\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
        }

        Task server = Serve();

        string outcome = await ReadLoggedOutcome($"http://{listener.LocalEndpoint}/health");

        await server.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.That(outcome).IsEqualTo("WARN: Master Server Probe Failed: HTTP 302 (Found), Which Leads To https://\u00FC-.example");
    }

    [Test]
    public async Task A_Redirect_To_A_Path_Alone_Is_Logged_As_Leading_To_The_Server_Itself()
    {
        await using TestHTTPServer server = new (HttpStatusCode.Found) { RedirectTarget = "/secret?token=secret" };

        string outcome = await ReadLoggedOutcome($"{server.BaseURL}health");

        await Assert.That(outcome).IsEqualTo($"WARN: Master Server Probe Failed: HTTP 302 (Found), Which Leads To {server.BaseURL.TrimEnd('/')}");
    }

    [Test]
    public async Task A_Redirect_Without_A_Target_Is_Logged_With_Its_Status()
    {
        await using TestHTTPServer server = new (HttpStatusCode.Found);

        string outcome = await ReadLoggedOutcome($"{server.BaseURL}health");

        await Assert.That(outcome).IsEqualTo("WARN: Master Server Probe Failed: HTTP 302 (Found)");
    }

    private static async Task<string> ReadLoggedOutcome(string probeURL)
    {
        TaskCompletionSource<string> outcome = new (TaskCreationOptions.RunContinuationsAsynchronously);

        await HeadlessSession.Dispatch(() =>
        {
            ConnectivityProbe probe = new ("Master Server", message =>
            {
                if (message.StartsWith("WARN", StringComparison.Ordinal))
                    outcome.SetResult(message);
            }, followsRedirects: false);

            probe.Start(probeURL, TimeSpan.Zero);

            return probe;
        });

        return await outcome.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        CertificateRequest request = new ("CN=127.0.0.1", key, HashAlgorithmName.SHA256);
        SubjectAlternativeNameBuilder names = new ();

        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());

        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        // Windows Takes No Server Certificate Whose Key Is Held Only In Memory, So The Certificate Is Exported And Loaded Again
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), password: null);
    }
}
