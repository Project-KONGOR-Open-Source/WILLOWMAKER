namespace WILLOWMAKER.Tests.Services;

/// <summary>
///     Verifies the location guard's assessment of a directory by its contents, and the foreign-entry enumeration and the display capping it uses.
///     A test build is a development build, whose location is never assessed, so the tests assess the contents of a directory directly.
/// </summary>
public sealed class LocationGuardTests
{
    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        Directory.CreateDirectory(directory);

        return directory;
    }

    private static void WriteFile(string directory, string relativePath)
    {
        FileInfo file = new (Path.Combine(directory, relativePath));

        file.Directory?.Create();

        File.WriteAllText(file.FullName, string.Empty);
    }

    [Test]
    public async Task An_Installation_Is_Safe_By_The_Marker_File()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            WriteFile(directory, DeploymentManifest.MarkerFile);
            WriteFile(directory, DeploymentManifest.MarkerFileFallback);
            WriteFile(directory, "game/resources0.s2z");

            LocationGuard.Result result = LocationGuard.AssessDirectoryContents(directory);

            using (Assert.Multiple())
            {
                await Assert.That(result.Verdict).IsEqualTo(LocationSafetyVerdict.Safe);
                await Assert.That(result.Reason).Contains(DeploymentManifest.MarkerFile);
                await Assert.That(result.ForeignEntries.Count).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task An_Installation_Without_The_Marker_File_Is_Safe_By_Its_Fallback()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            WriteFile(directory, DeploymentManifest.MarkerFileFallback);
            WriteFile(directory, "game/resources0.s2z");

            LocationGuard.Result result = LocationGuard.AssessDirectoryContents(directory);

            using (Assert.Multiple())
            {
                await Assert.That(result.Verdict).IsEqualTo(LocationSafetyVerdict.Safe);
                await Assert.That(result.Reason).Contains(DeploymentManifest.MarkerFileFallback);
                await Assert.That(result.ForeignEntries.Count).IsEqualTo(0);
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Fresh_Deployment_Is_Safe_And_One_With_A_Foreign_File_Is_Unsafe()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            WriteFile(directory, DeploymentManifest.ApplicationExecutableFileName);

            LocationSafetyVerdict freshDeployment = LocationGuard.AssessDirectoryContents(directory).Verdict;

            WriteFile(directory, "holiday-photos.zip");

            LocationGuard.Result withForeignFile = LocationGuard.AssessDirectoryContents(directory);

            using (Assert.Multiple())
            {
                await Assert.That(freshDeployment).IsEqualTo(LocationSafetyVerdict.Safe);
                await Assert.That(withForeignFile.Verdict).IsEqualTo(LocationSafetyVerdict.Unsafe);
                await Assert.That(string.Join(", ", withForeignFile.ForeignEntries)).IsEqualTo("holiday-photos.zip");
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task An_Empty_Directory_Has_No_Foreign_Entries()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            await Assert.That(LocationGuard.EnumerateForeignEntries(directory).Count).IsEqualTo(0);
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Fresh_Deployment_Has_No_Foreign_Entries()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            File.WriteAllText(Path.Combine(directory, DeploymentManifest.ApplicationExecutableFileName), string.Empty);
            File.WriteAllText(Path.Combine(directory, DeploymentManifest.LogFileName), string.Empty);

            foreach (string nativeLibraryFileName in DeploymentManifest.NativeLibrariesFileNames)
                File.WriteAllText(Path.Combine(directory, nativeLibraryFileName), string.Empty);

            await Assert.That(LocationGuard.EnumerateForeignEntries(directory).Count).IsEqualTo(0);
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Foreign_File_Is_Reported()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            File.WriteAllText(Path.Combine(directory, DeploymentManifest.ApplicationExecutableFileName), string.Empty);
            File.WriteAllText(Path.Combine(directory, "holiday-photos.zip"), string.Empty);

            IReadOnlyList<string> foreignEntries = LocationGuard.EnumerateForeignEntries(directory);

            using (Assert.Multiple())
            {
                await Assert.That(foreignEntries.Count).IsEqualTo(1);
                await Assert.That(foreignEntries[0]).IsEqualTo("holiday-photos.zip");
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_Subdirectory_Containing_Files_Is_Reported_With_A_Trailing_Glob_Suffix()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "documents"));

            File.WriteAllText(Path.Combine(directory, "documents", "important.txt"), string.Empty);

            IReadOnlyList<string> foreignEntries = LocationGuard.EnumerateForeignEntries(directory);

            using (Assert.Multiple())
            {
                await Assert.That(foreignEntries.Count).IsEqualTo(1);
                await Assert.That(foreignEntries[0]).IsEqualTo("documents/**");
            }
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task An_Empty_Subdirectory_Tree_Is_Not_Reported()
    {
        string directory = CreateTemporaryDirectory();

        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "empty", "nested"));

            await Assert.That(LocationGuard.EnumerateForeignEntries(directory).Count).IsEqualTo(0);
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task A_List_Longer_Than_The_Display_Cap_Is_Truncated_With_A_Trailing_Summary()
    {
        List<string> foreignEntries = [.. Enumerable.Range(1, 30).Select(index => $"file-{index}.txt")];

        IReadOnlyList<string> capped = LocationGuard.ApplyForeignEntriesDisplayCap(foreignEntries);

        using (Assert.Multiple())
        {
            await Assert.That(capped.Count).IsEqualTo(LocationGuard.MaximumCountOfForeignEntriesToDisplay + 1);
            await Assert.That(capped[LocationGuard.MaximumCountOfForeignEntriesToDisplay]).IsEqualTo("... and 5 more");
        }
    }

    [Test]
    public async Task A_List_Within_The_Display_Cap_Is_Returned_Unchanged()
    {
        List<string> foreignEntries = [ "one.txt", "two.txt" ];

        IReadOnlyList<string> capped = LocationGuard.ApplyForeignEntriesDisplayCap(foreignEntries);

        await Assert.That(capped).IsEquivalentTo(foreignEntries);
    }
}
