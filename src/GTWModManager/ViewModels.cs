using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using GTWModManager.Core;

namespace GTWModManager;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RelayCommand(Func<object?, Task> run, Func<object?, bool>? canRun = null) : ICommand
{
    public RelayCommand(Action run, Func<bool>? canRun = null)
        : this(_ => { run(); return Task.CompletedTask; }, canRun is null ? null : _ => canRun()) { }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canRun?.Invoke(parameter) ?? true;
    public async void Execute(object? parameter) => await run(parameter);
}

public sealed class ModRow(ModInfo info, bool loaderActive) : Observable
{
    public ModInfo Info { get; } = info;
    public string Name => Info.Name;
    public string Version => Info.Version ?? "";
    public string Guids => Info.Guids ?? "";
    public string Location => Info.Location;
    public bool IsStray => Info.Kind == ModKind.Stray;
    public bool CanToggle => !IsStray && !Info.IsMissing;
    public bool IsLoaderActive { get; } = loaderActive;
    public string LoaderText => Names.Of(Info.Loader) + (IsLoaderActive ? "" : " (off)");

    public string KindText => Info.Kind switch
    {
        ModKind.Managed when Info.IsMissing => "Files missing",
        ModKind.Managed => Info.Source switch { "index" => "GitHub", "nexus" => "Nexus Mods", _ => "From file" },
        ModKind.Unmanaged => "Added manually",
        _ => "Not loaded",
    };

    private bool _isEnabled = info.IsEnabled;
    public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }

    /// <summary>The newer version in the community list, if there is one.</summary>
    private string? _updateVersion;
    public string? UpdateVersion
    {
        get => _updateVersion;
        set { if (Set(ref _updateVersion, value)) { Raise(nameof(HasUpdate)); Raise(nameof(UpdateText)); } }
    }

    public bool HasUpdate => UpdateVersion is not null;
    public string UpdateText => $"Update to {UpdateVersion}";
}

public sealed class CatalogRow(IndexEntry entry) : Observable
{
    public IndexEntry Entry { get; } = entry;
    public string Name => Entry.Name;
    public string Author => Entry.Author ?? "";
    public string Description => Entry.Description ?? "";
    public bool IsNexus => Entry.Nexus is not null;
    public string Tags => string.Join(", ", Entry.Tags);
    public bool HasTags => Entry.Tags.Count > 0;
    public string SourceText => Entry.Nexus is { } n ? $"Nexus Mods #{n.ModId}"
        : Entry.Repo is { } r ? "GitHub " + r : "Direct download";
    public string LoaderText => Entry.LoaderHint is { } l ? Names.Of(l) : "Loader detected on install";

    public IReadOnlyList<string> TagList => Entry.Tags;
    public bool IsInstalled => InstalledVersion is not null;

    private string? _installedVersion;
    public string? InstalledVersion
    {
        get => _installedVersion;
        set { if (Set(ref _installedVersion, value)) RaiseState(); }
    }

    private string? _latestVersion;
    public string? LatestVersion
    {
        get => _latestVersion;
        set { if (Set(ref _latestVersion, value)) RaiseState(); }
    }

    private void RaiseState()
    {
        foreach (var p in new[] { nameof(ActionText), nameof(StatusText), nameof(BadgeText), nameof(HasUpdate), nameof(IsInstalled) }) Raise(p);
    }

    public string BadgeText => InstalledVersion is null ? "Not installed"
        : HasUpdate ? $"Update: {InstalledVersion} → {LatestVersion}"
        : $"Installed {InstalledVersion}";

    public bool HasUpdate => InstalledVersion is not null && LatestVersion is not null &&
                             !string.Equals(InstalledVersion.TrimStart('v'), LatestVersion.TrimStart('v'), StringComparison.OrdinalIgnoreCase);

    public string ActionText => InstalledVersion is null ? "Install" : HasUpdate ? "Update" : "Reinstall";

    public string StatusText =>
        (InstalledVersion is null ? "Not installed" : $"Installed {InstalledVersion}") +
        (LatestVersion is null ? "" : $" · latest {LatestVersion}");
}

public static class Names
{
    public static string Of(ModLoader loader) => loader == ModLoader.BepInEx ? "BepInEx" : "MelonLoader";
    public static string Of(ModLoader? loader) => loader is { } l ? Of(l) : "no mod loader";
}

/// <summary>One split's time, for the splits tab.</summary>
public sealed record SplitTimeRow(string Chapter, string Time, bool HasTime);

/// <summary>A saved set of speedrun splits (or the active one), for the splits tab.</summary>
public sealed class SplitSetRow(SplitSet set, bool isActive)
{
    public SplitSet Set { get; } = set;
    public string Name => Set.Name;
    public bool IsActive { get; } = isActive;
    public string TotalText => Set.Total is { } t ? SplitsService.FormatTime(t) : "—";
    public string DetailText =>
        (Set.Filled == Set.Times.Count ? "All splits" : $"{Set.Filled} of {Set.Times.Count} splits") +
        $" · saved {Set.Modified:d MMM yyyy, HH:mm}";
    public IReadOnlyList<SplitTimeRow> Times { get; } = set.Times
        .Select((t, i) => new SplitTimeRow(SplitsService.ChapterName(i), t > 0.01f ? SplitsService.FormatTime(t) : "—", t > 0.01f))
        .ToList();
}

/// <summary>Visible when a bool is false (e.g. "no saved sets yet").</summary>
public sealed class FalseToVisibleConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is false ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when a number is 0 (a placeholder for an empty text box).</summary>
public sealed class ZeroToVisibleConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}
