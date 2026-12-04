using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace DwgToPngPoC;

internal static class ReleaseUpdater
{
    private const string Project = "DK-DWG-To-IMG-SWF-Converter";
    private const string Repository = "danhk0612/" + Project;
    private static readonly HttpClient Client = new()
    {
        DefaultRequestHeaders = { UserAgent = { new(Project, "1.0") } }
    };

    public static async Task<bool> CheckAsync(Form owner)
    {
        var release = await Client.GetFromJsonAsync<JsonElement>(
            $"https://api.github.com/repos/{Repository}/releases/latest");
        var tag = release.GetProperty("tag_name").GetString();
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var latest))
            throw new InvalidDataException("GitHub 릴리스 버전을 읽을 수 없습니다.");

        var assembly = typeof(ReleaseUpdater).Assembly.GetName().Version!;
        var installed = new Version(assembly.Major, assembly.Minor, assembly.Build);
        if (latest <= installed)
        {
            MessageBox.Show(owner, $"현재 최신 버전(v{installed})입니다.", "업데이트");
            return false;
        }

        var name = $"{Project}-{tag}-win-x64.zip";
        var asset = release.GetProperty("assets").EnumerateArray()
            .FirstOrDefault(a => a.GetProperty("name").GetString() == name);
        if (asset.ValueKind == JsonValueKind.Undefined ||
            !asset.TryGetProperty("digest", out var digest) || digest.GetString() is not string expected ||
            !expected.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("검증 가능한 win-x64 업데이트 패키지를 찾을 수 없습니다.");

        if (MessageBox.Show(owner, $"v{installed} → {tag}\n업데이트를 설치한 뒤 프로그램을 다시 시작할까요?",
                "업데이트", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;

        var temp = Directory.CreateTempSubdirectory("DwgUpdate-");
        var started = false;
        try
        {
            var zip = Path.Combine(temp.FullName, name);
            using (var input = await Client.GetStreamAsync($"https://github.com/{Repository}/releases/download/{tag}/{name}"))
            await using (var output = File.Create(zip))
                await input.CopyToAsync(output);

            await using (var file = File.OpenRead(zip))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(file));
                if (!hash.Equals(expected[7..], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("업데이트 파일의 SHA-256이 일치하지 않습니다.");
            }

            var stage = Path.Combine(temp.FullName, "package");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, stage));
            if (!File.Exists(Path.Combine(stage, Project + ".exe")))
                throw new InvalidDataException("업데이트 패키지에 실행 파일이 없습니다.");

            var script = Path.Combine(temp.FullName, "ApplyUpdate.ps1");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "ApplyUpdate.ps1"), script);
            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                         "-File", script, "-InstallDir", Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                         "-ParentId", Environment.ProcessId.ToString() })
                info.ArgumentList.Add(arg);
            using var helper = Process.Start(info) ?? throw new IOException("업데이트 도우미 실행 실패");
            started = true;
            return true;
        }
        finally
        {
            if (!started) temp.Delete(true);
        }
    }
}
