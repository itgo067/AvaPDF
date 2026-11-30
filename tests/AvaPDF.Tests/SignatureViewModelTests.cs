using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using Xunit;

namespace AvaPDF.Tests;

public sealed class SignatureViewModelTests
{
    [Fact]
    public async Task The_verify_tool_reports_a_document_without_signatures()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "plain.pdf");
            await File.WriteAllBytesAsync(path, SignaturePdfTests.CreateUnsignedPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.VerifySignatures, directory.FullName);

            Assert.True(workspace.ShowSignatureOptions);
            await workspace.LoadSignaturesCommand.ExecuteAsync(null);

            Assert.False(workspace.HasSignatureRows);
            Assert.Contains("没有数字签名", workspace.SignatureSummary);

            await workspace.RunCommand.ExecuteAsync(null);
            Assert.Empty(workspace.OutputFiles);
            Assert.Contains("没有发现数字签名", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task The_verify_tool_lists_a_signature_with_its_verdict()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = SignaturePdfTests.CreatePfx(directory.FullName);
            var signed = await SignaturePdfTests.SignAsync(pfx, SignaturePdfTests.CreateUnsignedPdf(), visible: false);
            var path = Path.Combine(directory.FullName, "signed.pdf");
            await File.WriteAllBytesAsync(path, signed);
            var workspace = await OpenAsync(path, PdfOperationKind.VerifySignatures, directory.FullName);

            await workspace.LoadSignaturesCommand.ExecuteAsync(null);

            var row = Assert.Single(workspace.SignatureRows);
            Assert.Contains("数学签名 通过", row.DetailText);
            // 自签名证书的链路不受信任，因此整体判定为“需要关注”。
            Assert.Equal("需要关注", row.VerdictText);
            Assert.False(row.IsTrustworthy);

            await workspace.RunCommand.ExecuteAsync(null);
            var report = Assert.Single(workspace.OutputFiles);
            Assert.EndsWith(".txt", report);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task The_sign_tool_requires_a_certificate_before_it_can_run()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "doc.pdf");
            await File.WriteAllBytesAsync(path, SignaturePdfTests.CreateUnsignedPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.SignPdf, directory.FullName);

            Assert.True(workspace.ShowSignOptions);
            Assert.False(workspace.RunCommand.CanExecute(null));

            workspace.PfxPath = SignaturePdfTests.CreatePfx(directory.FullName);
            Assert.True(workspace.RunCommand.CanExecute(null));

            // 证书密码在测试里是固定的。
            workspace.PfxPassword = "pwd-123";
            workspace.SignReason = "Unit test";
            workspace.ShowVisibleSignatureBox = true;
            workspace.SignatureText = "Test Signer";

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            var output = Assert.Single(workspace.OutputFiles);
            Assert.EndsWith(".pdf", output);
            Assert.Contains("签名", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    private static async Task<ToolWorkspaceViewModel> OpenAsync(string path, PdfOperationKind kind, string outputDirectory)
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        await viewModel.ApplyStartupOptions(new StartupOptions([path], kind, AutoRun: false));
        var workspace = viewModel.Workspace;
        workspace.OutputDirectory = outputDirectory;
        return workspace;
    }
}
