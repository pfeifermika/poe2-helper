using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Poe2Helper.Assistant;

// Jede Sitzung hat ihr eigenes Claude Code, ihren eigenen Server und ihre eigenen Dateien.
// Ein Claude Code, das zwischen den Fragen weiterläuft. Nach Abbruch oder Absturz startet es neu und nimmt das Gespräch mit.
// isGeneral: ohne eigenes Item, dafür mit allen Werkzeugen und dem Web
internal sealed class ClaudeSession(string instructions, string schema, string? sessionId = null, bool isGeneral = false) : IDisposable
{
    private const string FolderPrefix = "poe2helper-";
    private const string WebTools = "WebSearch,WebFetch";
    private const string NoAnswer = "Claude hat keine lesbare Antwort geliefert.";
    private const string Overloaded = "Claude ist gerade überlastet. Versuch es gleich nochmal.";
    private static readonly TimeSpan AskTimeout = TimeSpan.FromMinutes(4);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), FolderPrefix + Guid.NewGuid().ToString("N"));
    private Process? _process;
    private string? _model;
    private string? _sessionId = sessionId;
    private string _errors = "";

    public string? SessionId => _sessionId;

    // item: der Stand des Items, mit dem Claude diese Frage beantwortet
    public async Task<T> AskAsync<T>(string question, LastItem? item, string? model, Action<string, JsonElement> onTool, CancellationToken token)
    {
        if (_process is { HasExited: false } && _model != model)
            Stop();
        var process = _process is { HasExited: false } running ? running : await StartAsync(model, token);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(AskTimeout);
        try
        {
            item?.SaveTo(ItemFile);
            var message = new { type = "user", message = new { role = "user", content = question } };
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), limit.Token);
            await process.StandardInput.FlushAsync(limit.Token);
            string? problem = null;
            while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                using var answer = Read(line);
                if (answer is null)
                    continue;
                var root = answer.RootElement;
                var type = Text(root, "type");
                if (type == "assistant" && root.TryGetProperty("message", out var content) && content.TryGetProperty("content", out var parts))
                {
                    problem = Text(root, "error");
                    foreach (var part in parts.EnumerateArray().Where(part => Text(part, "type") == "tool_use"))
                        onTool(Text(part, "name") ?? "", part.TryGetProperty("input", out var input) ? input.Clone() : default);
                }
                else if (type == "result")
                {
                    // Claude Code löscht alte Gespräche nach einiger Zeit
                    if (_sessionId is not null && line.Contains("No conversation found"))
                    {
                        Stop();
                        _sessionId = null;
                        return await AskAsync<T>(question, item, model, onTool, token);
                    }
                    _sessionId = Text(root, "session_id") ?? _sessionId;
                    var isError = root.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
                    if (isError)
                    {
                        var hasReached = root.TryGetProperty("api_error_status", out var status) && status.ValueKind == JsonValueKind.Number;
                        throw Explain(problem, Text(root, "result"), hasReached);
                    }
                    if (!root.TryGetProperty("structured_output", out var output) || output.ValueKind != JsonValueKind.Object)
                        throw new ClaudeException(Text(root, "result") is { Length: > 0 } text ? text : NoAnswer);
                    return output.Deserialize<T>(Json) ?? throw new ClaudeException(NoAnswer);
                }
            }
            throw End();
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
            throw End();
        }
        catch (ClaudeException e) when (e.NeedsLogin)
        {
            // Damit die nächste Frage die neue Anmeldung nimmt
            Stop();
            throw;
        }
    }

    // Der Text von Claude Code bleibt dabei, wo er mehr sagt, z. B. wann ein Limit endet
    private static ClaudeException Explain(string? problem, string? text, bool hasReached) => problem switch
    {
        "authentication_failed" => new("Claude Code ist nicht mehr angemeldet.", true),
        "model_not_found" => new("Dieses Modell ist für dich nicht verfügbar. Wähl in den Einstellungen ein anderes."),
        "server_error" when !hasReached => new("Keine Verbindung zu Claude. Prüf dein Internet."),
        "server_error" => new(Overloaded),
        "rate_limit" when text?.Contains("not your usage limit") == true => new(Overloaded),
        "rate_limit" => new($"Dein Claude-Limit ist erreicht.\n{text?.Replace(" · ", ", ")}"),
        _ => new(string.IsNullOrWhiteSpace(text) ? NoAnswer : $"Claude Code meldet einen Fehler:\n{text}"),
    };

    private ClaudeException End()
    {
        Stop();
        if (_errors.Contains("unknown option"))
            return new ClaudeException("Claude Code ist zu alt. Gib in einem Terminal „claude update“ ein.");
        return new ClaudeException($"Claude Code wurde unerwartet beendet.\n{_errors.Trim().Split('\n')[^1]}".Trim());
    }

    private string ItemFile => Path.Combine(_folder, "item.json");

    private async Task<Process> StartAsync(string? model, CancellationToken token)
    {
        Stop();
        Directory.CreateDirectory(_folder);
        var config = Path.Combine(_folder, "mcp.json");
        string[] server = isGeneral ? [AssistantServer.Argument] : [AssistantServer.Argument, ItemFile];
        await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                [ClaudeCode.ServerName] = new { command = Environment.ProcessPath, args = server },
            },
        }), token);

        // Eigener Prompt statt dem fürs Programmieren, als Datei, weil er für die Befehlszeile lang ist
        var prompt = Path.Combine(_folder, "prompt.md");
        await File.WriteAllTextAsync(prompt, instructions, token);

        List<string> arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--mcp-config", config, "--strict-mcp-config",
            "--tools", isGeneral ? WebTools : "",
            "--allowedTools", $"mcp__{ClaudeCode.ServerName}__*{(isGeneral ? $",{WebTools}" : "")}",
            "--system-prompt-file", prompt, "--json-schema", schema,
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
        if (_process is { } process)
        {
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
        Delete(_folder);
    }

    // Reste einer abgestürzten App. Erst nach einem Tag, falls doch noch eine andere läuft.
    public static void DeleteLeftovers()
    {
        if (!Directory.Exists(Path.GetTempPath()))
            return;
        foreach (var folder in Directory.GetDirectories(Path.GetTempPath(), FolderPrefix + "*"))
        {
            if (Guid.TryParseExact(Path.GetFileName(folder)[FolderPrefix.Length..], "N", out _)
                && Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1))
                Delete(folder);
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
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
