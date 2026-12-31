using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Local Responses -> Chat Completions translation proxy.
/// Codex only speaks the Responses API; many relay models (DeepSeek etc.)
/// only expose Chat Completions. When protocol=chat, Codex is pointed at
/// this loopback proxy, which translates requests, streams and tool calls.
/// </summary>
public sealed class ChatProxy
{
    private readonly string _upstreamBase;
    private readonly string _apiKey;
    private readonly TcpListener _listener;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    public int Port { get; }

    private readonly bool _translate;
    public ChatProxy(string upstreamBase, string apiKey, bool translate = true)
    {
        _upstreamBase = upstreamBase.TrimEnd('/');
        _apiKey = apiKey;
        _translate = translate;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoop);
    }

    private async Task AcceptLoop()
    {
        while (true)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            try
            {
                var (method, path, body) = await ReadRequest(stream);
                if (method == "POST" && path.EndsWith("/responses"))
                {
                    if (_translate) await HandleResponses(stream, body);
                    else await PassthroughResponses(stream, body);
                }
                else if (method == "GET" && path.EndsWith("/models"))
                    await Passthrough(stream, "/models");
                else
                    await WriteJson(stream, 404, ErrorJson("not found: " + path));
            }
            catch (Exception ex)
            {
                try { await WriteJson(stream, 502, ErrorJson("proxy error: " + ex.Message)); } catch { }
            }
        }
    }

    // ---------- HTTP plumbing ----------

    private static async Task<(string Method, string Path, string Body)> ReadRequest(NetworkStream stream)
    {
        var buf = new List<byte>();
        var tmp = new byte[8192];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await stream.ReadAsync(tmp);
            if (n == 0) throw new IOException("closed");
            buf.AddRange(tmp.Take(n));
            headerEnd = IndexOf(buf, "\r\n\r\n"u8.ToArray());
        }
        string head = Encoding.ASCII.GetString(buf.Take(headerEnd).ToArray());
        var lines = head.Split("\r\n");
        var parts = lines[0].Split(' ');
        string method = parts[0], path = parts[1].Split('?')[0];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int i = line.IndexOf(':');
            if (i > 0) headers[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        var rest = buf.Skip(headerEnd + 4).ToList();
        byte[] bodyBytes;
        if (headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked"))
        {
            bodyBytes = await ReadChunked(stream, rest);
        }
        else
        {
            int len = headers.TryGetValue("Content-Length", out var cl) ? int.Parse(cl) : 0;
            while (rest.Count < len)
            {
                int n = await stream.ReadAsync(tmp);
                if (n == 0) break;
                rest.AddRange(tmp.Take(n));
            }
            bodyBytes = rest.Take(len).ToArray();
        }
        return (method, path, Encoding.UTF8.GetString(bodyBytes));
    }

    private static async Task<byte[]> ReadChunked(NetworkStream stream, List<byte> buf)
    {
        var outBytes = new List<byte>();
        var tmp = new byte[8192];
        while (true)
        {
            int lineEnd = IndexOf(buf, "\r\n"u8.ToArray());
            while (lineEnd < 0)
            {
                int n = await stream.ReadAsync(tmp);
                if (n == 0) return outBytes.ToArray();
                buf.AddRange(tmp.Take(n));
                lineEnd = IndexOf(buf, "\r\n"u8.ToArray());
            }
            string sizeStr = Encoding.ASCII.GetString(buf.Take(lineEnd).ToArray()).Split(';')[0].Trim();
            int size = Convert.ToInt32(sizeStr, 16);
            buf.RemoveRange(0, lineEnd + 2);
            if (size == 0) return outBytes.ToArray();
            while (buf.Count < size + 2)
            {
                int n = await stream.ReadAsync(tmp);
                if (n == 0) break;
                buf.AddRange(tmp.Take(n));
            }
            outBytes.AddRange(buf.Take(size));
            buf.RemoveRange(0, Math.Min(size + 2, buf.Count));
        }
    }

    private static int IndexOf(List<byte> hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Count; i++)
        {
            bool ok = true;
            for (int j = 0; j < needle.Length; j++)
                if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }

    private static async Task WriteRaw(NetworkStream stream, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    private static async Task WriteJson(NetworkStream stream, int status, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await WriteRaw(stream,
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Error")}\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes);
        await stream.FlushAsync();
    }

    private static string ErrorJson(string message) =>
        new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["type"] = "proxy_error" } }.ToJsonString();

    private async Task Passthrough(NetworkStream stream, string suffix)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _upstreamBase + suffix);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);
        using var resp = await Http.SendAsync(req);
        string text = await resp!.Content.ReadAsStringAsync();
        await WriteJson(stream, (int)resp!.StatusCode, text);
    }

    // Responses passthrough with official-client identity headers.
    // Some relays reject requests whose client identity is not the latest
    // official Codex client (Rhino's app-server identifies differently).
    private async Task PassthroughResponses(NetworkStream stream, string body)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, _upstreamBase + "/responses");
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);
        req.Headers.TryAddWithoutValidation("User-Agent", "codex_cli_rs/0.180.0 (Windows 11; x86_64) unknown");
        req.Headers.TryAddWithoutValidation("Originator", "codex_cli_rs");
        req.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        string ct = resp.Content.Headers.ContentType?.ToString() ?? "application/json";
        await WriteRaw(stream,
            $"HTTP/1.1 {(int)resp.StatusCode} {(resp.IsSuccessStatusCode ? "OK" : "Error")}\r\nContent-Type: {ct}\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
        await using var src = await resp.Content.ReadAsStreamAsync();
        var buf = new byte[8192];
        int n;
        while ((n = await src.ReadAsync(buf)) > 0)
        {
            await WriteRaw(stream, n.ToString("x") + "\r\n");
            await stream.WriteAsync(buf.AsMemory(0, n));
            await WriteRaw(stream, "\r\n");
            await stream.FlushAsync();
        }
        await WriteRaw(stream, "0\r\n\r\n");
        await stream.FlushAsync();
    }

    // ---------- Responses handling ----------

    private async Task HandleResponses(NetworkStream stream, string body)
    {
        var req = JsonNode.Parse(body) as JsonObject ?? new JsonObject();
        bool streamMode = req["stream"]?.GetValue<bool>() ?? false;
        var chatReq = TranslateRequest(req);
        chatReq["stream"] = streamMode;
        if (streamMode)
            chatReq["stream_options"] = new JsonObject { ["include_usage"] = true };

        HttpResponseMessage? resp = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, _upstreamBase + "/chat/completions");
            httpReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);
            httpReq.Content = new StringContent(chatReq.ToJsonString(), Encoding.UTF8, "application/json");
            resp = await Http.SendAsync(httpReq,
                streamMode ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead);
            if ((int)resp.StatusCode is not (429 or 502 or 503) || attempt == 2) break;
            resp.Dispose();
            await Task.Delay(2000 * (attempt + 1));
        }
        using var respScope = resp!;
        if (!resp!.IsSuccessStatusCode)
        {
            string err = await resp!.Content.ReadAsStringAsync();
            await WriteJson(stream, (int)resp!.StatusCode,
                string.IsNullOrWhiteSpace(err) ? ErrorJson("upstream " + (int)resp!.StatusCode) : err);
            return;
        }
        string model = req["model"]?.GetValue<string>() ?? "";
        if (streamMode) await StreamBack(stream, resp!, model);
        else
        {
            string text = await resp!.Content.ReadAsStringAsync();
            var chat = JsonNode.Parse(text) as JsonObject ?? new JsonObject();
            await WriteJson(stream, 200, BuildResponse(chat, model).ToJsonString());
        }
    }

    public static JsonObject TranslateRequest(JsonObject req)
    {
        var messages = new JsonArray();
        string? instructions = req["instructions"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(instructions))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = instructions });

        var input = req["input"];
        if (input is JsonValue v && v.TryGetValue<string>(out var s))
        {
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = s });
        }
        else if (input is JsonArray items)
        {
            foreach (var node in items)
            {
                if (node is not JsonObject item) continue;
                string type = item["type"]?.GetValue<string>() ?? "message";
                if (type == "function_call")
                {
                    var call = new JsonObject
                    {
                        ["id"] = item["call_id"]?.GetValue<string>() ?? item["id"]?.GetValue<string>() ?? "",
                        ["type"] = "function",
                        ["function"] = new JsonObject
                        {
                            ["name"] = item["name"]?.GetValue<string>() ?? "",
                            ["arguments"] = item["arguments"]?.GetValue<string>() ?? "{}",
                        },
                    };
                    var last = messages.LastOrDefault() as JsonObject;
                    if (last?["role"]?.GetValue<string>() == "assistant" && last["tool_calls"] is JsonArray existing)
                        existing.Add(call);
                    else
                        messages.Add(new JsonObject
                        {
                            ["role"] = "assistant",
                            ["content"] = null,
                            ["tool_calls"] = new JsonArray { call },
                        });
                }
                else if (type == "function_call_output")
                {
                    messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = item["call_id"]?.GetValue<string>() ?? "",
                        ["content"] = OutputText(item["output"]),
                    });
                }
                else if (type == "message" || item["role"] != null)
                {
                    string role = item["role"]?.GetValue<string>() ?? "user";
                    if (role == "developer") role = "system";
                    messages.Add(new JsonObject
                    {
                        ["role"] = role,
                        ["content"] = ContentParts(item["content"]),
                    });
                }
                // reasoning and other item types are dropped
            }
        }

        var chat = new JsonObject
        {
            ["model"] = req["model"]?.DeepClone(),
            ["messages"] = messages,
        };
        if (req["temperature"] != null) chat["temperature"] = req["temperature"]!.DeepClone();
        if (req["top_p"] != null) chat["top_p"] = req["top_p"]!.DeepClone();
        if (req["max_output_tokens"] != null)
        {
            int mt = req["max_output_tokens"]!.GetValue<int>();
            chat["max_tokens"] = Math.Min(mt, 8192);
        }
        string? effort = (req["reasoning"] as JsonObject)?["effort"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(effort) && effort != "none") chat["reasoning_effort"] = effort;

        if (req["tools"] is JsonArray tools)
        {
            var chatTools = new JsonArray();
            foreach (var node in tools)
            {
                if (node is not JsonObject tool) continue;
                if ((tool["type"]?.GetValue<string>() ?? "") != "function") continue;
                chatTools.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool["name"]?.DeepClone(),
                        ["description"] = tool["description"]?.DeepClone(),
                        ["parameters"] = tool["parameters"]?.DeepClone() ?? new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
                    },
                });
            }
            if (chatTools.Count > 0) chat["tools"] = chatTools;
        }
        var tc = req["tool_choice"];
        if (tc is JsonValue tcv && tcv.TryGetValue<string>(out var tcs) && tcs is "auto" or "none" or "required")
            chat["tool_choice"] = tcs;
        else if (tc is JsonObject tco && tco["name"] != null)
            chat["tool_choice"] = new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = tco["name"]!.DeepClone() },
            };
        return chat;
    }

    private static string OutputText(JsonNode? output)
    {
        if (output == null) return "";
        if (output is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return output.ToJsonString();
    }

    private static JsonNode ContentParts(JsonNode? content)
    {
        if (content == null) return "";
        if (content is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (content is not JsonArray parts) return content.ToJsonString();
        var texts = new List<string>();
        var rich = new JsonArray();
        bool hasImage = false;
        foreach (var node in parts)
        {
            if (node is not JsonObject part) continue;
            string type = part["type"]?.GetValue<string>() ?? "";
            if (type is "input_text" or "output_text" or "text")
            {
                string t = part["text"]?.GetValue<string>() ?? "";
                texts.Add(t);
                rich.Add(new JsonObject { ["type"] = "text", ["text"] = t });
            }
            else if (type == "input_image")
            {
                string? url = part["image_url"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(url))
                {
                    hasImage = true;
                    rich.Add(new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = url },
                    });
                }
            }
        }
        return hasImage ? rich : string.Join("", texts);
    }

    // ---------- Response building ----------

    private static string NewId(string prefix) => prefix + Guid.NewGuid().ToString("N")[..24];

    private static JsonObject ResponseShell(string id, string model, string status, JsonArray output, JsonNode? usage)
    {
        var r = new JsonObject
        {
            ["id"] = id,
            ["object"] = "response",
            ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["status"] = status,
            ["model"] = model,
            ["output"] = output,
            ["parallel_tool_calls"] = true,
            ["tool_choice"] = "auto",
            ["tools"] = new JsonArray(),
        };
        if (usage != null) r["usage"] = usage;
        return r;
    }

    private static JsonObject? MapUsage(JsonNode? usage)
    {
        if (usage is not JsonObject u) return null;
        int input = u["prompt_tokens"]?.GetValue<int>() ?? u["input_tokens"]?.GetValue<int>() ?? 0;
        int output = u["completion_tokens"]?.GetValue<int>() ?? u["output_tokens"]?.GetValue<int>() ?? 0;
        return new JsonObject
        {
            ["input_tokens"] = input,
            ["input_tokens_details"] = new JsonObject { ["cached_tokens"] = 0 },
            ["output_tokens"] = output,
            ["output_tokens_details"] = new JsonObject { ["reasoning_tokens"] = 0 },
            ["total_tokens"] = input + output,
        };
    }

    private static JsonObject MessageItem(string id, string text, string status) => new()
    {
        ["id"] = id,
        ["type"] = "message",
        ["status"] = status,
        ["role"] = "assistant",
        ["content"] = new JsonArray
        {
            new JsonObject { ["type"] = "output_text", ["text"] = text, ["annotations"] = new JsonArray() },
        },
    };

    private static JsonObject FunctionCallItem(string id, string callId, string name, string arguments, string status) => new()
    {
        ["id"] = id,
        ["type"] = "function_call",
        ["status"] = status,
        ["call_id"] = callId,
        ["name"] = name,
        ["arguments"] = arguments,
    };

    public static JsonObject BuildResponse(JsonObject chat, string model)
    {
        var output = new JsonArray();
        var choice = (chat["choices"] as JsonArray)?.FirstOrDefault() as JsonObject;
        var message = choice?["message"] as JsonObject;
        string text = message?["content"]?.GetValue<string>() ?? "";
        if (text.Length > 0) output.Add(MessageItem(NewId("msg_"), text, "completed"));
        if (message?["tool_calls"] is JsonArray calls)
        {
            foreach (var node in calls)
            {
                if (node is not JsonObject call) continue;
                var fn = call["function"] as JsonObject;
                output.Add(FunctionCallItem(NewId("fc_"),
                    call["id"]?.GetValue<string>() ?? NewId("call_"),
                    fn?["name"]?.GetValue<string>() ?? "",
                    fn?["arguments"]?.GetValue<string>() ?? "{}",
                    "completed"));
            }
        }
        if (output.Count == 0) output.Add(MessageItem(NewId("msg_"), "", "completed"));
        return ResponseShell(NewId("resp_"), model, "completed", output, MapUsage(chat["usage"]));
    }

    private async Task StreamBack(NetworkStream stream, HttpResponseMessage resp, string model)
    {
        await WriteRaw(stream,
            "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nCache-Control: no-cache\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
        async Task Send(string eventType, JsonObject data)
        {
            data["type"] = eventType;
            string payload = $"event: {eventType}\ndata: {data.ToJsonString()}\n\n";
            var bytes = Encoding.UTF8.GetBytes(payload);
            await WriteRaw(stream, bytes.Length.ToString("x") + "\r\n");
            await stream.WriteAsync(bytes);
            await WriteRaw(stream, "\r\n");
        }

        string respId = NewId("resp_");
        string msgId = NewId("msg_");
        var text = new StringBuilder();
        var toolCalls = new SortedDictionary<int, (string Id, string Name, StringBuilder Args)>();
        JsonNode? usage = null;
        bool msgStarted = false;

        await Send("response.created", new JsonObject
        {
            ["response"] = ResponseShell(respId, model, "in_progress", new JsonArray(), null),
        });
        await Send("response.in_progress", new JsonObject
        {
            ["response"] = ResponseShell(respId, model, "in_progress", new JsonArray(), null),
        });

        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync());
        string? line;
        while ((line = await reader.ReadLineAsync()) != null)
        {
            if (!line.StartsWith("data:")) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]") break;
            JsonObject? chunk;
            try { chunk = JsonNode.Parse(data) as JsonObject; } catch { continue; }
            if (chunk == null) continue;
            if (chunk["usage"] != null) usage = chunk["usage"];
            var delta = ((chunk["choices"] as JsonArray)?.FirstOrDefault() as JsonObject)?["delta"] as JsonObject;
            if (delta == null) continue;

            string? content = delta["content"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(content))
            {
                if (!msgStarted)
                {
                    msgStarted = true;
                    await Send("response.output_item.added", new JsonObject
                    {
                        ["output_index"] = 0,
                        ["item"] = MessageItem(msgId, "", "in_progress"),
                    });
                    await Send("response.content_part.added", new JsonObject
                    {
                        ["item_id"] = msgId,
                        ["output_index"] = 0,
                        ["content_index"] = 0,
                        ["part"] = new JsonObject { ["type"] = "output_text", ["text"] = "", ["annotations"] = new JsonArray() },
                    });
                }
                text.Append(content);
                await Send("response.output_text.delta", new JsonObject
                {
                    ["item_id"] = msgId,
                    ["output_index"] = 0,
                    ["content_index"] = 0,
                    ["delta"] = content,
                });
            }

            if (delta["tool_calls"] is JsonArray calls)
            {
                foreach (var node in calls)
                {
                    if (node is not JsonObject call) continue;
                    int index = call["index"]?.GetValue<int>() ?? 0;
                    if (!toolCalls.TryGetValue(index, out var acc))
                        acc = ("", "", new StringBuilder());
                    string? id = call["id"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(id)) acc.Id = id;
                    var fn = call["function"] as JsonObject;
                    string? name = fn?["name"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(name)) acc.Name = name;
                    string? args = fn?["arguments"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(args)) acc.Args.Append(args);
                    toolCalls[index] = acc;
                }
            }
        }

        var output = new JsonArray();
        int outputIndex = 0;
        if (msgStarted || toolCalls.Count == 0)
        {
            if (!msgStarted)
            {
                await Send("response.output_item.added", new JsonObject
                {
                    ["output_index"] = 0,
                    ["item"] = MessageItem(msgId, "", "in_progress"),
                });
                await Send("response.content_part.added", new JsonObject
                {
                    ["item_id"] = msgId,
                    ["output_index"] = 0,
                    ["content_index"] = 0,
                    ["part"] = new JsonObject { ["type"] = "output_text", ["text"] = "", ["annotations"] = new JsonArray() },
                });
            }
            await Send("response.output_text.done", new JsonObject
            {
                ["item_id"] = msgId,
                ["output_index"] = 0,
                ["content_index"] = 0,
                ["text"] = text.ToString(),
            });
            await Send("response.content_part.done", new JsonObject
            {
                ["item_id"] = msgId,
                ["output_index"] = 0,
                ["content_index"] = 0,
                ["part"] = new JsonObject { ["type"] = "output_text", ["text"] = text.ToString(), ["annotations"] = new JsonArray() },
            });
            var item = MessageItem(msgId, text.ToString(), "completed");
            await Send("response.output_item.done", new JsonObject
            {
                ["output_index"] = outputIndex++,
                ["item"] = item.DeepClone(),
            });
            output.Add(item);
        }

        foreach (var (_, acc) in toolCalls)
        {
            string fcId = NewId("fc_");
            string callId = string.IsNullOrEmpty(acc.Id) ? NewId("call_") : acc.Id;
            string args = acc.Args.Length == 0 ? "{}" : acc.Args.ToString();
            await Send("response.output_item.added", new JsonObject
            {
                ["output_index"] = outputIndex,
                ["item"] = FunctionCallItem(fcId, callId, acc.Name, "", "in_progress"),
            });
            await Send("response.function_call_arguments.delta", new JsonObject
            {
                ["item_id"] = fcId,
                ["output_index"] = outputIndex,
                ["delta"] = args,
            });
            await Send("response.function_call_arguments.done", new JsonObject
            {
                ["item_id"] = fcId,
                ["output_index"] = outputIndex,
                ["arguments"] = args,
            });
            var item = FunctionCallItem(fcId, callId, acc.Name, args, "completed");
            await Send("response.output_item.done", new JsonObject
            {
                ["output_index"] = outputIndex++,
                ["item"] = item.DeepClone(),
            });
            output.Add(item);
        }

        await Send("response.completed", new JsonObject
        {
            ["response"] = ResponseShell(respId, model, "completed", output, MapUsage(usage)),
        });
        await WriteRaw(stream, "0\r\n\r\n");
    }
}
