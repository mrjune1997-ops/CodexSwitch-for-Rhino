using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodexSwitch;

public sealed class ProviderProfile
{
    public string Name { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    /// <summary>API key encrypted with Windows DPAPI (CurrentUser), base64. Empty when unset.</summary>
    public string KeyProtected { get; set; } = "";
    /// <summary>responses | chat | auto. chat routes through the local translation proxy.</summary>
    public string Protocol { get; set; } = "auto";
}

public static class Paths
{
    /// <summary>RhinoAI panel runs Codex with this isolated CODEX_HOME.</summary>
    public static string IsolatedCodexHome =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RhinoAI", "Codex");

    public static string IsolatedConfigPath => Path.Combine(IsolatedCodexHome, "config.toml");

    public static string ProfileStoreDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodexSwitch");

    public static string ProfileStorePath => Path.Combine(ProfileStoreDir, "profiles.json");
}

public static class ProfileStore
{
    public static List<ProviderProfile> Load()
    {
        try
        {
            if (!File.Exists(Paths.ProfileStorePath)) return new();
            var json = File.ReadAllText(Paths.ProfileStorePath);
            return JsonSerializer.Deserialize<List<ProviderProfile>>(json) ?? new();
        }
        catch
        {
            return new();
        }
    }

    public static void Save(List<ProviderProfile> profiles)
    {
        Directory.CreateDirectory(Paths.ProfileStoreDir);
        var json = JsonSerializer.Serialize(profiles, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Paths.ProfileStorePath, json);
    }
}

/// <summary>DPAPI via crypt32 P/Invoke, so no extra package is needed. Windows only.</summary>
public static class KeyVault
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = Encoding.UTF8.GetBytes(plain);
        var inBlob = new DataBlob { cbData = bytes.Length, pbData = Marshal.AllocHGlobal(bytes.Length) };
        try
        {
            Marshal.Copy(bytes, 0, inBlob.pbData, bytes.Length);
            if (!CryptProtectData(ref inBlob, "CodexSwitch", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                throw new InvalidOperationException("DPAPI encrypt failed: " + Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, result.Length);
                return Convert.ToBase64String(result);
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }

    public static string Unprotect(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        var bytes = Convert.FromBase64String(protectedBase64);
        var inBlob = new DataBlob { cbData = bytes.Length, pbData = Marshal.AllocHGlobal(bytes.Length) };
        try
        {
            Marshal.Copy(bytes, 0, inBlob.pbData, bytes.Length);
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, out var outBlob))
                throw new InvalidOperationException("DPAPI decrypt failed: " + Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, result, 0, result.Length);
                return Encoding.UTF8.GetString(result);
            }
            finally { LocalFree(outBlob.pbData); }
        }
        finally { Marshal.FreeHGlobal(inBlob.pbData); }
    }
}

public static class ConfigWriter
{
    public sealed record CurrentState(string? Model, string? BaseUrl, bool HasCustomProvider);

    public static CurrentState ReadCurrent(string configPath)
    {
        if (!File.Exists(configPath)) return new(null, null, false);
        var text = File.ReadAllText(configPath);
        string? Grab(string key)
        {
            var m = Regex.Match(text, $@"(?m)^\s*{Regex.Escape(key)}\s*=\s*""([^""]*)""");
            return m.Success ? m.Groups[1].Value : null;
        }
        var hasCustom = Regex.IsMatch(text, @"(?m)^\s*model_provider\s*=\s*""custom""");
        return new(Grab("model"), Grab("base_url"), hasCustom);
    }

    /// <summary>
    /// Rewrite only the provider-related keys in the isolated config.toml.
    /// Everything else (other tables, comments) is preserved. A timestamped
    /// backup is written next to the original first. Returns backup path or null.
    /// Layout matters in TOML: managed top-level keys first, then the user's
    /// own top-level keys, then their tables, then [model_providers.custom]
    /// last - otherwise preserved top-level keys would fall inside our table.
    /// </summary>
    public static string? ApplyProvider(string configPath, ProviderProfile profile, string apiKey)
    {
        var top = new StringBuilder();
        top.AppendLine("# Managed by CodexSwitch plugin - provider keys are rewritten on switch");
        top.AppendLine("model_provider = \"custom\"");
        top.AppendLine($"model = {TomlString(profile.Model.Trim())}");

        var table = new StringBuilder();
        table.AppendLine("[model_providers.custom]");
        table.AppendLine("name = \"custom\"");
        table.AppendLine($"base_url = {TomlString(NormalizeBaseUrl(profile.BaseUrl))}");
        table.AppendLine("wire_api = \"responses\"");
        table.AppendLine("requires_openai_auth = false");
        table.AppendLine($"experimental_bearer_token = {TomlString(apiKey.Trim())}");
        return WriteMerged(configPath, top.ToString(), table.ToString());
    }

