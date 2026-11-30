using System.Text.Json;
using System.Text.Json.Serialization;
using AvaPDF.Domain;

namespace AvaPDF.Desktop.Services;

/// <summary>Favourites and recently used tools shown at the top of the sidebar.</summary>
public interface IToolPreferencesService
{
    IReadOnlyList<PdfOperationKind> Favorites { get; }

    /// <summary>Most recently used first, capped at <see cref="ToolPreferencesService.MaximumRecent"/>.</summary>
    IReadOnlyList<PdfOperationKind> Recent { get; }

    bool IsFavorite(PdfOperationKind kind);

    void ToggleFavorite(PdfOperationKind kind);

    void RecordUse(PdfOperationKind kind);
}

/// <summary>
/// Stores favourites and recent tools as a small JSON file next to the other settings.
/// A missing, unreadable or malformed file just means "no preferences yet" — it never blocks startup.
/// </summary>
public sealed class ToolPreferencesService : IToolPreferencesService
{
    public const int MaximumRecent = 5;

    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AvaPDF");

    private readonly string _path;
    private readonly List<PdfOperationKind> _favorites = [];
    private readonly List<PdfOperationKind> _recent = [];

    /// <param name="settingsDirectory">Defaults to %LocalAppData%/AvaPDF; tests pass a temp folder.</param>
    public ToolPreferencesService(string? settingsDirectory = null)
    {
        _path = Path.Combine(settingsDirectory ?? SettingsDirectory, "tool-preferences.json");
        Load();
    }

    public IReadOnlyList<PdfOperationKind> Favorites => _favorites;

    public IReadOnlyList<PdfOperationKind> Recent => _recent;

    public bool IsFavorite(PdfOperationKind kind) => _favorites.Contains(kind);

    public void ToggleFavorite(PdfOperationKind kind)
    {
        if (!_favorites.Remove(kind))
        {
            _favorites.Add(kind);
        }

        Save();
    }

    public void RecordUse(PdfOperationKind kind)
    {
        if (_recent.Count > 0 && _recent[0] == kind)
        {
            return;
        }

        _recent.Remove(kind);
        _recent.Insert(0, kind);
        if (_recent.Count > MaximumRecent)
        {
            _recent.RemoveRange(MaximumRecent, _recent.Count - MaximumRecent);
        }

        Save();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            // 用源生成的序列化上下文：AOT 发布时反射序列化被禁用，走反射会直接抛异常。
            var document = JsonSerializer.Deserialize(
                File.ReadAllText(_path),
                ToolPreferencesJsonContext.Default.PreferencesDocument);
            if (document is null)
            {
                return;
            }

            // 按字符串读入再自己解析：未知或已改名的工具只丢那一条，不会让整个文件失效。
            foreach (var name in document.Favorites ?? [])
            {
                if (TryParseKind(name, out var kind) && !_favorites.Contains(kind))
                {
                    _favorites.Add(kind);
                }
            }

            foreach (var name in document.Recent ?? [])
            {
                if (TryParseKind(name, out var kind) && !_recent.Contains(kind) && _recent.Count < MaximumRecent)
                {
                    _recent.Add(kind);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NotSupportedException)
        {
            _favorites.Clear();
            _recent.Clear();
        }
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var document = new PreferencesDocument(
                _favorites.Select(kind => kind.ToString()).ToList(),
                _recent.Select(kind => kind.ToString()).ToList());
            File.WriteAllText(
                _path,
                JsonSerializer.Serialize(document, ToolPreferencesJsonContext.Default.PreferencesDocument));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            // 写不进去也不影响本次会话里的收藏与最近使用，更不能因为偏好文件让程序启动失败。
        }
    }

    private static bool TryParseKind(string? name, out PdfOperationKind kind)
    {
        kind = default;
        return !string.IsNullOrWhiteSpace(name)
            && Enum.TryParse(name, ignoreCase: true, out kind)
            && Enum.IsDefined(kind);
    }

    internal sealed record PreferencesDocument(
        [property: JsonPropertyName("favorites")] List<string>? Favorites,
        [property: JsonPropertyName("recent")] List<string>? Recent);
}

/// <summary>
/// 源生成的 JSON 上下文。Native AOT 下反射序列化被禁用（JsonSerializerIsReflectionEnabledByDefault=false），
/// 用反射重载会抛 InvalidOperationException；这里显式绑定类型即可。
/// </summary>
[JsonSerializable(typeof(ToolPreferencesService.PreferencesDocument))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class ToolPreferencesJsonContext : JsonSerializerContext;
