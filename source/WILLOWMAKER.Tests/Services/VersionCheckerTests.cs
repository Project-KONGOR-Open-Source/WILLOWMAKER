namespace WILLOWMAKER.Tests.Services;

/// <summary>
///     Verifies the script that replaces the installed files during a self-update.
/// </summary>
public sealed class VersionCheckerTests
{
    [Test]
    public async Task Apostrophes_In_Paths_Are_Doubled_In_The_Windows_Update_Script()
    {
        string script = VersionChecker.BuildWindowsUpdateScript
        (
            archivePath:            @"C:\Users\O'Brien\AppData\Local\Temp\WILLOWMAKER.update.zip",
            sourceDirectory:        @"C:\Users\O'Brien\AppData\Local\Temp\WILLOWMAKER.update",
            targetDirectory:        @"C:\Users\O'Brien\Heroes Of Newerth",
            executablePath:         @"C:\Users\O'Brien\Heroes Of Newerth\WILLOWMAKER.exe",
            relativePathsToReplace: [ "WILLOWMAKER.exe", "O'Brien.dll" ]
        );

        using (Assert.Multiple())
        {
            await Assert.That(script.Contains(@"'C:\Users\O''Brien\AppData\Local\Temp\WILLOWMAKER.update.zip'")).IsTrue();
            await Assert.That(script.Contains(@"'C:\Users\O''Brien\AppData\Local\Temp\WILLOWMAKER.update\*'")).IsTrue();
            await Assert.That(script.Contains(@"'C:\Users\O''Brien\Heroes Of Newerth'")).IsTrue();
            await Assert.That(script.Contains(@"'C:\Users\O''Brien\Heroes Of Newerth\WILLOWMAKER.exe'")).IsTrue();
            await Assert.That(script.Contains("@('WILLOWMAKER.exe', 'O''Brien.dll')")).IsTrue();
            await Assert.That(script.Contains("O'Brien")).IsFalse();
        }
    }
}
