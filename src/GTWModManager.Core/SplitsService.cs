using System.Globalization;
using System.Xml.Linq;

namespace GTWModManager.Core;

/// <summary>A file of speedrun split times, as the game writes them.</summary>
/// <param name="Times">Seconds for each split (segment) on its own, not cumulative. 0 means no time.</param>
public sealed record SplitSet(string Name, string FilePath, IReadOnlyList<float> Times, DateTime Modified)
{
    /// <summary>Splits that have a time.</summary>
    public int Filled => Times.Count(t => t > 0.01f);

    /// <summary>
    /// The run's total: the sum of the splits that have a time, or null when none do. Some categories
    /// skip chapters, so missing splits don't stop a total (the game's own PB display does hide it then).
    /// </summary>
    public double? Total => Filled > 0 ? Times.Where(t => t > 0.01f).Sum(t => (double)t) : null;

    public bool SameTimesAs(SplitSet other) =>
        Times.Count == other.Times.Count && Times.Zip(other.Times).All(p => Math.Abs(p.First - p.Second) < 0.0005f);
}

/// <summary>
/// Switches between saved sets of speedrun splits.
///
/// Get To Work's speedrun timer compares a run against best_split_times.txt in its save folder
/// (AppData\LocalLow\Isto\Get To Work): an XML <c>SpeedrunTimerData</c> with one time per chapter,
/// in seconds. It reads the file when the timer starts and when the player presses "Reload splits".
/// Any other file in that folder in the same format is treated as a saved set; making one active
/// copies it over best_split_times.txt. gold_split_times.txt (best individual segments) is never touched.
/// </summary>
public sealed class SplitsService
{
    public const string ActiveFileName = "best_split_times.txt";
    public const string GoldFileName = "gold_split_times.txt";

    /// <summary>The main game's chapters, in the order the game stores their times.</summary>
    public static readonly string[] ChapterNames =
    [
        "Applying For Jobs", "Your First Interview", "Warehouse Trainee", "Warehouse Worker", "Unpaid Intern", "Junior Financial Analyst",
        "Middle Manager Interview", "Middle Management", "Department Head", "Vice President", "CEO",
    ];

    public SplitsService(string folder) => Folder = folder;

    public string Folder { get; }
    public string ActiveFile => Path.Combine(Folder, ActiveFileName);
    public bool FolderExists => Directory.Exists(Folder);

    /// <summary>
    /// The game's save folder. On Windows it's in the user's profile. On Linux the game runs through
    /// Proton, which keeps it in the game's own fake Windows drive, next to the game in its Steam library.
    /// </summary>
    public static string FolderFor(GamePaths? game)
    {
        if (Platform.IsWindows || game is null)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Isto", "Get To Work");
        // <library>/steamapps/common/Get To Work  ->  <library>/steamapps/compatdata/<appid>/pfx/drive_c/...
        var steamapps = Path.GetFullPath(Path.Combine(game.GameDir, "..", ".."));
        return Path.Combine(steamapps, "compatdata", GamePaths.SteamAppId, "pfx", "drive_c", "users", "steamuser",
            "AppData", "LocalLow", "Isto", "Get To Work");
    }

    public static string ChapterName(int index) =>
        index < ChapterNames.Length ? ChapterNames[index] : $"Split {index + 1}";

    /// <summary>The splits the game is using now, or null if it hasn't saved any yet.</summary>
    public SplitSet? Active() => File.Exists(ActiveFile) ? TryRead(ActiveFile) : null;

    /// <summary>Every other file in the folder that holds split times, newest first.</summary>
    public List<SplitSet> SavedSets()
    {
        if (!FolderExists) return [];
        return Directory.EnumerateFiles(Folder, "*.txt")
            .Where(f => !Path.GetFileName(f).Equals(ActiveFileName, StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(f).Equals(GoldFileName, StringComparison.OrdinalIgnoreCase))
            .Select(TryRead)
            .OfType<SplitSet>()
            .OrderByDescending(s => s.Modified)
            .ToList();
    }

    /// <summary>
    /// Makes <paramref name="set"/> the active splits. If the current splits aren't saved as a set
    /// yet, they're kept first as a backup set, so switching never loses a PB.
    /// Returns the name of that backup, if one was made.
    /// </summary>
    public string? Activate(SplitSet set)
    {
        if (!File.Exists(set.FilePath)) throw new FileNotFoundException($"{set.Name} no longer exists.", set.FilePath);
        string? backup = null;
        var current = Active();
        if (current is not null && current.Filled > 0 && !SavedSets().Any(s => s.SameTimesAs(current)))
            backup = SaveActiveAs($"Backup {DateTime.Now:yyyy-MM-dd HH.mm.ss}");

        var tmp = ActiveFile + ".tmp";
        File.Copy(set.FilePath, tmp, overwrite: true); // byte-for-byte, exactly as the game wrote it
        File.Move(tmp, ActiveFile, overwrite: true);
        return backup;
    }

    /// <summary>Saves the active splits as a new set. Returns the set's name.</summary>
    public string SaveActiveAs(string name)
    {
        if (!File.Exists(ActiveFile)) throw new InvalidOperationException("There are no active splits to save yet. Finish a run first.");
        var clean = CleanName(name);
        var dest = Path.Combine(Folder, clean + ".txt");
        if (File.Exists(dest)) throw new IOException($"A set called \"{clean}\" already exists.");
        File.Copy(ActiveFile, dest);
        return clean;
    }

    /// <summary>A set name that works as a file name and can't replace the game's own files.</summary>
    public static string CleanName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string(name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        if (clean.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) clean = clean[..^4].TrimEnd();
        if (clean.Length == 0) throw new ArgumentException("Give the set a name.");
        if (clean.Equals(Path.GetFileNameWithoutExtension(ActiveFileName), StringComparison.OrdinalIgnoreCase)
            || clean.Equals(Path.GetFileNameWithoutExtension(GoldFileName), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("That name is used by the game's own files. Pick another.");
        return clean;
    }

    /// <summary>Reads a SpeedrunTimerData file, or returns null if the file is something else.</summary>
    public static SplitSet? TryRead(string file)
    {
        try
        {
            var doc = XDocument.Load(file);
            if (doc.Root?.Name.LocalName != "SpeedrunTimerData") return null;
            var times = doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "times")?
                .Elements().Where(e => e.Name.LocalName == "float")
                .Select(e => float.Parse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture))
                .ToList();
            if (times is null) return null;
            return new SplitSet(Path.GetFileNameWithoutExtension(file), file, times, File.GetLastWriteTime(file));
        }
        catch (Exception e) when (e is System.Xml.XmlException or FormatException or OverflowException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>1:05.250 for split times; 1:02:05.250 once past an hour.</summary>
    public static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}"
            : $"{t.Minutes}:{t.Seconds:00}.{t.Milliseconds:000}";
    }
}
