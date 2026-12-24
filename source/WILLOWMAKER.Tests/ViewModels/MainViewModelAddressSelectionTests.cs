namespace WILLOWMAKER.Tests.ViewModels;

/// <summary>
///     Verifies the master server and CDN selection of <see cref="MainViewModel"/>: the options offered, address validation, launch gating, and CDN connectivity probing.
///     The work of each test is dispatched to the headless UI thread, and the observed state is returned so that it can be asserted on the test thread.
///     The tests run sequentially, since the probe tests depend on timing.
/// </summary>
[NotInParallel]
public sealed class MainViewModelAddressSelectionTests
{
    private static string ClientVariant => OperatingSystem.IsWindows() ? "wac" : "lac";

    [Test]
    public async Task The_Master_Server_Options_Offer_The_Official_The_Local_And_A_Custom_Master_Server_And_Select_The_Official_One()
    {
        (string[] options, string? selectedOption, bool customMasterServerAddressFieldIsShown) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            return (viewModel.AvailableMasterServerOptions.Select(option => option.DisplayText).ToArray(), viewModel.SelectedMasterServerAddressItem?.TargetURL, viewModel.CanShowCustomMasterServerAddressField);
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["api.kongor.net", "localhost:5555", "Custom Address ..."])).IsTrue();
            await Assert.That(selectedOption).IsEqualTo("https://api.kongor.net");
            await Assert.That(customMasterServerAddressFieldIsShown).IsFalse();
        }
    }

    [Test]
    public async Task An_Invalid_Custom_Master_Server_Address_Is_Reported_And_Disables_The_Game_Client_Launch()
    {
        (bool masterServerAddressIsValid, string statusMessage, bool canLaunchGameClient) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = "master .kongor.net";
            viewModel.CustomCDNAddress = "localhost:5555/cdn";

            return (viewModel.MasterServerAddressIsValid, viewModel.MasterServerProbe.StatusMessage, viewModel.CanLaunchGameClient);
        });

        using (Assert.Multiple())
        {
            await Assert.That(masterServerAddressIsValid).IsFalse();
            await Assert.That(statusMessage).IsEqualTo("Invalid Master Server Address");
            await Assert.That(canLaunchGameClient).IsFalse();
        }
    }

    [Test]
    public async Task Selecting_A_Built_In_Master_Server_Clears_An_Invalid_Custom_Master_Server_Address()
    {
        (bool masterServerAddressIsValid, string statusMessage, string? customMasterServerAddress, bool customMasterServerAddressFieldIsShown) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = "master .kongor.net";

            SelectMasterServer(viewModel, "api.kongor.net");

            return (viewModel.MasterServerAddressIsValid, viewModel.MasterServerProbe.StatusMessage, viewModel.CustomMasterServerAddress, viewModel.CanShowCustomMasterServerAddressField);
        });

        using (Assert.Multiple())
        {
            await Assert.That(masterServerAddressIsValid).IsTrue();
            await Assert.That(statusMessage).IsEqualTo(string.Empty);
            await Assert.That(customMasterServerAddress).IsNull();
            await Assert.That(customMasterServerAddressFieldIsShown).IsFalse();
        }
    }

    [Test]
    public async Task The_Official_Master_Server_Offers_The_Public_CDNs_And_Selects_The_Mesh_CDN()
    {
        (string[] options, string? selectedOption) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            return (viewModel.AvailableCDNOptions.Select(option => option.DisplayText).ToArray(), viewModel.SelectedCDNAddressItem?.TargetURL);
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["cdn.kongor.net", "api.kongor.net/cdn", "Custom Address ..."])).IsTrue();
            await Assert.That(selectedOption).IsEqualTo("cdn.kongor.net");
        }
    }

    [Test]
    public async Task The_Local_Master_Server_Offers_The_Local_CDN_First_And_Selects_It()
    {
        (string[] options, string? selectedOption) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectMasterServer(viewModel, "localhost:5555");

            return (viewModel.AvailableCDNOptions.Select(option => option.DisplayText).ToArray(), viewModel.SelectedCDNAddressItem?.TargetURL);
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["localhost:5555/cdn", "cdn.kongor.net", "api.kongor.net/cdn", "Custom Address ..."])).IsTrue();
            await Assert.That(selectedOption).IsEqualTo("localhost:5555/cdn");
        }
    }

    [Test]
    public async Task A_Custom_Master_Server_Offers_Only_A_Custom_CDN_With_Both_Custom_Fields_Empty()
    {
        (string[] options, bool customMasterServerAddressFieldIsShown, bool customCDNAddressFieldIsShown, string? customMasterServerAddress, string? customCDNAddress, string masterServerStatusMessage, bool cdnAddressIsValid) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectMasterServer(viewModel, "localhost:5555");
            viewModel.SelectedCDNAddressItem = viewModel.AvailableCDNOptions.Single(option => option.IsCustom);
            viewModel.CustomCDNAddress = "cdn.example.com";
            SelectCustomMasterServer(viewModel);

            return (viewModel.AvailableCDNOptions.Select(option => option.DisplayText).ToArray(), viewModel.CanShowCustomMasterServerAddressField, viewModel.CanShowCustomCDNAddressField, viewModel.CustomMasterServerAddress, viewModel.CustomCDNAddress, viewModel.MasterServerProbe.StatusMessage, viewModel.CDNAddressIsValid);
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["Custom Address ..."])).IsTrue();
            await Assert.That(customMasterServerAddressFieldIsShown).IsTrue();
            await Assert.That(customCDNAddressFieldIsShown).IsTrue();
            await Assert.That(customMasterServerAddress).IsEqualTo(string.Empty);
            await Assert.That(customCDNAddress).IsEqualTo(string.Empty);
            await Assert.That(masterServerStatusMessage).IsEqualTo(string.Empty);
            await Assert.That(cdnAddressIsValid).IsFalse();
        }
    }

    [Test]
    public async Task An_Invalid_Custom_CDN_Address_Disables_The_Game_Client_Launch_But_Not_The_Map_Editor_Launch()
    {
        (bool cdnAddressIsValid, bool canLaunchGameClient, bool canLaunchMapEditor, string statusMessage) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);
            viewModel.CustomMasterServerAddress = "localhost:5555";
            viewModel.CustomCDNAddress = "cdn .kongor.net";

            return (viewModel.CDNAddressIsValid, viewModel.CanLaunchGameClient, viewModel.CanLaunchMapEditor, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(cdnAddressIsValid).IsFalse();
            await Assert.That(canLaunchGameClient).IsFalse();
            await Assert.That(canLaunchMapEditor).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("Invalid CDN Address");
        }
    }

    [Test]
    public async Task A_Valid_Custom_CDN_Address_Enables_Both_Launch_Buttons_Without_Waiting_For_The_Probe()
    {
        (bool canLaunchGameClient, bool canLaunchMapEditor, bool probeSucceeded) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);
            viewModel.CustomMasterServerAddress = "localhost:5555";
            viewModel.CustomCDNAddress = "localhost:5555/cdn";

            return (viewModel.CanLaunchGameClient, viewModel.CanLaunchMapEditor, viewModel.CDNProbe.Succeeded);
        });

        using (Assert.Multiple())
        {
            await Assert.That(canLaunchGameClient).IsTrue();
            await Assert.That(canLaunchMapEditor).IsTrue();
            await Assert.That(probeSucceeded).IsFalse();
        }
    }

    [Test]
    public async Task The_Map_Editor_Can_Be_Launched_Without_A_Valid_Master_Server()
    {
        (bool canLaunchGameClient, bool canLaunchMapEditor) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);
            viewModel.CustomCDNAddress = "localhost:5555/cdn";

            return (viewModel.CanLaunchGameClient, viewModel.CanLaunchMapEditor);
        });

        using (Assert.Multiple())
        {
            await Assert.That(canLaunchGameClient).IsFalse();
            await Assert.That(canLaunchMapEditor).IsTrue();
        }
    }

    [Test]
    public async Task Resolving_The_Active_CDN_URL_Normalises_The_Selected_CDN_Address()
    {
        (string officialCDNURL, string localCDNURL, string emptyCustomCDNURL, string customCDNURL) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            string officialCDNURL = viewModel.ResolveActiveCDNURL();

            SelectMasterServer(viewModel, "localhost:5555");

            string localCDNURL = viewModel.ResolveActiveCDNURL();

            SelectCustomMasterServer(viewModel);

            string emptyCustomCDNURL = viewModel.ResolveActiveCDNURL();

            viewModel.CustomCDNAddress = "cdn.example.com/files";

            string customCDNURL = viewModel.ResolveActiveCDNURL();

            return (officialCDNURL, localCDNURL, emptyCustomCDNURL, customCDNURL);
        });

        using (Assert.Multiple())
        {
            await Assert.That(officialCDNURL).IsEqualTo("https://cdn.kongor.net/");
            await Assert.That(localCDNURL).IsEqualTo("http://localhost:5555/cdn/");
            await Assert.That(emptyCustomCDNURL).IsEqualTo(string.Empty);
            await Assert.That(customCDNURL).IsEqualTo("https://cdn.example.com/files/");
        }
    }

    [Test]
    public async Task The_Official_Master_Server_Starts_The_Game_Client_With_HTTPS_And_The_Local_One_Without_It()
    {
        (string[] officialArguments, string[] localArguments) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            string[] officialArguments = viewModel.BuildServiceArguments();

            SelectMasterServer(viewModel, "localhost:5555");

            return (officialArguments, viewModel.BuildServiceArguments());
        });

        using (Assert.Multiple())
        {
            await Assert.That(string.Join('|', officialArguments)).IsEqualTo("-masterserver api.kongor.net|-webserver api.kongor.net|-messageserver api.kongor.net|-ascensionserver api.kongor.net|-https|-userportal portal.kongor.net");
            await Assert.That(string.Join('|', localArguments)).IsEqualTo("-masterserver 127.0.0.1:5555|-webserver 127.0.0.1:5555|-messageserver 127.0.0.1:5555|-ascensionserver 127.0.0.1:5555|-userportal localhost:5557");
        }
    }

    [Test]
    [Arguments("master.example.com:5555", "-masterserver master.example.com:5555|-webserver master.example.com:5555|-messageserver master.example.com:5555|-ascensionserver master.example.com:5555")]
    [Arguments("http://master.example.com:5555/", "-masterserver master.example.com:5555|-webserver master.example.com:5555|-messageserver master.example.com:5555|-ascensionserver master.example.com:5555")]
    [Arguments("HTTPS://master.example.com/", "-masterserver master.example.com|-webserver master.example.com|-messageserver master.example.com|-ascensionserver master.example.com|-https")]
    [Arguments("https://localhost:5558", "-masterserver 127.0.0.1:5558|-webserver 127.0.0.1:5558|-messageserver 127.0.0.1:5558|-ascensionserver 127.0.0.1:5558|-https")]
    public async Task A_Custom_Master_Server_Starts_The_Game_Client_Without_Its_Scheme_And_With_HTTPS_Only_When_That_Is_The_Scheme(string customMasterServerAddress, string expectedArguments)
    {
        (bool masterServerAddressIsValid, string[] arguments) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = customMasterServerAddress;

            return (viewModel.MasterServerAddressIsValid, viewModel.BuildServiceArguments());
        });

        using (Assert.Multiple())
        {
            await Assert.That(masterServerAddressIsValid).IsTrue();
            await Assert.That(string.Join('|', arguments)).IsEqualTo(expectedArguments);
        }
    }

    [Test]
    [Arguments("localhost", "127.0.0.1")]
    [Arguments("LocalHost:5555", "127.0.0.1:5555")]
    [Arguments("localhost.example.com:5555", "localhost.example.com:5555")]
    [Arguments("mylocalhost.example.com:5555", "mylocalhost.example.com:5555")]
    [Arguments("[::1]:5555", "[::1]:5555")]
    public async Task The_Game_Client_Gets_The_Loopback_Address_Only_When_Localhost_Is_The_Whole_Host(string customMasterServerAddress, string expectedAddress)
    {
        string[] arguments = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = customMasterServerAddress;

            return viewModel.BuildServiceArguments();
        });

        await Assert.That(string.Join('|', arguments)).IsEqualTo(string.Join('|', ServiceArguments.For(expectedAddress, false)));
    }

    [Test]
    public async Task A_Custom_Master_Server_Address_With_A_Second_Scheme_Is_Invalid_And_Stays_Invalid_When_It_Is_Probed_Immediately()
    {
        (bool masterServerAddressIsValid, string statusMessage) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = "https://https://master.example.com";
            viewModel.TriggerImmediateMasterServerProbeCommand.Execute(null);

            return (viewModel.MasterServerAddressIsValid, viewModel.MasterServerProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(masterServerAddressIsValid).IsFalse();
            await Assert.That(statusMessage).IsEqualTo("Invalid Master Server Address");
        }
    }

    [Test]
    public async Task The_Launch_Log_Shows_The_Service_Arguments_Which_The_Game_Client_Gets()
    {
        (string logged, string[] arguments)[] launches = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            (string, string[]) official = (ReadLastLoggedServiceArguments(), viewModel.BuildServiceArguments());

            SelectMasterServer(viewModel, "localhost:5555");

            (string, string[]) local = (ReadLastLoggedServiceArguments(), viewModel.BuildServiceArguments());

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = "https://localhost/";
            viewModel.CustomUserPortalAddress = "https://portal.example.com/";
            viewModel.LogCustomMasterServerAddressCommand.Execute(null);

            (string, string[]) custom = (ReadLastLoggedServiceArguments(), viewModel.BuildServiceArguments());

            return new [] { official, local, custom };
        });

        using (Assert.Multiple())
        {
            foreach ((string logged, string[] arguments) in launches)
                await Assert.That(logged).IsEqualTo(string.Join(' ', arguments));
        }
    }

    [Test]
    public async Task The_Launch_Log_Shows_No_Service_Arguments_For_An_Address_Which_Is_Refused()
    {
        (string loggedBefore, string loggedAfter) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            string loggedBefore = ReadLastLoggedServiceArguments();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = "https://master.example.com/path";
            viewModel.LogCustomMasterServerAddressCommand.Execute(null);

            return (loggedBefore, ReadLastLoggedServiceArguments());
        });

        await Assert.That(loggedAfter).IsEqualTo(loggedBefore);
    }

    [Test]
    public async Task The_Master_Server_Is_Probed_Over_HTTPS_Only_When_The_Game_Client_Reaches_It_Over_HTTPS()
    {
        Dictionary<string, string?> targetURLs = await HeadlessSession.Dispatch(() => CreateIdleViewModel().AvailableMasterServerOptions.ToDictionary(option => option.DisplayText, option => option.TargetURL));

        using (Assert.Multiple())
        {
            await Assert.That(MainViewModel.BuildMasterServerProbeURL(targetURLs["api.kongor.net"] ?? string.Empty)).IsEqualTo("https://api.kongor.net/health");
            await Assert.That(MainViewModel.BuildMasterServerProbeURL(targetURLs["localhost:5555"] ?? string.Empty)).IsEqualTo("http://localhost:5555/health");
            await Assert.That(MainViewModel.BuildMasterServerProbeURL("master.example.com")).IsEqualTo("http://master.example.com/health");
            await Assert.That(MainViewModel.BuildMasterServerProbeURL("HTTPS://master.example.com:5558/")).IsEqualTo("https://master.example.com:5558/health");
        }
    }

    [Test]
    public async Task Probing_A_Reachable_Master_Server_Reports_It_As_Online()
    {
        await using TestHTTPServer server = new (HttpStatusCode.OK);

        (bool probeSucceeded, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            // The Address Is Entered Without A Scheme, The Way It Is Passed To The Game Client
            viewModel.CustomMasterServerAddress = new Uri(server.BaseURL).Authority;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return (viewModel.MasterServerProbe.Succeeded, viewModel.MasterServerProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("Master Server Is Online: HTTP 200 (OK)");
            await Assert.That(server.LastRequestMethod).IsEqualTo("HEAD");
            await Assert.That(server.LastRequestPath).IsEqualTo("/health");
        }
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Responds_With_An_Error_Reports_It_As_Unreachable()
    {
        await using TestHTTPServer server = new (HttpStatusCode.ServiceUnavailable);

        (bool probeSucceeded, bool probeFailed, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = server.BaseURL;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return (viewModel.MasterServerProbe.Succeeded, viewModel.MasterServerProbe.Failed, viewModel.MasterServerProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsFalse();
            await Assert.That(probeFailed).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("Master Server Is Unreachable: HTTP 503 (ServiceUnavailable)");
        }
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Redirects_To_HTTPS_Tells_The_Player_To_Ask_For_HTTPS_Without_Following_The_Redirect_Or_Changing_The_Address()
    {
        await using TestHTTPServer server = new (HttpStatusCode.PermanentRedirect);

        server.RedirectTarget = $"{server.BaseURL.Replace("http://", "https://")}health";

        (bool probeSucceeded, bool probeFailed, string statusMessage, string? customMasterServerAddress, string[] arguments) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = server.BaseURL;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return (viewModel.MasterServerProbe.Succeeded, viewModel.MasterServerProbe.Failed, viewModel.MasterServerProbe.StatusMessage, viewModel.CustomMasterServerAddress, viewModel.BuildServiceArguments());
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsFalse();
            await Assert.That(probeFailed).IsTrue();
            await Assert.That(statusMessage).IsEqualTo(@"Master Server Asks For HTTPS: Put ""https://"" In Front Of The Address");
            await Assert.That(customMasterServerAddress).IsEqualTo(server.BaseURL);
            await Assert.That(arguments.Contains("-https")).IsFalse();
        }
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Redirects_To_HTTPS_Elsewhere_Shows_Where_It_Leads_Without_The_Advice_Or_Following_The_Redirect()
    {
        using TcpListener redirectTarget = new (IPAddress.Loopback, 0);

        redirectTarget.Start();

        await using TestHTTPServer server = new (HttpStatusCode.Found) { RedirectTarget = $"https://{redirectTarget.LocalEndpoint}/login?token=secret" };

        string statusMessage = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = server.BaseURL;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return viewModel.MasterServerProbe.StatusMessage;
        });

        using (Assert.Multiple())
        {
            await Assert.That(statusMessage).IsEqualTo($"Master Server Is Unreachable: HTTP 302 (Found), Which Leads To https://{redirectTarget.LocalEndpoint}");
            await Assert.That(redirectTarget.Pending()).IsFalse();
        }
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Redirects_Over_Plain_HTTP_Shows_Where_It_Leads_Without_Following_The_Redirect()
    {
        await using TestHTTPServer redirectTarget = new (HttpStatusCode.OK);
        await using TestHTTPServer server = new (HttpStatusCode.Found) { RedirectTarget = redirectTarget.BaseURL };

        (bool probeSucceeded, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = server.BaseURL;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return (viewModel.MasterServerProbe.Succeeded, viewModel.MasterServerProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsFalse();
            await Assert.That(statusMessage).IsEqualTo($"Master Server Is Unreachable: HTTP 302 (Found), Which Leads To {redirectTarget.BaseURL.TrimEnd('/')}");
            await Assert.That(redirectTarget.LastRequestMethod).IsNull();
        }
    }

    [Test]
    public async Task Probing_A_CDN_Which_Redirects_Follows_The_Redirect_As_The_Downloads_Do()
    {
        await using TestHTTPServer redirectTarget = new (HttpStatusCode.OK);
        await using TestHTTPServer server = new (HttpStatusCode.Found) { RedirectTarget = redirectTarget.BaseURL };

        bool probeSucceeded = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN(server.BaseURL);

            await WaitForProbeResult(viewModel.CDNProbe);

            return viewModel.CDNProbe.Succeeded;
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsTrue();
            await Assert.That(redirectTarget.LastRequestMethod).IsEqualTo("HEAD");
        }
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Refuses_The_Connection_Reports_A_Short_Reason()
    {
        string statusMessage = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = $"127.0.0.1:{TestHTTPServer.GetAvailablePort()}";

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return viewModel.MasterServerProbe.StatusMessage;
        });

        await Assert.That(statusMessage).IsEqualTo("Master Server Is Unreachable: Connection Failed");
    }

    [Test]
    public async Task Probing_A_Master_Server_Which_Does_Not_Respond_In_Time_Reports_A_Short_Reason()
    {
        await using TestHTTPServer server = new (HttpStatusCode.OK, responseDelay: TimeSpan.FromSeconds(10));

        string statusMessage = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            viewModel.CustomMasterServerAddress = server.BaseURL;

            await WaitForProbeResult(viewModel.MasterServerProbe);

            return viewModel.MasterServerProbe.StatusMessage;
        });

        await Assert.That(statusMessage).IsEqualTo("Master Server Is Unreachable: Timed Out");
    }

    [Test]
    public async Task Probing_A_Reachable_CDN_Reports_It_As_Online()
    {
        await using TestHTTPServer server = new (HttpStatusCode.OK);

        (bool probeSucceeded, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN(server.BaseURL);

            await WaitForProbeResult(viewModel.CDNProbe);

            return (viewModel.CDNProbe.Succeeded, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("CDN Is Online: HTTP 200 (OK)");
            await Assert.That(server.LastRequestMethod).IsEqualTo("HEAD");
            await Assert.That(server.LastRequestPath).IsEqualTo($"/{ClientVariant}/manifest.json");
        }
    }

    [Test]
    public async Task Probing_A_CDN_Which_Responds_With_An_Error_Reports_It_As_Unreachable()
    {
        await using TestHTTPServer server = new (HttpStatusCode.NotFound);

        (bool probeSucceeded, bool probeFailed, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN(server.BaseURL);

            await WaitForProbeResult(viewModel.CDNProbe);

            return (viewModel.CDNProbe.Succeeded, viewModel.CDNProbe.Failed, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsFalse();
            await Assert.That(probeFailed).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("CDN Is Unreachable: HTTP 404 (NotFound)");
        }
    }

    [Test]
    public async Task Changing_The_CDN_Address_Clears_The_Previous_Probe_Result_Immediately()
    {
        await using TestHTTPServer server = new (HttpStatusCode.OK);

        (bool probeSucceededBeforeChange, bool probeSucceededAfterChange, string statusMessageAfterChange) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN(server.BaseURL);

            await WaitForProbeResult(viewModel.CDNProbe);

            bool probeSucceededBeforeChange = viewModel.CDNProbe.Succeeded;

            viewModel.CustomCDNAddress = "http://127.0.0.1:1/";

            return (probeSucceededBeforeChange, viewModel.CDNProbe.Succeeded, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceededBeforeChange).IsTrue();
            await Assert.That(probeSucceededAfterChange).IsFalse();
            await Assert.That(statusMessageAfterChange).IsEqualTo(string.Empty);
        }
    }

    [Test]
    public async Task A_Superseded_Probe_Does_Not_Overwrite_The_Result_Of_The_Probe_Which_Replaced_It()
    {
        await using TestHTTPServer slowServer = new (HttpStatusCode.OK, responseDelay: TimeSpan.FromSeconds(2));
        await using TestHTTPServer fastServer = new (HttpStatusCode.NotFound);

        (bool probeSucceeded, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN(slowServer.BaseURL);

            await WaitUntil(() => viewModel.CDNProbe.InProgress);

            viewModel.CustomCDNAddress = fastServer.BaseURL;

            await WaitForProbeResult(viewModel.CDNProbe);

            // Outlast The Slow Server's Response, Which Would Report The CDN As Online If The Superseded Probe Were Still Applied
            await Task.Delay(TimeSpan.FromSeconds(3));

            return (viewModel.CDNProbe.Succeeded, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeSucceeded).IsFalse();
            await Assert.That(statusMessage).IsEqualTo("CDN Is Unreachable: HTTP 404 (NotFound)");
        }
    }

    [Test]
    public async Task A_Failure_To_Write_The_Log_Does_Not_Affect_The_Probe_Result()
    {
        await using TestHTTPServer server = new (HttpStatusCode.OK);

        (bool probeInProgress, bool probeSucceeded, string statusMessage) = await HeadlessSession.Dispatch(async () =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            // Holding The Log File Open Exclusively Makes Every Write To It Fail While The Probe Runs
            using (FileStream logFile = new (Path.Combine(Environment.CurrentDirectory, DeploymentManifest.LogFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                viewModel.CustomCDNAddress = server.BaseURL;

                await WaitForProbeResult(viewModel.CDNProbe);
            }

            return (viewModel.CDNProbe.InProgress, viewModel.CDNProbe.Succeeded, viewModel.CDNProbe.StatusMessage);
        });

        using (Assert.Multiple())
        {
            await Assert.That(probeInProgress).IsFalse();
            await Assert.That(probeSucceeded).IsTrue();
            await Assert.That(statusMessage).IsEqualTo("CDN Is Online: HTTP 200 (OK)");
        }
    }

    [Test]
    public async Task The_User_Portal_Options_Offer_The_Official_And_A_Custom_Portal_For_The_Official_Master_Server_And_Select_The_Official_One()
    {
        (string[] options, string? selectedOption, string? userPortal) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            return (viewModel.AvailableUserPortalOptions.Select(option => option.DisplayText).ToArray(), viewModel.SelectedUserPortalAddressItem?.TargetURL, viewModel.ResolveActiveUserPortalAddress());
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["portal.kongor.net", "Custom Address ..."])).IsTrue();
            await Assert.That(selectedOption).IsEqualTo("portal.kongor.net");
            await Assert.That(userPortal).IsEqualTo("portal.kongor.net");
        }
    }

    [Test]
    public async Task The_User_Portal_Options_Offer_The_Local_Portal_First_For_The_Local_Master_Server()
    {
        (string[] options, string? selectedOption, string? userPortal) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectMasterServer(viewModel, "localhost:5555");

            return (viewModel.AvailableUserPortalOptions.Select(option => option.DisplayText).ToArray(), viewModel.SelectedUserPortalAddressItem?.TargetURL, viewModel.ResolveActiveUserPortalAddress());
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["localhost:5557", "portal.kongor.net", "Custom Address ..."])).IsTrue();
            await Assert.That(selectedOption).IsEqualTo("localhost:5557");
            await Assert.That(userPortal).IsEqualTo("localhost:5557");
        }
    }

    [Test]
    public async Task The_User_Portal_Options_Offer_Only_A_Custom_Portal_For_A_Custom_Master_Server()
    {
        (string[] options, bool customUserPortalAddressFieldIsShown) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);

            return (viewModel.AvailableUserPortalOptions.Select(option => option.DisplayText).ToArray(), viewModel.CanShowCustomUserPortalAddressField);
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["Custom Address ..."])).IsTrue();
            await Assert.That(customUserPortalAddressFieldIsShown).IsTrue();
        }
    }

    [Test]
    public async Task Changing_The_Master_Server_Refills_The_User_Portal_Options_And_Clears_A_Custom_Portal()
    {
        (string[] options, string? customUserPortalAddress, bool customUserPortalAddressFieldIsShown, string? userPortal) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);
            viewModel.CustomUserPortalAddress = "portal.example.com";

            SelectMasterServer(viewModel, "api.kongor.net");

            return (viewModel.AvailableUserPortalOptions.Select(option => option.DisplayText).ToArray(), viewModel.CustomUserPortalAddress, viewModel.CanShowCustomUserPortalAddressField, viewModel.ResolveActiveUserPortalAddress());
        });

        using (Assert.Multiple())
        {
            await Assert.That(options.SequenceEqual(["portal.kongor.net", "Custom Address ..."])).IsTrue();
            await Assert.That(customUserPortalAddress).IsNull();
            await Assert.That(customUserPortalAddressFieldIsShown).IsFalse();
            await Assert.That(userPortal).IsEqualTo("portal.kongor.net");
        }
    }

    [Test]
    public async Task A_Blank_Or_Invalid_Custom_User_Portal_Leaves_The_Game_Client_Launch_Enabled_And_Passes_No_User_Portal()
    {
        (bool canLaunchWithBlankPortal, string? blankPortal, bool canLaunchWithInvalidPortal, string? invalidPortal, string statusMessage, string? validPortal) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateViewModelWithCustomCDN("localhost:5555/cdn");

            viewModel.CustomMasterServerAddress = "master.example.com";
            viewModel.CustomUserPortalAddress = string.Empty;

            (bool, string?) blank = (viewModel.CanLaunchGameClient, viewModel.ResolveActiveUserPortalAddress());

            viewModel.CustomUserPortalAddress = "portal .example.com";

            (bool, string?, string) invalid = (viewModel.CanLaunchGameClient, viewModel.ResolveActiveUserPortalAddress(), viewModel.UserPortalProbe.StatusMessage);

            viewModel.CustomUserPortalAddress = "portal.example.com";

            return (blank.Item1, blank.Item2, invalid.Item1, invalid.Item2, invalid.Item3, viewModel.ResolveActiveUserPortalAddress());
        });

        using (Assert.Multiple())
        {
            await Assert.That(canLaunchWithBlankPortal).IsTrue();
            await Assert.That(blankPortal).IsNull();
            await Assert.That(canLaunchWithInvalidPortal).IsTrue();
            await Assert.That(invalidPortal).IsNull();
            await Assert.That(statusMessage).IsEqualTo("Invalid User Portal Address");
            await Assert.That(validPortal).IsEqualTo("portal.example.com");
        }
    }

    [Test]
    public async Task A_Custom_User_Portal_Given_With_The_HTTPS_Scheme_Is_Passed_Without_It_And_One_Given_With_Another_Scheme_Is_Invalid()
    {
        (bool httpsPortalIsValid, string? httpsPortal, bool httpPortalIsValid, string? httpPortal) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = CreateIdleViewModel();

            SelectCustomMasterServer(viewModel);
            viewModel.CustomUserPortalAddress = "https://portal.example.com/";

            (bool, string?) https = (viewModel.UserPortalAddressIsValid, viewModel.ResolveActiveUserPortalAddress());

            viewModel.CustomUserPortalAddress = "http://portal.example.com";

            return (https.Item1, https.Item2, viewModel.UserPortalAddressIsValid, viewModel.ResolveActiveUserPortalAddress());
        });

        using (Assert.Multiple())
        {
            await Assert.That(httpsPortalIsValid).IsTrue();
            await Assert.That(httpsPortal).IsEqualTo("portal.example.com");
            await Assert.That(httpPortalIsValid).IsFalse();
            await Assert.That(httpPortal).IsNull();
        }
    }

    [Test]
    public async Task The_User_Portal_Input_Is_Enabled_And_Disabled_With_The_Master_Server_Input_And_Reports_Each_Change()
    {
        (bool enabledDuringUpdateCheck, bool enabledAfterUpdateCheck, bool enabledDuringSynchronisation, int changesReported) = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = new ();

            int changes = 0;

            viewModel.PropertyChanged += (sender, arguments) =>
            {
                if (arguments.PropertyName == nameof(MainViewModel.UserPortalInputIsEnabled))
                    changes++;
            };

            bool duringUpdateCheck = viewModel.UserPortalInputIsEnabled;

            viewModel.UpdateStatus = UpdateStatus.ApplicationUpToDate;

            bool afterUpdateCheck = viewModel.UserPortalInputIsEnabled;

            viewModel.SynchronisationIsActive = true;

            return (duringUpdateCheck, afterUpdateCheck, viewModel.UserPortalInputIsEnabled, changes);
        });

        using (Assert.Multiple())
        {
            await Assert.That(enabledDuringUpdateCheck).IsFalse();
            await Assert.That(enabledAfterUpdateCheck).IsTrue();
            await Assert.That(enabledDuringSynchronisation).IsFalse();
            await Assert.That(changesReported).IsEqualTo(2);
        }
    }

    private static MainViewModel CreateIdleViewModel()
        => new () { UpdateStatus = UpdateStatus.ApplicationUpToDate };

    private static MainViewModel CreateViewModelWithCustomCDN(string customCDNAddress)
    {
        MainViewModel viewModel = CreateIdleViewModel();

        SelectCustomMasterServer(viewModel);
        viewModel.CustomCDNAddress = customCDNAddress;

        return viewModel;
    }

    private static void SelectMasterServer(MainViewModel viewModel, string displayText)
        => viewModel.SelectedMasterServerAddressItem = viewModel.AvailableMasterServerOptions.Single(option => option.DisplayText == displayText);

    private static void SelectCustomMasterServer(MainViewModel viewModel)
        => viewModel.SelectedMasterServerAddressItem = viewModel.AvailableMasterServerOptions.Single(option => option.IsCustom);

    // The Probes Of Other View Models May Still Be Writing To The Log File, So It Is Opened Without Locking Them Out
    private static string ReadLastLoggedServiceArguments()
    {
        using FileStream logFile = new (Path.Combine(Environment.CurrentDirectory, DeploymentManifest.LogFileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new (logFile);

        string category = $"[{LogCategory.Parameters}] ";
        string line = reader.ReadToEnd().Split(Environment.NewLine).Last(entry => entry.Contains($"{category}-masterserver"));

        return line[(line.IndexOf(category, StringComparison.Ordinal) + category.Length)..];
    }

    private static Task WaitForProbeResult(ConnectivityProbe probe)
        => WaitUntil(() => probe.InProgress is false && string.IsNullOrEmpty(probe.StatusMessage) is false);

    private static async Task WaitUntil(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);

        while (condition() is false)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The Expected View Model State Was Not Reached");

            // Awaiting On The UI Thread Lets The Dispatcher Process The Probe Results Posted By Background Tasks
            await Task.Delay(25);
        }
    }
}
