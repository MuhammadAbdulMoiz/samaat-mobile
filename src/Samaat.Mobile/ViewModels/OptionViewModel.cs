using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.UI.Controls;

namespace Samaat.Mobile.ViewModels;

/// <summary>A selectable choice: a noise mode (with its icon) or an EQ preset.</summary>
/// <param name="keepsAnswering">
/// The key can be tapped again before the earbuds answered: A, B, A in a row ends at A, and the screen reader's place isn't
/// lost to a key that turned itself off.
/// </param>
public sealed partial class OptionViewModel(string label, string? description, bool isSelected, Func<Task> select, string? iconKey = null, bool keepsAnswering = false) : ObservableObject
{
    public string? IconKey { get; } = iconKey;

    public bool HasIcon => IconKey is not null;

    /// <summary>A noise mode's picture.</summary>
    public ModeGlyphKind Glyph { get; init; }

    /// <summary>The gains an EQ preset's curve is drawn from; empty when the earbuds didn't report them.</summary>
    public IReadOnlyList<int> Gains { get; init; } = [];

    public bool HasCurve => Gains.Count > 1;

    public string Label { get; } = label;

    /// <summary>The label with a word to a line, for a tile four of which share a phone's width.</summary>
    public string TileLabel => Label.Replace(' ', '\n');

    /// <summary>The label without the words the row already says, for the keys on the list.</summary>
    public string ShortLabel { get; init; } = label;

    public string? Description { get; } = description;

    public bool HasDescription => Description is not null;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; } = isSelected;

    public IAsyncRelayCommand SelectCommand { get; } = new AsyncRelayCommand(select, keepsAnswering ? AsyncRelayCommandOptions.AllowConcurrentExecutions : AsyncRelayCommandOptions.None);

    /// <summary>
    /// Shows <paramref name="fresh"/> in <paramref name="shown"/>. When only the selection changed, the rows stay and just
    /// their marks move: rebuilding them would drop the screen reader's and the keyboard's place on every choice.
    /// </summary>
    public static void Update(ObservableCollection<OptionViewModel> shown, IReadOnlyList<OptionViewModel> fresh)
    {
        if (shown.Select(o => (o.Label, o.Description)).SequenceEqual(fresh.Select(o => (o.Label, o.Description))))
        {
            foreach (var (row, now) in shown.Zip(fresh))
            {
                row.IsSelected = now.IsSelected;
            }

            return;
        }

        shown.Clear();
        foreach (var option in fresh)
        {
            shown.Add(option);
        }
    }
}