    /// <summary>Remove the custom provider so the panel falls back to ChatGPT sign-in.</summary>
    public static string? ApplyOfficial(string configPath) => WriteMerged(configPath, null, null);

    private static string? WriteMerged(string configPath, string? managedTop, string? managedTable)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
        string? backup = null;
        var keptTop = "";
        var keptTables = "";
        if (File.Exists(configPath))
        {
            var original = File.ReadAllText(configPath);
            backup = configPath + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.WriteAllText(backup, original);
            (keptTop, keptTables) = StripManagedParts(original);
        }
        var parts = new[] { managedTop, keptTop, keptTables, managedTable }
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Select(part => part!.TrimEnd());
        var result = string.Join("\n\n", parts) + "\n";
        // Atomic-ish write: temp file then replace.
        var tmp = configPath + ".tmp";
        File.WriteAllText(tmp, result);
        if (File.Exists(configPath))
            File.SetAttributes(configPath, FileAttributes.Normal);
        File.Move(tmp, configPath, overwrite: true);
        return backup;
    }

    /// <summary>
    /// Drop top-level model/model_provider keys and the [model_providers.custom]
    /// table (plus our own marker comment). Returns the preserved top-level
    /// lines and preserved table lines separately, both verbatim.
    /// </summary>
    public static (string Top, string Tables) StripManagedParts(string toml)
    {
        var lines = toml.Replace("\r\n", "\n").Split('\n');
        var top = new List<string>();
        var tables = new List<string>();
        var inTopLevel = true;
        var skippingCustomTable = false;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            var isTable = trimmed.StartsWith("[") && trimmed.Contains("]");
            if (isTable)
            {
                inTopLevel = false;
                var tableName = trimmed.Trim('[', ']').Trim();
                // [mcp_servers.rhino] is a stray table older RhinoAI wrote into
                // this isolated config. RhinoAI moves the WHOLE config aside
                // when it sees it, which would take our provider with it, and
                // the panel injects its MCP tools per-thread anyway. Drop it.
                skippingCustomTable = tableName == "model_providers.custom"
                    || tableName == "mcp_servers.rhino"
                    || tableName.StartsWith("mcp_servers.rhino.");
                if (skippingCustomTable) continue;
            }
            if (skippingCustomTable) continue;
            if (inTopLevel)
            {
                if (Regex.IsMatch(trimmed, @"^(model|model_provider)\s*=")) continue;
                if (trimmed.StartsWith("# Managed by CodexSwitch")) continue;
                top.Add(line);
            }
            else
            {
                tables.Add(line);
            }
        }
        return (string.Join("\n", top).Trim(), string.Join("\n", tables).Trim());
    }

    /// <summary>
    /// Trim trailing slash; if the URL has no path at all (just a host),
    /// append /v1 - Codex posts to {base_url}/responses and relays almost
    /// always mount that under /v1. A URL with any explicit path is untouched.
    /// </summary>
    public static string NormalizeBaseUrl(string url)
    {
        var trimmed = url.Trim().TrimEnd('/');
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.AbsolutePath.Length == 0 || uri.AbsolutePath == "/"))
        {
            trimmed += "/v1";
        }
        return trimmed;
    }

    private static string TomlString(string value) =>
        "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

/// <summary>
/// RhinoAI rewrites the isolated config.toml on every Codex launch, so the
/// provider cannot live there. Instead the panel's Codex "location" points at
/// CodexRelay.exe, which injects provider overrides via -c arguments.
/// Switching only rewrites active.json here.
/// </summary>
public static class RelayWriter
{
    public static string ActivePath => Path.Combine(Paths.ProfileStoreDir, "active.json");
    public static string RelayExePath => Path.Combine(Paths.ProfileStoreDir, "CodexRelay.exe");

