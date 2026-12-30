namespace Samaat.Platform.Apple;

/// <summary>
/// Which Bluetooth Low Energy device is the pair of earbuds in use. iOS hides addresses, so this goes by what the device
/// says about itself: the earbuds' own address in its announcement, or the same name. Two equal candidates mean none is
/// taken, because the other pair may be someone else's.
/// </summary>
public static class BleMatcher
{
    /// <summary>How much nearer (in dB) one same-named device has to be before it counts as the pair being worn.</summary>
    internal const int ClearlyNearer = 10;

    /// <summary>Weaker than this (in dBm) is more likely across the room than in someone's ears.</summary>
    internal const int CloseBy = -75;

    private static readonly string[] Suffixes = ["(ble)", "(le)", "-ble", "_ble", " ble", "-le", "_le", " le"];
    private static readonly string[] Prefixes = ["ble-", "ble_", "le-", "le_"];

    public static BleSighting? Pick(string name, string? address, IReadOnlyList<BleSighting> heard) =>
        Candidates(name, address, heard).FirstOrDefault();

    /// <summary>
    /// The devices that are surely these earbuds, best first. More than one, because some earbuds show several Bluetooth Low
    /// Energy devices with one name (a OnePlus Buds 3 shows two) and only one of them has the controls.
    /// </summary>
    public static IReadOnlyList<BleSighting> Candidates(string name, string? address, IReadOnlyList<BleSighting> heard)
    {
        var wanted = Plain(name);
        var named = heard.Where(s => wanted.Length > 0 && s.Name is not null && Plain(s.Name) == wanted).ToList();
        // The earbuds' own address in the announcement, then the iPhone's own connections: iOS keeps the earbuds' side open
        // once they're paired, and that beats anything merely heard.
        List<BleSighting> sure = [.. heard.Where(s => Announces(s.ManufacturerData, address)).Union(named.Where(s => s.IsConnected))];
        if (sure.Count > 0)
        {
            return sure;
        }

        // Only a name to go by: a neighbour's pair must not be read or changed, so it has to be close and clearly the nearest.
        var nearest = named.Where(s => s.Rssi >= CloseBy).OrderByDescending(s => s.Rssi).ToList();
        return nearest.Count == 1 || (nearest.Count > 1 && nearest[0].Rssi - nearest[1].Rssi >= ClearlyNearer) ? [nearest[0]] : [];
    }

    /// <summary>True when looking longer can't give a better answer.</summary>
    public static bool IsCertain(string name, string? address, IReadOnlyList<BleSighting> heard) =>
        heard.Any(s => Announces(s.ManufacturerData, address) || (s.IsConnected && s.Name is not null && Plain(s.Name) == Plain(name)));

    /// <summary>Many earbuds put their address in the announcement, in either byte order.</summary>
    private static bool Announces(byte[]? data, string? address)
    {
        if (data is null || address is null)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromHexString(address.Replace(":", "", StringComparison.Ordinal));
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length != 6)
        {
            return false;
        }

        byte[] reversed = [.. Enumerable.Reverse(bytes)];
        return data.AsSpan().IndexOf(bytes) >= 0 || data.AsSpan().IndexOf(reversed) >= 0;
    }

    /// <summary>"realme Buds T200 Lite(BLE)" and "LE-realme Buds T200 Lite" are both "realme buds t200 lite".</summary>
    internal static string Plain(string name)
    {
        var plain = name.Trim().ToLowerInvariant();
        plain = Suffixes.FirstOrDefault(s => plain.EndsWith(s, StringComparison.Ordinal)) is { } suffix ? plain[..^suffix.Length] : plain;
        plain = Prefixes.FirstOrDefault(p => plain.StartsWith(p, StringComparison.Ordinal)) is { } prefix ? plain[prefix.Length..] : plain;
        return plain.Trim();
    }
}
