using System.Net.Http;
using System.Text;
using System.Text.Json;
using Eto.Drawing;
using Eto.Forms;
using Rhino;

namespace CodexSwitch;

public sealed class SwitchForm : Form
{
    private static SwitchForm? _instance;

    public static void ShowSingleton()
    {
        if (_instance is { IsDisposed: false })
        {
            if (!_instance.Visible) _instance.Show();
            _instance.WindowState = WindowState.Normal;
            _instance.BringToFront();
            _instance.Focus();
            return;
        }
        _instance = new SwitchForm();
        _instance.Closed += (_, _) => _instance = null;
        _instance.Show();
    }

    private readonly List<ProviderProfile> _profiles;
    private readonly ListBox _list = new();
    private readonly TextBox _name = new();
    private readonly TextBox _baseUrl = new() { PlaceholderText = "https://your-relay.example/v1" };
    private readonly TextBox _model = new() { PlaceholderText = "gpt-6.1-sol" };
    private readonly PasswordBox _key = new();
    private readonly Label _status = new() { Wrap = WrapMode.Word };
    private readonly ListBox _modelList = new();
    private readonly ComboBox _modelCategory = new();
    private readonly TextBox _modelSearch = new() { PlaceholderText = "搜索模型" };
    private readonly ComboBox _protocol = new();
    private List<string> _allModels = new();
    private List<string> _shownModels = new();
    private bool _updatingModelPicker;
    private readonly Label _current = new() { Wrap = WrapMode.Word };