    public static void DeployRelay()
    {
        Directory.CreateDirectory(Paths.ProfileStoreDir);
        string srcDir = Path.GetDirectoryName(typeof(RelayWriter).Assembly.Location) ?? "";
        foreach (var f in new[] { "CodexRelay.exe", "CodexRelay.dll", "CodexRelay.deps.json", "CodexRelay.runtimeconfig.json" })
        {
            string src = Path.Combine(srcDir, f);
            if (!File.Exists(src)) continue;
            try { File.Copy(src, Path.Combine(Paths.ProfileStoreDir, f), overwrite: true); }
            catch (IOException) { /* running relay locks it; update lands next restart */ }
        }
    }

    public static string? FindRealCodex()
    {
        // Prefer npm-installed Codex (usually newest; some relays reject
        // old desktop-app binaries as outdated clients).
        string npmVendor = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "npm", "node_modules", "@openai", "codex", "node_modules",
            "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
        if (File.Exists(npmVendor)) return npmVendor;
        string bin = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        if (Directory.Exists(bin))
        {
            var exe = Directory.GetDirectories(bin)
                .Select(d => Path.Combine(d, "codex-real.exe"))
                .Where(File.Exists)
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault()
                ?? Directory.GetDirectories(bin)
                .Select(d => Path.Combine(d, "codex.exe"))
                .Where(f => File.Exists(f) && new FileInfo(f).Length > 10_000_000)
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .FirstOrDefault();
            if (exe != null) return exe;
        }
        string npm = Path.Combine(Paths.ProfileStoreDir, "..", "npm", "codex.cmd");
        return File.Exists(npm) ? Path.GetFullPath(npm) : null;
    }

    // Rhino 9.3 的「位置」只读, 面板按搜索路径找 codex.exe。
    // 把真 codex.exe 改名 codex-real.exe, 包装器以 codex.exe 顶替。
    public static string? InstallShim()
    {
        DeployRelay();
        string bin = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        if (!Directory.Exists(bin)) return FindRealCodex();
        foreach (string dir in Directory.GetDirectories(bin))
        {
            string exe = Path.Combine(dir, "codex.exe");
            string real = Path.Combine(dir, "codex-real.exe");
            if (!File.Exists(exe) && !File.Exists(real)) continue;
            if (File.Exists(exe) && new FileInfo(exe).Length > 10_000_000 && !File.Exists(real))
                File.Move(exe, real);
            if (File.Exists(real))
            {
                // Shim may be running (panel session); if it's already our
                // small wrapper, keep it and just rewrite active.json.
                try { File.Copy(RelayExePath, exe, overwrite: true); }
                catch (IOException) when (File.Exists(exe) && new FileInfo(exe).Length < 10_000_000) { }
                return real;
            }
        }
        return FindRealCodex();
    }

    public static void ApplyProvider(ProviderProfile profile)
    {
        InstallShim();
        string? realCodex = FindRealCodex();
        var obj = new Dictionary<string, object?>
        {
            ["enabled"] = true,
            ["name"] = profile.Name,
            ["baseUrl"] = profile.BaseUrl,
            ["model"] = profile.Model,
            ["keyProtected"] = profile.KeyProtected,
            ["protocol"] = profile.Protocol == "chat" ? "chat" : "responses",
            ["codexPath"] = realCodex,
        };
        File.WriteAllText(ActivePath,
            JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void ApplyOfficial()
    {
        InstallShim();
        string? realCodex = FindRealCodex();
        var obj = new Dictionary<string, object?>
        {
            ["enabled"] = false,
            ["codexPath"] = realCodex,
        };
        File.WriteAllText(ActivePath,
            JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static (bool Enabled, string? Name, string? Model, string? BaseUrl) ReadCurrent()
    {
        try
        {
            if (!File.Exists(ActivePath)) return (false, null, null, null);
            using var doc = JsonDocument.Parse(File.ReadAllText(ActivePath));
            var r = doc.RootElement;
            bool en = r.TryGetProperty("enabled", out var e) && e.GetBoolean();
            string? G(string k) => r.TryGetProperty(k, out var v) ? v.GetString() : null;
            return (en, G("name"), G("model"), G("baseUrl"));
        }
        catch { return (false, null, null, null); }
    }
}
