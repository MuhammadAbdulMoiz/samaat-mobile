using System.Text.Json;
using System.Text.Json.Serialization;
using Samaat.Core.Diagnostics;

namespace Samaat.Platform.Apple;

/// <param name="Address">Colon-separated, or null when iOS gave none.</param>
public sealed record KnownEarbud(string Id, string Name, string? Address, DateTimeOffset LastSeen);

[JsonSerializable(typeof(IReadOnlyList<KnownEarbud>))]
internal sealed partial class KnownEarbudsJson : JsonSerializerContext;

/// <summary>
/// Earbuds this iPhone has played through while Samaat was open. iOS has no list of paired headphones for apps, so Samaat
/// keeps its own: without it, earbuds would vanish from the list the moment they disconnect, and nothing could be brought
/// back from the computer. Saving never throws; an unreadable file means starting empty.
/// </summary>
public sealed class KnownEarbuds
{
    internal const int Max = 20;

    private readonly string? _path;
    private readonly Lock _gate = new();
    private List<KnownEarbud> _all;

    /// <param name="path">Null keeps the list in memory (tests).</param>
    public KnownEarbuds(string? path)
    {
        _path = path;
        _all = Load();
    }

    /// <summary>Most recently used first.</summary>
    public IReadOnlyList<KnownEarbud> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _all];
            }
        }
    }

    public void Saw(KnownEarbud earbud)
    {
        lock (_gate)
        {
            var before = _all.FirstOrDefault(e => e.Id == earbud.Id);
            if (before is not null && _all[0] == before && before with { LastSeen = earbud.LastSeen } == earbud)
            {
                return; // already first and unchanged: nothing worth a write
            }

            _all = [earbud, .. _all.Where(e => e.Id != earbud.Id).Take(Max - 1)];
            Save();
        }
    }

    private List<KnownEarbud> Load()
    {
        try
        {
            return _path is not null && File.Exists(_path)
                ? [.. (JsonSerializer.Deserialize(File.ReadAllBytes(_path), KnownEarbudsJson.Default.IReadOnlyListKnownEarbud) ?? [])
                    .Where(e => e is { Id.Length: > 0, Name: not null }).Take(Max)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            SamaatLog.Warn("Earbuds", "Couldn't read the earbuds seen before", ex);
            return [];
        }
    }

    private void Save()
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            // Beside the file, then over it, so a crash mid-write can't leave half a list.
            var temporary = _path + ".new";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(_all, KnownEarbudsJson.Default.IReadOnlyListKnownEarbud));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SamaatLog.Warn("Earbuds", "Couldn't save the earbuds seen", ex);
        }
    }
}
