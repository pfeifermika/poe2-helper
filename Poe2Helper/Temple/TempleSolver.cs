using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Poe2Helper.Temple;

internal sealed class TempleException(string message) : Exception(message);

// Rechnet mit dem Temple Solver (web/solver) in einem unsichtbaren Browser. Ins Internet kommt die Seite nicht.
internal sealed class TempleSolver : IDisposable
{
    private const string Address = "https://tempel.invalid/";
    private const string ShotPath = "shot";
    private const int ReadyId = 0;
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(20);
    private static readonly string DataFolder = Path.Combine(Path.GetTempPath(), "poe2helper-tempel");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Reply(int Id, JsonElement Answer, string? Error);

    private sealed record LayoutReply(string? Layout);

    private static bool _hasLoader;

    private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _waiting = [];
    private Task<CoreWebView2Controller>? _start;
    private byte[] _shot = [];
    private int _lastId = ReadyId;

    public IReadOnlyList<TempleRoom> Rooms { get; private set; } = [];

    // Der Browser braucht beim ersten Mal einen Moment
    public void Prepare() => _start ??= StartAsync();

    public async Task<TemplePlan> ReadAsync(Bitmap image, TempleRequest request)
    {
        _shot = ScreenCapture.GetPixels(image);
        try
        {
            return await AskAsync<TemplePlan>(request with { Action = "read", Width = image.Width, Height = image.Height });
        }
        finally
        {
            _shot = [];
        }
    }

    // Rechnet mit dem zuletzt gelesenen Bild
    public Task<TemplePlan> PlanAsync(TempleRequest request) => AskAsync<TemplePlan>(request with { Action = "plan" });

    // Der Layout-Code aus einem Text, null wenn keiner drinsteht
    public async Task<string?> FindLayoutAsync(string text) =>
        (await AskAsync<LayoutReply>(new TempleRequest("layout") { Text = text })).Layout;

    private async Task<T> AskAsync<T>(TempleRequest request)
    {
        Prepare();
        var start = _start!;
        try
        {
            var controller = await start;
            var id = ++_lastId;
            var answer = Expect(id);
            controller.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(request with { Id = id }, Json));
            return (await answer).Deserialize<T>(Json)!;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            _start = null;
            throw new TempleException("WebView2 fehlt in Windows");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write(e);
            if (_start == start)
                Stop();
            throw new TempleException("Tempel lässt sich gerade nicht berechnen");
        }
    }

    private async Task<CoreWebView2Controller> StartAsync()
    {
        // In einer einzelnen Datei findet WebView2 seinen Loader nicht von selbst
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "WebView2Loader.dll")))
            UseLoader(AppContext.BaseDirectory);
        var environment = await CoreWebView2Environment.CreateAsync(null, DataFolder);
        var controller = await environment.CreateCoreWebView2ControllerAsync(HWND_MESSAGE);
        var core = controller.CoreWebView2;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => e.Response = CreateResponse(environment, e.Request.Uri);
        core.WebMessageReceived += (_, e) => Receive(e.WebMessageAsJson);
        core.ProcessFailed += (_, _) => Stop(new InvalidOperationException("Browser abgestürzt"));
        var ready = Expect(ReadyId);
        core.Navigate(Address + "index.html");
        try
        {
            Rooms = (await ready).Deserialize<List<TempleRoom>>(Json)!;
        }
        catch
        {
            controller.Close();
            throw;
        }
        return controller;
    }

    private static void UseLoader(string folder)
    {
        if (_hasLoader)
            return;
        _hasLoader = true;
        CoreWebView2Environment.SetLoaderDllFolderPath(folder);
    }

    private async Task<JsonElement> Expect(int id)
    {
        var waiting = _waiting[id] = new TaskCompletionSource<JsonElement>();
        try
        {
            return await waiting.Task.WaitAsync(MostTime);
        }
        finally
        {
            if (_waiting.GetValueOrDefault(id) == waiting)
                _waiting.Remove(id);
        }
    }

    private void Receive(string message)
    {
        var reply = JsonSerializer.Deserialize<Reply>(message, Json)!;
        if (!_waiting.TryGetValue(reply.Id, out var waiting))
            return;
        if (reply.Error is { } error)
            waiting.TrySetException(new InvalidOperationException(error));
        else
            waiting.TrySetResult(reply.Answer);
    }

    // Alles, was nicht aus der App kommt, gibt es nicht
    private CoreWebView2WebResourceResponse CreateResponse(CoreWebView2Environment environment, string address)
    {
        var path = address.StartsWith(Address, StringComparison.Ordinal) ? new Uri(address).AbsolutePath.TrimStart('/') : "";
        var content = path == ShotPath
            ? new MemoryStream(_shot)
            : typeof(TempleSolver).Assembly.GetManifestResourceStream("temple/" + path.Replace('/', '\\'));
        if (content is null)
            return environment.CreateWebResourceResponse(new MemoryStream(), 404, "Not Found", "");
        var type = Path.GetExtension(path) switch
        {
            ".html" => "text/html",
            ".mjs" => "text/javascript",
            ".webp" => "image/webp",
            _ => "application/octet-stream",
        };
        return environment.CreateWebResourceResponse(content, 200, "OK", $"Content-Type: {type}");
    }

    // Wer noch auf eine Antwort wartet, bekommt eine OperationCanceledException
    public void Stop() => Stop(new OperationCanceledException());

    private void Stop(Exception reason)
    {
        if (_start is not { } start)
            return;
        _start = null;
        foreach (var waiting in _waiting.Values.ToList())
            waiting.TrySetException(reason);
        CloseAsync(start);
    }

    private static async void CloseAsync(Task<CoreWebView2Controller> start)
    {
        try
        {
            (await start).Close();
        }
        catch (Exception)
        {
            // Nie gestartet oder schon weg
        }
    }

    public void Dispose() => Stop();
}
