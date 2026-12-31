using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
string activePath = Path.Combine(appData, "CodexSwitch", "active.json");

string? codexPath = null;
var overrides = new List<string>();
try
{
    if (File.Exists(activePath))
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(activePath));
        var r = doc.RootElement;
        if (r.TryGetProperty("codexPath", out var cp) && cp.GetString() is { Length: > 0 } cps && File.Exists(cps))
            codexPath = cps;
        bool enabled = r.TryGetProperty("enabled", out var en) && en.GetBoolean();
        if (enabled)
        {
            string name = r.GetProperty("name").GetString() ?? "custom";
            string baseUrl = r.GetProperty("baseUrl").GetString() ?? "";
            string model = r.GetProperty("model").GetString() ?? "";
            string key = Unprotect(r.GetProperty("keyProtected").GetString() ?? "");
            string protocol = r.TryGetProperty("protocol", out var pr) ? pr.GetString() ?? "responses" : "responses";
            {
                // Always route through local proxy: chat models get protocol
                // translation; responses models get identity-header passthrough.
                var proxy = new ChatProxy(baseUrl, key, translate: protocol == "chat");
                baseUrl = $"http://127.0.0.1:{proxy.Port}/v1";
            }
            string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            overrides.AddRange(new[]
            {
                "-c", $"model={Q(model)}",
                "-c", "model_provider=\"custom\"",
                "-c", $"model_providers.custom.name={Q(name)}",
                "-c", $"model_providers.custom.base_url={Q(baseUrl)}",
                "-c", "model_providers.custom.wire_api=\"responses\"",
                "-c", "model_providers.custom.requires_openai_auth=false",
                "-c", "model_providers.custom.supports_websockets=false",
                "-c", $"model_providers.custom.experimental_bearer_token={Q(key)}",
            });
        }
    }
}
catch { overrides.Clear(); }

codexPath ??= FindCodex();
if (codexPath == null) { Console.Error.WriteLine("CodexRelay: codex executable not found"); return 1; }

var psi = new ProcessStartInfo
{
    FileName = codexPath,
    UseShellExecute = false,
    RedirectStandardInput = true,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    CreateNoWindow = true,
};
foreach (var a in overrides) psi.ArgumentList.Add(a);
foreach (var a in args) psi.ArgumentList.Add(a);

using var proc = Process.Start(psi)!;
var stdin = Task.Run(async () =>
{
    try { await Console.OpenStandardInput().CopyToAsync(proc.StandardInput.BaseStream); } catch { }
    try { proc.StandardInput.Close(); } catch { }
});
var stdout = Task.Run(async () =>
{
    try { await proc.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput()); } catch { }
});
var stderr = Task.Run(async () =>
{
    try { await proc.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError()); } catch { }
});
await proc.WaitForExitAsync();
await Task.WhenAny(Task.WhenAll(stdout, stderr), Task.Delay(2000));
return proc.ExitCode;

static string? FindCodex()
{
    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    string bin = Path.Combine(local, "OpenAI", "Codex", "bin");
    if (Directory.Exists(bin))
    {
        var real = Directory.GetDirectories(bin)
            .Select(d => Path.Combine(d, "codex-real.exe"))
            .Where(File.Exists)
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
            .FirstOrDefault();
        if (real != null) return real;
        string self = Environment.ProcessPath ?? "";
        var exe = Directory.GetDirectories(bin)
            .Select(d => Path.Combine(d, "codex.exe"))
            .Where(f => File.Exists(f) && !string.Equals(f, self, StringComparison.OrdinalIgnoreCase)
                        && new FileInfo(f).Length > 10_000_000)
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
            .FirstOrDefault();
        if (exe != null) return exe;
    }
    string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "codex.cmd");
    return File.Exists(npm) ? npm : null;
}

static string Unprotect(string base64)
{
    byte[] data = Convert.FromBase64String(base64);
    var inp = new Native.DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(data.Length) };
    Marshal.Copy(data, 0, inp.pbData, data.Length);
    try
    {
        if (!Native.CryptUnprotectData(ref inp, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var outp))
            throw new InvalidOperationException("DPAPI unprotect failed");
        try
        {
            byte[] plain = new byte[outp.cbData];
            Marshal.Copy(outp.pbData, plain, 0, plain.Length);
            return Encoding.UTF8.GetString(plain);
        }
        finally { Native.LocalFree(outp.pbData); }
    }
    finally { Marshal.FreeHGlobal(inp.pbData); }
}

static class Native
{
[StructLayout(LayoutKind.Sequential)]
public struct DATA_BLOB { public int cbData; public IntPtr pbData; }

[DllImport("crypt32.dll", SetLastError = true)]
public static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

[DllImport("kernel32.dll")]
public static extern IntPtr LocalFree(IntPtr hMem);
}
