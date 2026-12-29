using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// An agent installed by a package manager (a .deb, an .rpm, an AUR package) has a file named <c>packaged</c> next to its
/// binary, its first line the manager's name (#1934). Updating the agent is then left to that manager: the agent never
/// replaces its own files, whatever folder it runs from. The phone app still updates as before.
/// </summary>
public static class PackageMarker
{
    public const string FileName = "packaged";

    /// <summary>What <see cref="ManagedBy"/> says for a marker without a usable name.</summary>
    public const string Unknown = "unknown";

    private const int MaxName = 32;
    private const int MaxLine = 64;

    /// <summary>
    /// The package manager that installed this agent, <see cref="Unknown"/> when the marker names none that is usable, or
    /// null when no package manager installed it. Read once at start: a package upgrade restarts the agent anyway.
    /// </summary>
    public static string? ManagedBy { get; } = Read(AppContext.BaseDirectory);

    /// <summary>The marker in <paramref name="folder"/>: null without one, else the manager's name or <see cref="Unknown"/>.</summary>
    internal static string? Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        try
        {
            // only the first line, and never more of it than a short padded name can be: the file is not ours to trust;
            // a line that does not end within the cap is rejected instead of trimming a truncated prefix
            using var reader = new StreamReader(path);
            var line = new StringBuilder();
            for (var c = reader.Read(); c is not -1 and not '\n'; c = reader.Read())
            {
                if (line.Length >= MaxLine) return Unknown;
                line.Append((char)c);
            }
            return Name(line.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // it is there, so a package manager put it there, even if this user cannot read it
            return Unknown;
        }
    }

    /// <summary>
    /// The manager's name from the marker's first line: lowercase letters, digits and "-", at most 32 of them, the line's
    /// surrounding whitespace (a Windows line end) left out; anything else is <see cref="Unknown"/>.
    /// </summary>
    internal static string Name(string line)
    {
        var name = line.Trim();
        return name.Length is > 0 and <= MaxName && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
            ? name
            : Unknown;
    }
}
