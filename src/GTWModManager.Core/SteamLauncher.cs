using System.Diagnostics;
using Microsoft.Win32;

namespace GTWModManager.Core;

/// <summary>How to start the game: a program and its arguments, or a URL to open.</summary>
public sealed record LaunchCommand(string FileName, IReadOnlyList<string> Arguments, bool IsUrl);

/// <summary>
/// Starts Get To Work through Steam without bringing up Steam's window.
///
/// Opening steam://rungameid/... starts Steam normally (window and all) when it isn't running yet.
/// So when Steam is closed, start Steam itself with -silent (straight to the tray) and
/// -applaunch (launch the game once Steam is ready). When Steam is already running, the
/// steam:// link hands the game to it without showing a window.
/// </summary>
public static class SteamLauncher
{
    public static string GameUrl => $"steam://rungameid/{GamePaths.SteamAppId}";

    public static void Launch()
    {
        var cmd = Build(IsSteamRunning(), FindSteam());
        if (cmd.IsUrl)
        {
            Platform.Open(cmd.FileName);
            return;
        }
        var psi = new ProcessStartInfo(cmd.FileName) { UseShellExecute = false };
        foreach (var a in cmd.Arguments) psi.ArgumentList.Add(a);
        Process.Start(psi);
    }

    /// <param name="steam">Steam's program, or "flatpak:" for Flatpak Steam on Linux; null if not found.</param>
    public static LaunchCommand Build(bool steamRunning, string? steam)
    {
        if (steamRunning || steam is null)
            return new LaunchCommand(GameUrl, [], IsUrl: true);
        string[] args = ["-silent", "-applaunch", GamePaths.SteamAppId];
        return steam == FlatpakSteam
            ? new LaunchCommand("flatpak", ["run", "com.valvesoftware.Steam", .. args], IsUrl: false)
            : new LaunchCommand(steam, args, IsUrl: false);
    }

    public const string FlatpakSteam = "flatpak:";

    public static bool IsSteamRunning()
    {
        try { return Process.GetProcessesByName("steam").Length > 0; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Steam's own program, so it can be started with options.</summary>
    public static string? FindSteam()
    {
        if (Platform.IsWindows)
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) is string exe
                && File.Exists(exe))
                return Path.GetFullPath(exe);
            return GameLocator.SteamRoots().Select(r => Path.Combine(r, "steam.exe")).FirstOrDefault(File.Exists);
        }

        if (Platform.FindOnPath("steam") is { } onPath) return onPath;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (Directory.Exists(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam")) && Platform.FindOnPath("flatpak") is not null)
            return FlatpakSteam;
        return null;
    }
}
