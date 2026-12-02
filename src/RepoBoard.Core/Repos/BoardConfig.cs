using System.Text.Json.Serialization;
using RepoBoard.Core.IO;

namespace RepoBoard.Core.Repos;

/// <summary>One repository on the board and its auto-sync switches.</summary>
/// <param name="AutoPull">Fast-forward after each auto-fetch; implies <paramref name="AutoFetch"/> (ADR 0003).</param>
/// <param name="Group">The name of the <see cref="RepoGroup"/> it is in; null for none. One group at most (decision of the
/// user, 2026-11-30, ADR 0018).</param>
public sealed record RepoEntry(string Path, bool AutoFetch = false, bool AutoPull = false, string? Group = null);

/// <summary>A group of repositories the user made by hand (WP-11, ADR 0018); its place in the list is its place on the board.</summary>
/// <param name="Name">Unique on the board, compared without case (<see cref="Names"/>).</param>
/// <param name="Collapsed">Its repositories are hidden under its header.</param>
/// <param name="Color">The color of its header, one of a fixed palette; null for none (decision of the user, 2026-12-01).</param>
public sealed record RepoGroup(
    string Name,
    bool Collapsed = false,
    [property: JsonConverter(typeof(LenientEnumConverter<GroupColor>))] GroupColor? Color = null)
{
    public const int MaxNameLength = 60;

    /// <summary>"Work" and "work" are one group: the user would not tell them apart on the board.</summary>
    public static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    /// <summary>A name as typed, made usable: trimmed, without control characters; null if nothing is left or it is too long.</summary>
    public static string? Clean(string? name)
    {
        var cleaned = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return cleaned.Length is 0 or > MaxNameLength ? null : cleaned;
    }

    /// <summary>
    /// The group named <paramref name="name"/> in <paramref name="groups"/> (compared as <see cref="Names"/>); null if none.
    /// The one lookup for Core and UI: a change of the comparison lands everywhere (review 1.3.0, B4).
    /// </summary>
    public static RepoGroup? Find(IEnumerable<RepoGroup> groups, string? name) =>
        name is null ? null : groups.FirstOrDefault(g => Names.Equals(g.Name, name));

    /// <summary>Where the group named <paramref name="name"/> is in <paramref name="groups"/>; -1 if it is not there.</summary>
    public static int IndexIn(IReadOnlyList<RepoGroup> groups, string? name)
    {
        for (var i = 0; name is not null && i < groups.Count; i++)
        {
            if (Names.Equals(groups[i].Name, name))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// The palette a group's color comes from (decision of the user, 2026-12-01: eight fixed colors, no free choice – each is a
/// token with a light and a dark value, checked for contrast). The names are the values in the configuration and the
/// <c>data-color</c> of the header – do not rename.
/// </summary>
public enum GroupColor
{
    Blue,
    Green,
    Orange,
    Red,
    Purple,
    Teal,
    Pink,
    Gray,
}

/// <summary>When auto-sync shows a Windows notification (ADR 0006).</summary>
public enum NotificationLevel
{
    Off,

    /// <summary>Failures and skipped auto-pulls.</summary>
    Problems,

    /// <summary>Every auto-pull that brought commits, and the problems.</summary>
    PullsAndProblems,
}

/// <summary>Light or dark (WP-28). The names are the values in the configuration – do not rename.</summary>
public enum ColorScheme
{
    /// <summary>As Windows: the default, also for a configuration saved before WP-28.</summary>
    System,
    Light,
    Dark,
}

/// <summary>The language of the user interface (WP-28, ADR 0005). The names are the values in the configuration – do not rename.</summary>
public enum UiLanguage
{
    /// <summary>As Windows: German on a German Windows, English everywhere else. The default, also before WP-28.</summary>
    System,
    English,
    German,
}

/// <summary>
/// How the app behaves beside the board (ADR 0006). Start with Windows is not here: the Run entry in the registry is the
/// truth, the user can switch it off in the Task Manager.
/// </summary>
public sealed record AppSettings
{
    /// <summary>Closing the window keeps RepoBoard (and auto-sync) running in the notification area.</summary>
    public bool CloseToTray { get; init; } = true;

    [JsonConverter(typeof(LenientEnumConverter<NotificationLevel>))]
    public NotificationLevel Notifications { get; init; } = NotificationLevel.PullsAndProblems;

    /// <summary>The hint "keeps running in the notification area" came once.</summary>
    public bool TrayHintShown { get; init; }

    /// <summary>The hours offered between two update checks while RepoBoard runs; 0 is never (WP-10, as in FerretSharp).</summary>
    public static readonly int[] UpdateCheckIntervals = [0, 1, 4, 24];

    public const int DefaultUpdateCheckHours = 4;

    /// <summary>Look for a newer RepoBoard at start and while it runs (ADR 0007); "Check now" works either way.</summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Hours between two checks while RepoBoard runs, one of <see cref="UpdateCheckIntervals"/>; 0 is only at start.</summary>
    public int UpdateCheckHours { get; init; } = DefaultUpdateCheckHours;

    /// <summary>The newest version a Windows notification announced: each version once, not at every start.</summary>
    public string? UpdateNotified { get; init; }

    /// <summary>Light or dark; <c>--theme</c> overrides it for one session (WP-28).</summary>
    [JsonConverter(typeof(LenientEnumConverter<ColorScheme>))]
    public ColorScheme ColorScheme { get; init; }

    /// <summary>The UI language from the next start on; <c>--lang</c> overrides it for one session (WP-28, ADR 0005).</summary>
    [JsonConverter(typeof(LenientEnumConverter<UiLanguage>))]
    public UiLanguage Language { get; init; }
}

/// <summary>The content of <see cref="AppPaths.ConfigFile"/>.</summary>
public sealed record BoardConfig
{
    /// <summary>
    /// 2: groups (WP-11). A file of version 1 reads as one without groups; RepoBoard 1.0 does not save over version 2. A
    /// group's color (after 1.2) did not raise it: an older RepoBoard reads the file and only drops the colors when it saves –
    /// with version 3 it could not save the board at all.
    /// </summary>
    public const int CurrentVersion = 2;

    /// <summary>The intervals offered for auto-sync, in minutes.</summary>
    public static readonly int[] Intervals = [1, 2, 5, 10, 15, 30, 60];

    public const int DefaultAutoSyncMinutes = 5;

    public int Version { get; init; } = CurrentVersion;

    public IReadOnlyList<RepoEntry> Repos { get; init; } = [];

    /// <summary>The groups in the order the board shows them (WP-11).</summary>
    public IReadOnlyList<RepoGroup> Groups { get; init; } = [];

    /// <summary>Minutes between two auto-syncs of one repository.</summary>
    public int AutoSyncMinutes { get; init; } = DefaultAutoSyncMinutes;

    public AppSettings Settings { get; init; } = new();
}
