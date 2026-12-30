using System.Text.RegularExpressions;

namespace Samaat.Platform.Apple;

/// <summary>
/// The earbuds' Bluetooth address from an audio output's UID. iOS builds the UID of a Bluetooth output from the address
/// ("30:5F:27:7C:71:7E-tacl"). Apple doesn't document the format, so a UID that doesn't look like that gives no address:
/// the earbuds still show, but can't be matched with the computer's.
/// </summary>
public static partial class RouteAddress
{
    public static string? Parse(string? uid) =>
        uid is not null && Address().Match(uid) is { Success: true } match ? match.Groups[1].Value.ToUpperInvariant().Replace('-', ':') : null;

    [GeneratedRegex("^([0-9A-F]{2}(?:[:-][0-9A-F]{2}){5})(?![0-9A-F])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
