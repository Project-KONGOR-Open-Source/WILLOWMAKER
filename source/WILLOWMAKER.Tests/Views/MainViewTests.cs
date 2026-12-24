namespace WILLOWMAKER.Tests.Views;

/// <summary>
///     Verifies the form of <see cref="MainView"/>, which is created without a window.
/// </summary>
public sealed class MainViewTests
{
    [Test]
    public async Task Every_Status_Line_Wraps_So_That_A_Long_Address_In_It_Is_Not_Cut_Off()
    {
        (string? text, TextWrapping wrapping)[] statusLines = await HeadlessSession.Dispatch(() =>
        {
            MainViewModel viewModel = new ();

            viewModel.MasterServerProbe.StatusMessage = "Master Server Status";
            viewModel.CDNProbe.StatusMessage          = "CDN Status";
            viewModel.UserPortalProbe.StatusMessage   = "User Portal Status";

            MainView view = new () { DataContext = viewModel };

            return view.GetLogicalDescendants().OfType<TextBlock>().Where(block => block.Text?.EndsWith("Status", StringComparison.Ordinal) is true).Select(block => (block.Text, block.TextWrapping)).ToArray();
        });

        using (Assert.Multiple())
        {
            await Assert.That(statusLines.Select(line => line.text).SequenceEqual(["Master Server Status", "CDN Status", "User Portal Status"])).IsTrue();
            await Assert.That(statusLines.Where(line => line.wrapping is not TextWrapping.Wrap).Select(line => line.text)).IsEmpty();
        }
    }
}
