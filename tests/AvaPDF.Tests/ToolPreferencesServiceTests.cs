using AvaPDF.Desktop.Services;
using AvaPDF.Domain;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ToolPreferencesServiceTests
{
    [Fact]
    public void A_fresh_install_has_no_favourites_or_history()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var service = new ToolPreferencesService(directory.FullName);

            Assert.Empty(service.Favorites);
            Assert.Empty(service.Recent);
            Assert.False(service.IsFavorite(PdfOperationKind.Merge));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Favourites_survive_a_restart()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var first = new ToolPreferencesService(directory.FullName);
            first.ToggleFavorite(PdfOperationKind.Compress);
            first.ToggleFavorite(PdfOperationKind.SignPdf);

            var second = new ToolPreferencesService(directory.FullName);

            Assert.Equal([PdfOperationKind.Compress, PdfOperationKind.SignPdf], second.Favorites);
            Assert.True(second.IsFavorite(PdfOperationKind.SignPdf));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Toggling_removes_an_existing_favourite()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var service = new ToolPreferencesService(directory.FullName);
            service.ToggleFavorite(PdfOperationKind.Crop);
            service.ToggleFavorite(PdfOperationKind.Crop);

            Assert.Empty(service.Favorites);
            Assert.Empty(new ToolPreferencesService(directory.FullName).Favorites);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Recent_tools_are_most_recent_first_deduplicated_and_capped()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var service = new ToolPreferencesService(directory.FullName);
            service.RecordUse(PdfOperationKind.Merge);
            service.RecordUse(PdfOperationKind.Split);
            service.RecordUse(PdfOperationKind.Merge);
            service.RecordUse(PdfOperationKind.Crop);
            service.RecordUse(PdfOperationKind.Redact);
            service.RecordUse(PdfOperationKind.Watermark);
            service.RecordUse(PdfOperationKind.SignPdf);

            Assert.Equal(
                [PdfOperationKind.SignPdf, PdfOperationKind.Watermark, PdfOperationKind.Redact,
                 PdfOperationKind.Crop, PdfOperationKind.Merge],
                service.Recent);
            Assert.DoesNotContain(PdfOperationKind.Split, service.Recent);

            var reloaded = new ToolPreferencesService(directory.FullName);
            Assert.Equal(service.Recent, reloaded.Recent);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Recording_the_same_tool_twice_keeps_a_single_entry()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var service = new ToolPreferencesService(directory.FullName);
            service.RecordUse(PdfOperationKind.Optimize);
            service.RecordUse(PdfOperationKind.Optimize);

            Assert.Equal([PdfOperationKind.Optimize], service.Recent);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void A_corrupt_file_falls_back_to_empty_preferences()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "tool-preferences.json"), "{ not json");

            var service = new ToolPreferencesService(directory.FullName);

            Assert.Empty(service.Favorites);
            Assert.Empty(service.Recent);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Unknown_tool_names_are_dropped_instead_of_breaking_the_file()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory.FullName, "tool-preferences.json"),
                """{ "favorites": ["Merge", "这不是工具"], "recent": ["Split", "也不存在"] }""");

            var service = new ToolPreferencesService(directory.FullName);

            Assert.Equal([PdfOperationKind.Merge], service.Favorites);
            Assert.Equal([PdfOperationKind.Split], service.Recent);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }
}
