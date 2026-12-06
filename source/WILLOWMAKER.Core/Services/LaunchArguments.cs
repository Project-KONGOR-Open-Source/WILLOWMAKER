namespace WILLOWMAKER.Core.Services;

/// <summary>
///     The arguments WILLOWMAKER starts each program with. Tools, such as the map editor, are also started with the control plane, which lets external integrations send console commands to them. The game client does not start with the control plane enabled by default.
/// </summary>
public static class LaunchArguments
{
    /// <summary>
    ///     The arguments for the game client: the service addresses, followed by the resources.
    /// </summary>
    public static string[] ForGameClient(string address, string? userPortal, string[] resources) =>
    [
        // services
        .. ServiceArguments.For(address, userPortal),

        // resources
        $"-mod {string.Join(";", resources)}"
    ];

    /// <summary>
    ///     The arguments for the map editor: the resources, and the control plane.
    /// </summary>
    public static string[] ForMapEditor(string[] resources) =>
    [
        // resources
        $"-mod {string.Join(";", resources)}",

        // utilities
        "-controlplane"
    ];
}
