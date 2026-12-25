namespace WILLOWMAKER.Tests.Services;

/// <summary>
///     Verifies the arguments WILLOWMAKER starts each program with: the map editor is started with the control plane, and the game client never is.
/// </summary>
public sealed class LaunchArgumentsTests
{
    [Test]
    public async Task The_Map_Editor_Is_Started_With_Its_Resources_And_The_Control_Plane()
        => await Assert.That(string.Join('|', LaunchArguments.ForMapEditor(["base", "editor"]))).IsEqualTo("-mod base;editor|-controlplane");

    [Test]
    public async Task The_Game_Client_Is_Started_With_The_Services_And_Its_Resources()
        => await Assert.That(string.Join('|', LaunchArguments.ForGameClient(ServiceArguments.For("127.0.0.1:5555", false, "localhost:5557"), ["base", "game"]))).IsEqualTo("-masterserver 127.0.0.1:5555|-webserver 127.0.0.1:5555|-messageserver 127.0.0.1:5555|-ascensionserver 127.0.0.1:5555|-userportal localhost:5557|-mod base;game");

    [Test]
    public async Task The_Game_Client_Is_Never_Started_With_The_Control_Plane()
        => await Assert.That(LaunchArguments.ForGameClient(ServiceArguments.For("127.0.0.1:5555", false), ["base", "game"]).Contains("-controlplane")).IsFalse();
}