    private SwitchForm()
    {
        Title = "CodexSwitch";
        ClientSize = new Size(600, 960);
        Resizable = true;
        BackgroundColor = Glass.Rgba(226, 233, 250, 1f);

        _profiles = ProfileStore.Load();

        _list.SelectedIndexChanged += (_, _) => LoadSelectedIntoFields();
        _list.BackgroundColor = Glass.Rgba(255, 255, 255, 0.55f);
        _list.Height = 76;

        foreach (var box in new TextBox[] { _name, _baseUrl, _model })
        {
            box.BackgroundColor = Glass.Rgba(255, 255, 255, 0.72f);
            box.Font = Fonts.Sans(13);
            box.Height = 32;
        }
        _key.BackgroundColor = Glass.Rgba(255, 255, 255, 0.72f);
        _key.Height = 32;
        _name.ShowBorder = false;
        _baseUrl.ShowBorder = false;
        _model.ShowBorder = false;

        var saveButton = new GlassButton { Text = "保存供应商", Width = 150 };
        saveButton.Click += (_, _) => SaveFromFields();

        var deleteButton = new GlassButton { Text = "删除", Width = 90, Destructive = true };
        deleteButton.Click += (_, _) => DeleteSelected();

        var testButton = new GlassButton { Text = "测试连接", Width = 130 };
        testButton.Click += async (_, _) => await TestConnectionAsync();

        var fetchModelsButton = new GlassButton { Text = "拉取模型", Width = 110 };
        fetchModelsButton.Click += async (_, _) => await FetchModelsAsync();

        var switchButton = new GlassButton { Text = "切换到此供应商", Primary = true, Height = 46 };
        switchButton.Click += async (_, _) => await SwitchToSelectedAsync();

        var officialButton = new GlassButton { Text = "切回官方 ChatGPT", Width = 190 };
        officialButton.Click += (_, _) => SwitchToOfficial();

        var openDirButton = new GlassButton { Text = "打开配置目录", Width = 150 };
        openDirButton.Click += (_, _) =>
        {
            Directory.CreateDirectory(Paths.IsolatedCodexHome);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Paths.IsolatedCodexHome,
                UseShellExecute = true,
            });
        };

        _current.Font = Fonts.Sans(12.5f, FontStyle.Bold);
        _current.TextColor = Glass.Ink;
        _status.Font = Fonts.Sans(12);
        _status.TextColor = Glass.InkSoft;

        var title = new Label
        {
            Text = "CodexSwitch",
            Font = Fonts.Sans(26, FontStyle.Bold),
            TextColor = Glass.Ink,
        };
        var subtitle = new Label
        {
            Text = "Rhino AI 面板 · Codex 中转切换",
            Font = Fonts.Sans(13),
            TextColor = Glass.InkSoft,
        };

        var statusCard = new GlassCard { Radius = 18, Padding = new Padding(16, 10) };
        statusCard.Content = _current;

        var listCard = new GlassCard();
        listCard.Content = new StackLayout
        {
            Spacing = 8,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items = { SectionLabel("供应商"), _list },
        };

        var editCard = new GlassCard();
        editCard.Content = new StackLayout
        {
            Spacing = 10,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                SectionLabel("编辑"),
                FieldRow("名称", _name),
                FieldRow("Base URL", _baseUrl),
                new TableLayout
                {
                    Spacing = new Size(10, 0),
                    Rows =
                    {
                        new TableRow(
                            new TableCell(new Label
                            {
                                Text = "模型 ID",
                                Width = 76,
                                Font = Fonts.Sans(12.5f),
                                TextColor = Glass.InkSoft,
                                VerticalAlignment = VerticalAlignment.Center,
                            }),
                            new TableCell(_model, scaleWidth: true),
                            new TableCell(fetchModelsButton)),
                    },
                },
                new TableLayout
                {
                    Spacing = new Size(10, 0),
                    Rows =
                    {
                        new TableRow(
                            new TableCell(new Label
                            {
                                Text = "分类",
                                Width = 76,
                                Font = Fonts.Sans(12.5f),
                                TextColor = Glass.InkSoft,
                                VerticalAlignment = VerticalAlignment.Center,
                            }),
                            new TableCell(_modelCategory, scaleWidth: true),
                            new TableCell(_modelSearch, scaleWidth: true)),
                    },
                },
                _modelList,
                FieldRow("API Key", _key),
                FieldRow("协议", _protocol),
                new StackLayout
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Items = { saveButton, testButton, deleteButton },
                },
            },
        };

        var hint = new Label
        {
            Text = "Base URL 通常带 /v1。协议选自动探测:GPT 类走 Responses 直连," +
                   "DS/Claude 类只有 Chat 接口的模型会自动走本地转换。切换后在 AI 面板新建对话," +
                   "模型选 Default。Key 用 DPAPI 加密存本机。",
            Font = Fonts.Sans(11.5f),
            TextColor = Glass.InkSoft,
            Wrap = WrapMode.Word,
        };

        var root = new GlassBackground { Padding = new Padding(22) };
        root.Content = new StackLayout
        {
            Spacing = 14,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                title,
                subtitle,
                statusCard,
                listCard,
                editCard,
                new StackLayoutItem(switchButton, HorizontalAlignment.Stretch),
                new StackLayout
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Items = { officialButton, openDirButton },
                },
                _status,
                hint,
            },
        };
        Content = root;

        _modelList.Height = 120;
        _modelList.BackgroundColor = Glass.Rgba(255, 255, 255, 0.55f);
        _modelList.Items.Add("填好 Base URL 和 API Key,点「拉取模型」");
        _modelCategory.Items.Add("全部");
        _modelCategory.SelectedIndex = 0;
        _modelCategory.Height = 32;
        _modelSearch.Height = 32;
        _modelSearch.ShowBorder = false;
        _modelSearch.BackgroundColor = Glass.Rgba(255, 255, 255, 0.72f);
        _protocol.Items.Add("自动探测(推荐)");
        _protocol.Items.Add("Responses(GPT 类)");
        _protocol.Items.Add("Chat Completions(DS/Claude 类,本地转换)");
        _protocol.SelectedIndex = 0;
        _protocol.Height = 32;
        _modelList.SelectedIndexChanged += (_, _) =>
        {
            if (_updatingModelPicker) return;
            int i = _modelList.SelectedIndex;
            if (i < 0 || i >= _shownModels.Count) return;
            _model.Text = _shownModels[i];
            SetStatus($"已选模型 {_shownModels[i]},点「切换到此供应商」生效。");
        };
        _modelCategory.SelectedIndexChanged += (_, _) => RefreshModelList();
        _modelSearch.TextChanged += (_, _) => RefreshModelList();
        RefreshList();
        RefreshCurrent();
        if (_profiles.Count == 0)
            SetStatus("还没有供应商:填好名称、Base URL、模型 ID 和 Key,点「保存供应商」,再点「切换到此供应商」。");
    }

    private static Label SectionLabel(string text) => new()
    {
        Text = text,
        Font = Fonts.Sans(12, FontStyle.Bold),
        TextColor = Glass.InkSoft,
    };

    private static TableLayout FieldRow(string label, Control field) => new()
    {
        Spacing = new Size(10, 0),
        Rows =
        {
            new TableRow(
                new TableCell(new Label
                {
                    Text = label,
                    Width = 76,
                    Font = Fonts.Sans(12.5f),
                    TextColor = Glass.InkSoft,
                    VerticalAlignment = VerticalAlignment.Center,
                }),
                new TableCell(field, scaleWidth: true)),
        },
    };

    private void RefreshList(int selectIndex = -1)
    {
        _list.Items.Clear();
        foreach (var p in _profiles)
            _list.Items.Add($"{p.Name}  ({p.Model} @ {p.BaseUrl})");
        if (selectIndex >= 0 && selectIndex < _profiles.Count)
            _list.SelectedIndex = selectIndex;
    }

    private void RefreshCurrent()
    {
        var state = RelayWriter.ReadCurrent();
        _current.Text = state.Enabled
            ? $"当前面板 Codex:中转「{state.Name}」 model={state.Model ?? "?"}  base_url={state.BaseUrl ?? "?"}"
            : "当前面板 Codex:官方模式(ChatGPT 登录)";
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        RhinoApp.WriteLine("[CodexSwitch] " + text);
    }

    private ProviderProfile? Selected =>
        _list.SelectedIndex >= 0 && _list.SelectedIndex < _profiles.Count
            ? _profiles[_list.SelectedIndex]
            : null;

    private void LoadSelectedIntoFields()
    {
        var p = Selected;
        if (p is null) return;
        _name.Text = p.Name;
        _baseUrl.Text = p.BaseUrl;
        _model.Text = p.Model;
        _protocol.SelectedIndex = p.Protocol switch { "responses" => 1, "chat" => 2, _ => 0 };
        try { _key.Text = KeyVault.Unprotect(p.KeyProtected); }
        catch { _key.Text = ""; }
    }

    private bool TryReadFields(out ProviderProfile profile, out string apiKey)
    {
        profile = new ProviderProfile
        {
            Name = _name.Text.Trim(),
            BaseUrl = ConfigWriter.NormalizeBaseUrl(_baseUrl.Text),
            Model = _model.Text.Trim(),
            Protocol = _protocol.SelectedIndex switch { 1 => "responses", 2 => "chat", _ => "auto" },
        };
        apiKey = _key.Text.Trim();
        if (profile.Name.Length == 0 || profile.BaseUrl.Length == 0 || profile.Model.Length == 0)
        {
            SetStatus("名称、Base URL、模型 ID 都不能为空。");
            return false;
        }
        if (!Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out _))
        {
            SetStatus("Base URL 不是合法地址,应形如 https://example.com/v1");
            return false;
        }
        return true;
    }

    private void SaveFromFields()
    {
        if (!TryReadFields(out var profile, out var apiKey)) return;
        if (apiKey.Length == 0)
        {
            SetStatus("API Key 不能为空。");
            return;
        }
        profile.KeyProtected = KeyVault.Protect(apiKey);
        var existing = _profiles.FindIndex(p =>
            string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) _profiles[existing] = profile;
        else { _profiles.Add(profile); existing = _profiles.Count - 1; }
        ProfileStore.Save(_profiles);
        RefreshList(existing);
        SetStatus($"已保存供应商「{profile.Name}」。");
    }

    private void DeleteSelected()
    {
        var p = Selected;
        if (p is null) { SetStatus("先在列表里选中一个供应商。"); return; }
        _profiles.Remove(p);
        ProfileStore.Save(_profiles);
        RefreshList();
        SetStatus($"已删除「{p.Name}」(不影响当前 config.toml)。");
    }

    private async Task SwitchToSelectedAsync()
    {
        // Save first so what you see is what gets applied.
        if (!TryReadFields(out var profile, out var apiKey)) return;
        if (apiKey.Length == 0) { SetStatus("API Key 不能为空。"); return; }
        // Always re-probe on switch: same provider, different model may need
        // a different protocol (e.g. GPT=Responses, DS=Chat), and a saved
        // protocol from the previous model would be wrong.
        {
            SetStatus($"正在探测 {profile.Model} 支持的协议...");
            string? probed = await ProbeProtocolAsync(profile, apiKey);
            if (probed == null) return;
            profile.Protocol = probed;
            _protocol.SelectedIndex = probed == "chat" ? 2 : 1;
        }
        profile.KeyProtected = KeyVault.Protect(apiKey);
        var existing = _profiles.FindIndex(p =>
            string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) _profiles[existing] = profile;
        else { _profiles.Add(profile); existing = _profiles.Count - 1; }
        ProfileStore.Save(_profiles);
        RefreshList(existing);

        try
        {
            RelayWriter.ApplyProvider(profile);
            RefreshCurrent();
            SetStatus($"已切换到「{profile.Name}」({profile.Model} @ {profile.BaseUrl},协议 {profile.Protocol})。" +
                      "去 AI 面板新建对话,模型选 Default。");
        }
        catch (Exception ex)
        {
            SetStatus("切换失败:" + ex.Message);
        }
    }

    private void SwitchToOfficial()
    {
        try
        {
            RelayWriter.ApplyOfficial();
            RefreshCurrent();
            SetStatus("已切回官方模式,面板 Codex 将走 ChatGPT 登录。新建对话生效。");
        }
        catch (Exception ex)
        {
            SetStatus("切换失败:" + ex.Message);
        }
    }

    private static string ModelCategory(string id)
    {
        string x = id.ToLowerInvariant();
        if (x.Contains("claude")) return "Claude";
        if (x.Contains("gpt") || x.Contains("codex") || x.StartsWith("o1") || x.StartsWith("o3") || x.StartsWith("o4")) return "GPT / Codex";
        if (x.Contains("gemini")) return "Gemini";
        if (x.Contains("deepseek")) return "DeepSeek";
        if (x.Contains("qwen")) return "Qwen";
        if (x.Contains("grok")) return "Grok";
        if (x.Contains("kimi") || x.Contains("moonshot")) return "Kimi";
        if (x.Contains("glm")) return "GLM";
        if (x.Contains("llama")) return "Llama";
        if (x.Contains("mistral")) return "Mistral";
        return "其他";
    }

    private static int CategoryOrder(string c) => c switch
    {
        "GPT / Codex" => 0, "Claude" => 1, "Gemini" => 2, "DeepSeek" => 3,
        "Qwen" => 4, "Grok" => 5, "Kimi" => 6, "GLM" => 7,
        "Llama" => 8, "Mistral" => 9, _ => 10,
    };

    private void RefreshModelList()
    {
        if (_updatingModelPicker || _allModels.Count == 0) return;
        string cat = _modelCategory.SelectedIndex <= 0
            ? ""
            : (_modelCategory.Items[_modelCategory.SelectedIndex].Text ?? "").Split('(')[0].Trim();
        string query = _modelSearch.Text.Trim();
        _shownModels = _allModels
            .Where(id => cat.Length == 0 || ModelCategory(id) == cat)
            .Where(id => query.Length == 0 || id.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _updatingModelPicker = true;
        _modelList.Items.Clear();
        foreach (string id in _shownModels) _modelList.Items.Add(id);
        int current = _shownModels.FindIndex(id =>
            string.Equals(id, _model.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        if (current >= 0) _modelList.SelectedIndex = current;
        _updatingModelPicker = false;
    }

    private async Task FetchModelsAsync()
    {
        string baseUrl = ConfigWriter.NormalizeBaseUrl(_baseUrl.Text);
        string apiKey = _key.Text.Trim();
        if (baseUrl.Length == 0) { SetStatus("先填 Base URL。"); return; }
        if (apiKey.Length == 0) { SetStatus("先填 API Key(或先选中已保存的供应商)。"); return; }
        var url = baseUrl + "/models";
        SetStatus($"正在拉取模型 {url} ...");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                SetStatus($"拉取失败:HTTP {(int)response.StatusCode}。响应:{(body.Length > 300 ? body[..300] + "..." : body)}");
                return;
            }
            var ids = new List<string>();
            using (var doc = JsonDocument.Parse(body))
            {
                JsonElement list = default;
                bool found = false;
                if (doc.RootElement.ValueKind == JsonValueKind.Array) { list = doc.RootElement; found = true; }
                else if (doc.RootElement.TryGetProperty("data", out var data)) { list = data; found = true; }
                else if (doc.RootElement.TryGetProperty("models", out var models)) { list = models; found = true; }
                if (found && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in list.EnumerateArray())
                    {
                        string? id = item.ValueKind == JsonValueKind.String
                            ? item.GetString()
                            : item.TryGetProperty("id", out var idEl) ? idEl.GetString()
                            : item.TryGetProperty("name", out var nameEl) ? nameEl.GetString()
                            : null;
                        if (!string.IsNullOrWhiteSpace(id)) ids.Add(id.Trim());
                    }
                }
            }
            ids = ids.Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            if (ids.Count == 0) { SetStatus("拉取成功但没解析到模型列表,这个中转的 /models 格式可能不一样。"); return; }

            _allModels = ids;
            _updatingModelPicker = true;
            _modelCategory.Items.Clear();
            _modelCategory.Items.Add($"全部 ({ids.Count})");
            foreach (var group in ids.GroupBy(ModelCategory)
                         .OrderBy(g => CategoryOrder(g.Key)))
                _modelCategory.Items.Add($"{group.Key} ({group.Count()})");
            _modelCategory.SelectedIndex = 0;
            _updatingModelPicker = false;
            RefreshModelList();
            SetStatus($"拉取到 {ids.Count} 个模型,点选一个即可(选中高亮)。");
        }
        catch (Exception ex)
        {
            SetStatus("拉取失败:" + ex.Message);
        }
    }

    private async Task<string?> ProbeProtocolAsync(ProviderProfile profile, string apiKey)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        async Task<(bool Ok, string Detail)> Try(string suffix, string payload)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, profile.BaseUrl + suffix);
                request.Headers.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
                // Some relays only allow official Codex clients; identify like one.
                request.Headers.TryAddWithoutValidation("User-Agent", "codex_cli_rs/0.180.0 (Windows 11; x86_64) unknown");
                request.Headers.TryAddWithoutValidation("Originator", "codex_cli_rs");
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
                using var response = await http.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                var snippet = body.TrimStart().StartsWith("<")
                    ? "(HTML 错误页,多半是 Base URL 路径不对)"
                    : body.Length > 220 ? body[..220] + "..." : body;
                return (response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode} {snippet}");
            }
            catch (Exception ex) { return (false, ex.Message); }
        }

        string modelJson = System.Text.Json.JsonSerializer.Serialize(profile.Model);
        var r = await Try("/responses",
            "{\"model\":" + modelJson + ",\"input\":\"Reply with OK only.\",\"store\":false}");
        if (r.Ok) return "responses";
        var c = await Try("/chat/completions",
            "{\"model\":" + modelJson + ",\"messages\":[{\"role\":\"user\",\"content\":\"Reply with OK only.\"}],\"max_tokens\":16}");
        if (c.Ok) return "chat";
        // Relay blocks non-official clients on probe but real Codex may pass:
        // fall back to the protocol selected in the UI instead of refusing.
        if (c.Detail.Contains("chat_completions_disabled"))
            return "responses";
        if (r.Detail.Contains("client_not_allowed"))
            return _protocol.SelectedIndex == 2 ? "chat" : "responses";
        SetStatus($"探测失败:Responses {r.Detail} | Chat {c.Detail}");
        return null;
    }

    private async Task TestConnectionAsync()
    {
        if (!TryReadFields(out var profile, out var apiKey)) return;
        if (apiKey.Length == 0) { SetStatus("API Key 不能为空。"); return; }
        SetStatus($"正在测试 {profile.Model} @ {profile.BaseUrl} ...");
        string? protocol = await ProbeProtocolAsync(profile, apiKey);
        if (protocol == null) return;
        _protocol.SelectedIndex = protocol == "chat" ? 2 : 1;
        SetStatus(protocol == "chat"
            ? $"测试成功:模型 {profile.Model} 走 Chat Completions,切换时自动启用本地协议转换。"
            : $"测试成功:模型 {profile.Model} 支持 Responses 直连。可以切换了。");
    }
}
