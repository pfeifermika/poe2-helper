using Poe2Helper.Affixes;

namespace Poe2Helper.Assistant;

internal enum AskState { Waiting, Running, Answered, Failed, Stopped }

// Wie weit eine Frage ungefähr ist. Claude meldet das nicht, deshalb zählt die übliche Dauer solcher Fragen.
internal sealed class AskProgress(ItemNotes notes, string kind)
{
    private const string AnswerTool = "StructuredOutput";
    // Bis hier gleichmäßig, danach immer langsamer
    private const double SteadyPart = 0.8;
    private const double LargestPart = 0.95;
    private const double WritingPart = 0.85;

    private DateTime _startedAt;
    private double _usual;
    private bool _isWriting;

    public ItemNotes Notes => notes;
    public AskState State { get; private set; }
    public string Text { get; private set; } = "Wartet";
    public DateTime FinishedAt { get; private set; }

    public bool IsFinished => State is AskState.Answered or AskState.Failed;

    private double Seconds => (DateTime.UtcNow - _startedAt).TotalSeconds;

    // 0 bis 1
    public double Part
    {
        get
        {
            if (State != AskState.Running)
                return IsFinished ? 1 : 0;
            var time = Seconds / _usual;
            var part = time < SteadyPart ? time : SteadyPart + (LargestPart - SteadyPart) * (1 - Math.Exp(-2 * (time - SteadyPart)));
            return _isWriting ? Math.Max(part, WritingPart) : part;
        }
    }

    public void Start()
    {
        _startedAt = DateTime.UtcNow;
        _usual = AskTimes.UsualFor(kind);
        State = AskState.Running;
        Text = "Startet Claude Code";
    }

    public void Step(string tool, string text)
    {
        Text = text;
        _isWriting |= tool == AnswerTool;
    }

    public void Finish()
    {
        AskTimes.Add(kind, Seconds);
        End(AskState.Answered, "Antwort da");
    }

    // Die ganze Meldung steht im Gespräch
    public void Fail(string problem) => End(AskState.Failed, problem.Split('\n')[0].TrimEnd(':', '\r', ' '));

    public void Stop() => End(AskState.Stopped, "Abgebrochen");

    private void End(AskState state, string text)
    {
        State = state;
        Text = text;
        FinishedAt = DateTime.UtcNow;
    }
}
