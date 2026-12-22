using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Poe2Helper.Assistant;

internal enum ClaudeState { Missing, LoggedOut, Ready }

internal sealed class ClaudeException(string message, bool needsLogin = false) : Exception(message)
{
    public bool NeedsLogin => needsLogin;
}

// Das installierte Claude Code des Nutzers, mit seiner eigenen Anmeldung
internal static class ClaudeCode
{
    public const string InstallUrl = "https://code.claude.com/docs/en/setup";

    public const string ServerName = "poe2-helper";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record AuthStatus(bool LoggedIn);

    public static string? Find()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(Path.Combine(home, ".local", "bin"));
        return folders.SelectMany(folder => new[] { "claude.exe", "claude.cmd" }.Select(name => Path.Combine(folder.Trim(), name)))
            .FirstOrDefault(File.Exists);
    }

    public static async Task<ClaudeState> GetStateAsync(CancellationToken token = default)
    {
        if (Find() is null)
            return ClaudeState.Missing;
        var (code, output) = await RunAsync(["auth", "status", "--json"], null, TimeSpan.FromSeconds(30), token);
        return code == 0 && Read<AuthStatus>(output) is { LoggedIn: true } ? ClaudeState.Ready : ClaudeState.LoggedOut;
    }

    // Eigenes Fenster, weil die Anmeldung den Browser öffnet und eine Eingabe brauchen kann
    public static void Login()
    {
        if (Find() is { } claude)
            Process.Start(new ProcessStartInfo(claude, "auth login") { UseShellExecute = true });
    }

    public static async Task<bool> IsRegisteredAsync() =>
        Find() is not null && (await RunAsync(["mcp", "get", ServerName], null, TimeSpan.FromSeconds(30))).Code == 0;

    public static async Task SetRegisteredAsync(bool isOn)
    {
        await RunAsync(["mcp", "remove", ServerName, "--scope", "user"], null, TimeSpan.FromSeconds(30));
        if (isOn)
            await RunAsync(["mcp", "add", ServerName, "--scope", "user", "--", Environment.ProcessPath!, AssistantServer.Argument],
                null, TimeSpan.FromSeconds(30));
    }

    public static Process Start(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Find() ?? throw new ClaudeException("Claude Code ist nicht installiert."))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        // Die CLAUDE.md des Nutzers hat mit dem Crafting nichts zu tun
        start.Environment["CLAUDE_CODE_DISABLE_CLAUDE_MDS"] = "1";
        // Ohne Internet kommt der Fehler so nach einer halben Minute statt nach drei
        start.Environment["CLAUDE_CODE_MAX_RETRIES"] = "6";
        return Process.Start(start)!;
    }

    private static async Task<(int Code, string Output)> RunAsync(
        IEnumerable<string> arguments, string? input, TimeSpan timeout, CancellationToken token = default)
    {
        using var process = Start(arguments);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            if (input is not null)
                await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            _ = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return (process.ExitCode, await output);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            if (token.IsCancellationRequested)
                throw;
            throw new ClaudeException("Claude Code hat zu lange gebraucht.");
        }
    }

    private static T? Read<T>(string text) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
