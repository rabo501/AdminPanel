using System.Text;

namespace AdminPanel.Tests;

public sealed class ScriptEncodingTests
{
    [Fact]
    public void AllPowerShellScripts_HaveUtf8BomAndCrlfLineEndings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? scriptsDir = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "AdminPanel.Wpf", "Scripts");
            if (Directory.Exists(candidate))
            {
                scriptsDir = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(scriptsDir);
        var files = Directory.GetFiles(scriptsDir!, "*.ps1", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file);
            Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                $"Skrypt {Path.GetFileName(file)} musi być zapisany w UTF-8 z BOM.");

            var content = strictUtf8.GetString(bytes, 3, bytes.Length - 3);
            for (var i = 0; i < content.Length; i++)
            {
                if (content[i] == '\n')
                {
                    Assert.True(i > 0 && content[i - 1] == '\r',
                        $"Skrypt {Path.GetFileName(file)} zawiera znak LF bez CR (wymagane CRLF dla Windows PowerShell 5.1).");
                }
            }
        }
    }
}
