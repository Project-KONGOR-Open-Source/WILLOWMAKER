using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Text.Json;

using TUnit.Core.Enums;

namespace WILLOWMAKER.Tests.Services.Synchronisation;

/// <summary>
///     Verifies the synchronisation engine's local reconciliation behaviour: up-front partial cleanup, mirror deletion, target exclusions, up-to-date detection, the execute permission, and the manifest's shape.
///     The scenarios are constructed so that no downloads succeed, or that the files come from a CDN on this computer, which keeps the tests free of network access.
/// </summary>
public sealed class ContentBrokerTests
{
    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        Directory.CreateDirectory(directory);

        return directory;
    }

    // Readable By Everyone And Writable By Its Owner, As A Download Creates A File, With No Execute Bit
    private const UnixFileMode DownloadedMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    private static Manifest CreateManifest(IReadOnlyDictionary<string, ManifestEntry>? files = null, IReadOnlyList<string>? excludeFromTarget = null) => new ()
    {
        VersionResources = "5.26.12.20",
        VersionExecutable = "5.26.12.24",
        HashAlgorithm = "SHA-256",
        ExcludeFromSource = [],
        ExcludeFromTarget = excludeFromTarget ?? [],
        Files = files ?? new Dictionary<string, ManifestEntry>()
    };

    private static ManifestEntry CreateEntry(byte[] content, bool executable = false)
        => new () { Size = content.Length, Hash = Convert.ToHexStringLower(SHA256.HashData(content)), Executable = executable };

    private static Manifest CreateManifest(IReadOnlyDictionary<string, byte[]> files)
        => CreateManifest(files.ToDictionary(file => file.Key, file => CreateEntry(file.Value)));

    // The Fallback Of The Marker File Is Listed Last, So That The Order Of The Manifest Does Not Bring It First
    private static Dictionary<string, byte[]> CreateDistribution()
    {
        string[] paths = [ "change_log.txt", DeploymentManifest.MarkerFile, "game/resources0.s2z", "game/resources1.s2z", "base/resources1.s2z", DeploymentManifest.MarkerFileFallback ];

        return paths.ToDictionary(path => path, path => Encoding.UTF8.GetBytes($"the distributed content of {path}"));
    }

    private static void WriteFile(string directory, string relativePath, string content)
    {
        FileInfo file = new (Path.Combine(directory, relativePath));

        file.Directory?.Create();

        File.WriteAllText(file.FullName, content);
    }

    // "Progress<T>" Posts Its Callbacks Asynchronously, So Events Could Arrive After The Synchronisation Returns; Recording Synchronously Keeps The Order Deterministic
    private sealed class RecordingProgress : IProgress<SynchronisationEvent>
    {
        public List<SynchronisationEvent> Events { get; } = [];

        public void Report(SynchronisationEvent value) => Events.Add(value);
    }

    [Test]
    public async Task A_Leftover_Partial_File_Is_Deleted_Before_The_Plan_Is_Reported()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string partialPath = Path.Combine(directory, "leftover.partial");

            File.WriteAllText(partialPath, "interrupted download");

            RecordingProgress recorder = new ();

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(), "was", directory, progress: recorder);

            int deletedIndex = recorder.Events.FindIndex(synchronisationEvent => synchronisationEvent.Kind is SynchronisationEventKind.Deleted);
            int planIndex    = recorder.Events.FindIndex(synchronisationEvent => synchronisationEvent.Kind is SynchronisationEventKind.PlanReady);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(partialPath)).IsFalse();
                await Assert.That(deletedIndex).IsGreaterThanOrEqualTo(0);
                await Assert.That(deletedIndex).IsLessThan(planIndex);
                await Assert.That(recorder.Events[planIndex].Plan).IsNotNull();
                await Assert.That(recorder.Events[planIndex].Plan?.FilesToDelete).IsEqualTo(1);
                await Assert.That(summary.FilesDeleted).IsEqualTo(1);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Local_File_Not_In_The_Manifest_Is_Deleted()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string stalePath = Path.Combine(directory, "stale.txt");

            File.WriteAllText(stalePath, "no longer distributed");

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(), "was", directory);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(stalePath)).IsFalse();
                await Assert.That(summary.FilesDeleted).IsEqualTo(1);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Local_File_Matching_A_Target_Exclusion_Is_Preserved()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            string protectedPath = Path.Combine(directory, "COMPEL.json");

            File.WriteAllText(protectedPath, "operator configuration");

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(excludeFromTarget: [ "COMPEL*" ]), "was", directory);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(protectedPath)).IsTrue();
                await Assert.That(summary.FilesDeleted).IsEqualTo(0);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task An_Up_To_Date_File_Is_Neither_Downloaded_Nor_Deleted()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            byte[] content = Encoding.UTF8.GetBytes("distributed content");

            string localPath = Path.Combine(directory, "data.bin");

            File.WriteAllBytes(localPath, content);

            Dictionary<string, ManifestEntry> files = new ()
            {
                ["data.bin"] = CreateEntry(content)
            };

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(files), "was", directory);

            using (Assert.Multiple())
            {
                await Assert.That(File.Exists(localPath)).IsTrue();
                await Assert.That(summary.FilesUpToDate).IsEqualTo(1);
                await Assert.That(summary.FilesDownloaded).IsEqualTo(0);
                await Assert.That(summary.FilesDeleted).IsEqualTo(0);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments("""{"versionResources": "5.26.10.31", "hashAlgorithm": "SHA-256", "excludeFromSource": ["manifest.json"], "excludeFromTarget": [], "files": {"hon.exe": {"size": 1, "hash": "00", "executable": true}}}""")]
    [Arguments("""{"versionExecutable": "5.26.10.31", "hashAlgorithm": "SHA-256", "excludeFromSource": ["manifest.json"], "excludeFromTarget": [], "files": {"hon.exe": {"size": 1, "hash": "00", "executable": true}}}""")]
    public async Task A_Manifest_With_Only_One_Of_Its_Versions_Is_Refused(string manifestWithOneVersion)
    {
        await Assert.That(() => JsonSerializer.Deserialize(manifestWithOneVersion, ManifestJSONContext.Default.Manifest)).Throws<JsonException>();
    }

    [Test]
    public async Task A_Flagged_File_That_Failed_To_Download_Is_Counted_Once()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            Dictionary<string, ManifestEntry> files = new ()
            {
                ["hon"] = CreateEntry(Encoding.UTF8.GetBytes("a program that is not present locally"), executable: true)
            };

            RecordingProgress recorder = new ();

            // Nothing Listens On The Discard Port, So The Connection Is Refused At Once
            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(files), "was", directory, baseURL: "http://127.0.0.1:9/", progress: recorder);

            using (Assert.Multiple())
            {
                await Assert.That(summary.FilesFailed).IsEqualTo(1);
                await Assert.That(recorder.Events.Any(synchronisationEvent => synchronisationEvent.Kind is SynchronisationEventKind.PermissionFailed)).IsFalse();
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task An_Up_To_Date_Flagged_File_Gains_The_Execute_Permission()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            byte[] content = Encoding.UTF8.GetBytes("a program");

            string localPath = Path.Combine(directory, "hon");

            File.WriteAllBytes(localPath, content);
            File.SetUnixFileMode(localPath, DownloadedMode);

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(new Dictionary<string, ManifestEntry> { ["hon"] = CreateEntry(content, executable: true) }), "was", directory);

            UnixFileMode mode = File.GetUnixFileMode(localPath);

            using (Assert.Multiple())
            {
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
                await Assert.That(mode.HasFlag(UnixFileMode.UserExecute)).IsTrue();
                await Assert.That(mode.HasFlag(UnixFileMode.GroupExecute)).IsTrue();
                await Assert.That(mode.HasFlag(UnixFileMode.OtherExecute)).IsTrue();
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_File_Without_The_Flag_Keeps_Its_Mode()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            byte[] content = Encoding.UTF8.GetBytes("a resource");

            string localPath = Path.Combine(directory, "readme.txt");

            File.WriteAllBytes(localPath, content);
            File.SetUnixFileMode(localPath, DownloadedMode);

            await ContentBroker.Synchronise(CreateManifest(new Dictionary<string, ManifestEntry> { ["readme.txt"] = CreateEntry(content) }), "was", directory);

            await Assert.That(File.GetUnixFileMode(localPath)).IsEqualTo(DownloadedMode);
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [ExcludeOn(OS.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_Flagged_File_Excluded_From_The_Target_Keeps_Its_Mode()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            byte[] content = Encoding.UTF8.GetBytes("the launcher");

            string localPath = Path.Combine(directory, "COMPEL");

            File.WriteAllBytes(localPath, content);
            File.SetUnixFileMode(localPath, DownloadedMode);

            Dictionary<string, ManifestEntry> files = new () { ["COMPEL"] = CreateEntry(content, executable: true) };

            await ContentBroker.Synchronise(CreateManifest(files, excludeFromTarget: [ "COMPEL" ]), "was", directory);

            await Assert.That(File.GetUnixFileMode(localPath)).IsEqualTo(DownloadedMode);
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments(null)]
    [Arguments("the content of another version")]
    public async Task The_Fallback_Of_The_Marker_File_Is_Complete_Before_Any_Other_File_Is_Requested(string? presentContent)
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            if (presentContent is not null)
                WriteFile(directory, DeploymentManifest.MarkerFileFallback, presentContent);

            Dictionary<string, byte[]> files = CreateDistribution();

            string markerFileFallbackPath = Path.Combine(directory, DeploymentManifest.MarkerFileFallback);

            ConcurrentQueue<(string Path, bool FallbackIsComplete)> requests = [];

            await using TestCDN cdn = new (files)
            {
                RequestReceived = path => requests.Enqueue((path, File.Exists(markerFileFallbackPath) && File.ReadAllBytes(markerFileFallbackPath).SequenceEqual(files[DeploymentManifest.MarkerFileFallback])))
            };

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(files), "was", directory, baseURL: cdn.BaseURL);

            using (Assert.Multiple())
            {
                await Assert.That(requests.Count).IsEqualTo(files.Count);
                await Assert.That(requests.First()).IsEqualTo((DeploymentManifest.MarkerFileFallback, false));
                await Assert.That(requests.Skip(1).All(request => request.FallbackIsComplete)).IsTrue();
                await Assert.That(summary.FilesDownloaded).IsEqualTo(files.Count);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Failed_Fallback_Of_The_Marker_File_Starts_No_Other_Transfer_And_Deletes_Nothing()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            WriteFile(directory, "no-longer-distributed.txt", "a file which is not in the manifest");

            Dictionary<string, byte[]> files = CreateDistribution();

            Manifest manifest = CreateManifest(files);

            files.Remove(DeploymentManifest.MarkerFileFallback);

            ConcurrentQueue<string> requests = [];

            await using TestCDN cdn = new (files) { RequestReceived = requests.Enqueue };

            SynchronisationSummary summary = await ContentBroker.Synchronise(manifest, "was", directory, baseURL: cdn.BaseURL);

            using (Assert.Multiple())
            {
                await Assert.That(string.Join(", ", requests)).IsEqualTo(DeploymentManifest.MarkerFileFallback);
                await Assert.That(summary.FilesDownloaded).IsEqualTo(0);
                await Assert.That(summary.FilesDeleted).IsEqualTo(0);
                await Assert.That(summary.FilesFailed).IsEqualTo(1);
                await Assert.That(File.Exists(Path.Combine(directory, "no-longer-distributed.txt"))).IsTrue();
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments(null)]
    [Arguments("the content of another version")]
    public async Task The_Marker_File_Is_Requested_After_Every_Other_File_Is_Complete(string? presentContent)
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            if (presentContent is not null)
                WriteFile(directory, DeploymentManifest.MarkerFile, presentContent);

            Dictionary<string, byte[]> files = CreateDistribution();

            string[] otherFiles = [.. files.Keys.Where(path => path != DeploymentManifest.MarkerFile)];

            ConcurrentQueue<(string Path, bool OtherFilesAreComplete)> requests = [];

            await using TestCDN cdn = new (files)
            {
                RequestReceived = path => requests.Enqueue((path, otherFiles.All(otherFile => File.Exists(Path.Combine(directory, otherFile)))))
            };

            SynchronisationSummary summary = await ContentBroker.Synchronise(CreateManifest(files), "was", directory, baseURL: cdn.BaseURL);

            using (Assert.Multiple())
            {
                await Assert.That(requests.Count).IsEqualTo(files.Count);
                await Assert.That(requests.Last()).IsEqualTo((DeploymentManifest.MarkerFile, true));
                await Assert.That(summary.FilesDownloaded).IsEqualTo(files.Count);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
                await Assert.That(File.ReadAllBytes(Path.Combine(directory, DeploymentManifest.MarkerFile)).SequenceEqual(files[DeploymentManifest.MarkerFile])).IsTrue();
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments(null)]
    [Arguments("the content of another version")]
    public async Task The_Marker_File_Is_Not_Downloaded_While_Another_File_Fails(string? presentContent)
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            if (presentContent is not null)
                WriteFile(directory, DeploymentManifest.MarkerFile, presentContent);

            string markerFilePath = Path.Combine(directory, DeploymentManifest.MarkerFile);

            Dictionary<string, byte[]> files = CreateDistribution();

            Manifest manifest = CreateManifest(files);

            Dictionary<string, byte[]> incompleteFiles = files.Where(file => file.Key != "game/resources1.s2z").ToDictionary(file => file.Key, file => file.Value);

            ConcurrentQueue<string> requests = [];

            await using TestCDN incompleteCDN = new (incompleteFiles) { RequestReceived = requests.Enqueue };

            SynchronisationSummary incompleteSummary = await ContentBroker.Synchronise(manifest, "was", directory, baseURL: incompleteCDN.BaseURL);

            string? contentAfterTheFailure = File.Exists(markerFilePath) ? await File.ReadAllTextAsync(markerFilePath) : null;

            await using TestCDN nextCDN = new (files);

            SynchronisationSummary summary = await ContentBroker.Synchronise(manifest, "was", directory, baseURL: nextCDN.BaseURL);

            using (Assert.Multiple())
            {
                await Assert.That(requests.Contains(DeploymentManifest.MarkerFile)).IsFalse();
                await Assert.That(incompleteSummary.FilesFailed).IsEqualTo(1);
                await Assert.That(contentAfterTheFailure).IsEqualTo(presentContent);
                await Assert.That(summary.FilesDownloaded).IsEqualTo(2);
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
                await Assert.That(File.ReadAllBytes(markerFilePath).SequenceEqual(files[DeploymentManifest.MarkerFile])).IsTrue();
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // The Launcher Is Closed At The First Request After The Fallback Of The Marker File, And At The Last Request Before The Marker File
    [Test]
    [Arguments(2)]
    [Arguments(5)]
    public async Task An_Interrupted_First_Synchronisation_Leaves_A_Safe_Directory_Which_The_Next_One_Completes(int interruptedRequest)
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            Dictionary<string, byte[]> files = CreateDistribution();

            Manifest manifest = CreateManifest(files);

            using CancellationTokenSource interruption = new ();

            int requestCount = 0;

            await using TestCDN cdn = new (files)
            {
                RequestReceived = _ => { if (Interlocked.Increment(ref requestCount) == interruptedRequest) interruption.Cancel(); }
            };

            await Assert.That(async () => await ContentBroker.Synchronise(manifest, "was", directory, baseURL: cdn.BaseURL, parallelTransfers: 1, cancellationToken: interruption.Token)).Throws<OperationCanceledException>();

            bool markerFileIsPresent = File.Exists(Path.Combine(directory, DeploymentManifest.MarkerFile));

            LocationSafetyVerdict verdict = LocationGuard.AssessDirectoryContents(directory).Verdict;

            await using TestCDN nextCDN = new (files);

            SynchronisationSummary summary = await ContentBroker.Synchronise(manifest, "was", directory, baseURL: nextCDN.BaseURL);

            using (Assert.Multiple())
            {
                await Assert.That(markerFileIsPresent).IsFalse();
                await Assert.That(verdict).IsEqualTo(LocationSafetyVerdict.Safe);
                await Assert.That(summary.FilesDownloaded).IsEqualTo(files.Count - (interruptedRequest - 1));
                await Assert.That(summary.FilesFailed).IsEqualTo(0);
                await Assert.That(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Count()).IsEqualTo(files.Count);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
