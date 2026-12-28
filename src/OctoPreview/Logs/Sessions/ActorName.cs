using System.Text.RegularExpressions;

namespace OctoPreview.Logs.Sessions;

/// <summary>
/// Who is on the other end of a line, taken apart. The client writes a
/// capsuleer as "Pilot[CORP](Ship)" and a rat by its bare name; the report
/// wants the three parts in their own columns.
/// </summary>
public readonly record struct ActorName(string Name, string Corp, string Ship, bool Player)
{
    private static readonly Regex PlayerRe = new(
        @"^(?<name>.+?)\s*\[(?<corp>[^\]]*)\]\s*(?:\((?<ship>[^)]*)\))?\s*$", RegexOptions.Compiled);

    /// <summary>A capsuleer is named with a corporation ticker in brackets; a rat is a bare name.</summary>
    public static bool IsPlayer(string? actor) =>
        !string.IsNullOrEmpty(actor) && actor.Contains('[') && actor.Contains(']');

    public static ActorName Parse(string? actor)
    {
        if (string.IsNullOrWhiteSpace(actor)) return new("", "", "", false);

        var m = PlayerRe.Match(actor.Trim());
        return m.Success
            ? new(m.Groups["name"].Value.Trim(), m.Groups["corp"].Value.Trim(), m.Groups["ship"].Value.Trim(), true)
            : new(actor.Trim(), "", "", false);
    }
}
