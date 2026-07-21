using CommunityToolkit.Mvvm.ComponentModel;
using Sheeter.Core.Filtering;

namespace Sheeter.App.Models;

/// <summary>One row in the Filter tab's condition list, editable before being turned into a <see cref="FilterCondition"/>.</summary>
public partial class FilterConditionEntry : ObservableObject
{
    [ObservableProperty]
    private string _field = string.Empty;

    [ObservableProperty]
    private FilterOperator _operator = FilterOperator.Equals;

    [ObservableProperty]
    private string? _value;
}
