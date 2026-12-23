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
    public async Task A_Redirect_To_HTTPS_Is_Logged_With_Its_Status_And_The_Advice()
    {
        await using TestHTTPServer server = new (HttpStatusCode.MovedPermanently, redirectTarget: "https://master.example.com/health");

        string outcome = await ReadLoggedOutcome($"{server.BaseURL}health");

        await Assert.That(outcome).IsEqualTo(@"WARN: Master Server Probe Failed: HTTP 301 (MovedPermanently) :: Master Server Asks For HTTPS: Put ""https://"" In Front Of The Address");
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
