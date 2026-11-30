using System.Collections.ObjectModel;
using AvaPDF.Application.Operations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaPDF.Desktop.ViewModels;

/// <summary>One editable row of the form: field label plus the value the user wants to write.</summary>
public partial class FormFieldItem : ObservableObject
{
    [ObservableProperty]
    private string _value;

    public FormFieldItem(PdfFormFieldDescriptor field)
    {
        Name = field.Name;
        Type = field.Type;
        CurrentValue = field.CurrentValue;
        Options = field.Options;
        _value = field.CurrentValue;
    }

    public string Name { get; }

    public PdfFormFieldType Type { get; }

    public string CurrentValue { get; }

    public IReadOnlyList<string> Options { get; }

    public bool IsChoice => Type == PdfFormFieldType.Choice && Options.Count > 0;

    public bool IsCheckBox => Type == PdfFormFieldType.CheckBox;

    public string TypeLabel => Type switch
    {
        PdfFormFieldType.Text => "文本",
        PdfFormFieldType.CheckBox => "勾选",
        PdfFormFieldType.Choice => "选项",
        PdfFormFieldType.Signature => "签名",
        _ => "其他"
    };

    public string Hint => string.IsNullOrEmpty(CurrentValue) ? "(空)" : CurrentValue;

    /// <summary>Checkbox state as a bool; keeps <see cref="Value"/> in sync with the PDF's export values.</summary>
    public bool IsChecked
    {
        get => Value.Trim() is "Yes" or "yes" or "true" or "True" or "On" or "1";
        set => Value = value ? "Yes" : "Off";
    }

    partial void OnValueChanged(string value) => OnPropertyChanged(nameof(IsChecked));
}

/// <summary>One editable row of the outline editor.</summary>
public partial class BookmarkRowItem : ObservableObject
{
    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private int _level;

    [ObservableProperty]
    private int _pageNumber;

    public BookmarkRowItem(string title, int level, int pageNumber)
    {
        _title = title;
        _level = level;
        _pageNumber = pageNumber;
    }

    public static BookmarkRowItem New(int level, int pageNumber) => new("新书签", level, pageNumber);

    public PdfBookmarkEntry ToEntry() => new(Title, Level, PageNumber);

    public string Summary => $"第 {Level} 级 · 第 {PageNumber} 页";
}

/// <summary>One row of the signature verification list; display-only.</summary>
public sealed record SignatureRowItem(
    string FieldName,
    string SignerName,
    string TimeText,
    string VerdictText,
    string DetailText,
    bool IsTrustworthy);

/// <summary>Corner choice for the visible signature box.</summary>
public sealed record SignatureCornerOption(PdfSignatureCorner Value, string Label);
