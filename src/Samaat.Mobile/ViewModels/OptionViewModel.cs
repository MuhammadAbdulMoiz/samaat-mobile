using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Samaat.Mobile.ViewModels;

/// <summary>A selectable choice: a noise mode (with its icon) or an EQ preset.</summary>
public sealed partial class OptionViewModel(string label, string? description, bool isSelected, Func<Task> select, string? iconKey = null) : ObservableObject
{
    public string? IconKey { get; } = iconKey;

    public bool HasIcon => IconKey is not null;

    public string Label { get; } = label;

    public string? Description { get; } = description;

    public bool HasDescription => Description is not null;

    [ObservableProperty]
    public partial bool IsSelected { get; private set; } = isSelected;

    public IAsyncRelayCommand SelectCommand { get; } = new AsyncRelayCommand(select);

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
