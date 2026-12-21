using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Poe2Helper.Assistant;

// Ein Claude Code, das zwischen den Fragen weiterläuft. Nach Abbruch oder Absturz startet es neu und nimmt das Gespräch mit.
internal sealed class ClaudeSession(string instructions, string schema) : IDisposable
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromMinutes(4);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Process? _process;
    private string? _model;
    private string? _sessionId;
    private string _errors = "";

    public async Task<T> AskAsync<T>(string question, string? model, Action<string, JsonElement> onTool, CancellationToken token)
    {
        if (_process is { HasExited: false } && _model != model)
            Stop();
        var process = _process is { HasExited: false } running ? running : await StartAsync(model, token);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(AskTimeout);
        try
        {
            var message = new { type = "user", message = new { role = "user", content = question } };
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), limit.Token);
            await process.StandardInput.FlushAsync(limit.Token);
            while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                using var answer = Read(line);
                if (answer is null)
                    continue;
                var root = answer.RootElement;
                var type = Text(root, "type");
                if (type == "assistant" && root.TryGetProperty("message", out var content) && content.TryGetProperty("content", out var parts))
                {
                    foreach (var part in parts.EnumerateArray().Where(part => Text(part, "type") == "tool_use"))
                        onTool(Text(part, "name") ?? "", part.TryGetProperty("input", out var input) ? input.Clone() : default);
                }
                else if (type == "result")
                {
                    _sessionId = Text(root, "session_id") ?? _sessionId;
                    var isError = root.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
                    if (isError || !root.TryGetProperty("structured_output", out var output) || output.ValueKind != JsonValueKind.Object)
                        throw new ClaudeException(Text(root, "result") is { Length: > 0 } text ? text : "Claude Code hat keine Antwort geliefert.");
                    return output.Deserialize<T>(Json) ?? throw new ClaudeException("Die Antwort von Claude Code passt nicht.");
                }
            }
            Stop();
            throw new ClaudeException(_errors.Trim() is { Length: > 0 } errors ? errors : "Claude Code wurde beendet.");
        }
        catch (OperationCanceledException)
        {
            Stop();
            if (token.IsCancellationRequested)
                throw;
            throw new ClaudeException("Claude Code hat zu lange gebraucht.");
        }
        catch (IOException)
        {
            Stop();
            throw;
        }
    }

    private async Task<Process> StartAsync(string? model, CancellationToken token)
    {
        Stop();
        var config = Path.Combine(Path.GetTempPath(), "poe2helper-mcp.json");
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                [ClaudeCode.ServerName] = new { command = Environment.ProcessPath, args = new[] { AssistantServer.Argument } },
            },
        }), token);

        List<string> arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--mcp-config", config, "--strict-mcp-config",
            "--tools", "", "--allowedTools", $"mcp__{ClaudeCode.ServerName}__*",
            "--append-system-prompt", instructions, "--json-schema", schema,
        ];
        if (_sessionId is not null)
            arguments.AddRange(["--resume", _sessionId]);
        if (model is not null)
            arguments.AddRange(["--model", model]);

        var process = ClaudeCode.Start(arguments);
        process.StandardInput.NewLine = "\n";
        _errors = "";
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } line)
                _errors = (_errors + "\n" + line)[^Math.Min(_errors.Length + line.Length + 1, 2000)..];
        };
        process.BeginErrorReadLine();
        _process = process;
        _model = model;
        return process;
    }

    // Das Gespräch bleibt, die nächste Frage startet Claude Code neu
    public void Stop()
    {
        if (_process is not { } process)
            return;
        _process = null;
        try
        {
            if (!process.HasExited)
                process.Kill(true);
        }
        catch (InvalidOperationException)
        {
        }
        process.Dispose();
    }

    private static JsonDocument? Read(string line)
    {
        try
        {
            return JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public void Dispose() => Stop();
}
