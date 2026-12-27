namespace Poe2Helper.Assistant;

// Merkt sich je Art der Frage, wie lange die letzten gedauert haben
internal static class AskTimes
{
    public const string Question = "Frage";
    public const string General = "Allgemein";

    private const string FileName = "claude-dauer.json";
    private const int MostTimes = 5;
    // Nach früheren Messungen geschätzt, gilt bis zur ersten Antwort
    private const double QuestionSeconds = 10;
    private const double PlanSeconds = 25;

    private static readonly Dictionary<string, List<double>> Times = Storage.Load<Dictionary<string, List<double>>>(FileName) ?? [];

    public static double UsualFor(string kind) => Times.GetValueOrDefault(kind) is { Count: > 0 } times
        ? times.Order().ElementAt(times.Count / 2)
        : kind == Question ? QuestionSeconds : PlanSeconds;

    public static void Add(string kind, double seconds)
    {
        if (!Times.TryGetValue(kind, out var times))
            Times[kind] = times = [];
        times.Add(seconds);
        if (times.Count > MostTimes)
            times.RemoveAt(0);
        Storage.Save(FileName, Times);
    }
}
