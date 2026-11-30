using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AvaPDF.Desktop.ViewModels;

/// <summary>Backs the help page: notes on top, tool tips grouped by category, with a local filter.</summary>
public partial class HelpViewModel : ObservableObject
{
    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<HelpGroup> _groups = HelpContent.Groups;

    [ObservableProperty]
    private bool _hasResults = true;

    public IReadOnlyList<HelpNote> Notes { get; } = HelpContent.Notes;

    public string ResultSummary => string.IsNullOrWhiteSpace(SearchText)
        ? $"共 {HelpContent.Groups.Sum(group => group.Tools.Count)} 个工具"
        : $"匹配 {Groups.Sum(group => group.Tools.Count)} 个工具";

    partial void OnSearchTextChanged(string value) => Refresh();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void Refresh()
    {
        var query = SearchText;
        if (string.IsNullOrWhiteSpace(query))
        {
            Groups = HelpContent.Groups;
            HasResults = true;
            OnPropertyChanged(nameof(ResultSummary));
            return;
        }

        var matches = HelpContent.Groups
            .Select(group => new HelpGroup(
                group.Category,
                group.Tools.Where(tool => Matches(tool, query)).ToArray()))
            .Where(group => group.Tools.Count > 0)
            .ToArray();

        Groups = matches;
        HasResults = matches.Length > 0;
        OnPropertyChanged(nameof(ResultSummary));
    }

    private static bool Matches(HelpToolItem tool, string query) =>
        tool.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || tool.Description.Contains(query, StringComparison.OrdinalIgnoreCase)
        || tool.Tip.Contains(query, StringComparison.OrdinalIgnoreCase)
        || tool.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase);
}
