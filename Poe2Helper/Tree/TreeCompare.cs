namespace Poe2Helper.Tree;

internal enum PointState { Free, Same, Missing, Extra }

// Unterschied zwischen dem geskillten Stand und einem Build.
internal sealed class TreeCompare
{
    // So nah beieinander zählen Punkte als eine Stelle, im Maß des Baums
    private const double PlaceDistance = 1100;

    private readonly PointState[] _states;
    private readonly Dictionary<int, int> _sets = [];

    public SkillTree Tree { get; }

    // Im Uhrzeigersinn um die Mitte, damit beim Umskillen keine Stelle den Platz wechselt. Ascendancy zuletzt.
    public IReadOnlyList<IReadOnlyList<int>> Places { get; }

    public TreeCompare(SkillTree tree, IReadOnlyDictionary<int, int> current, IReadOnlyDictionary<int, int> target)
    {
        Tree = tree;
        _states = new PointState[tree.Points.Count];
        foreach (var (point, set) in current)
        {
            _states[point] = target.ContainsKey(point) ? PointState.Same : PointState.Extra;
            _sets[point] = set;
        }
        foreach (var (point, set) in target)
        {
            if (current.ContainsKey(point))
                continue;
            _states[point] = PointState.Missing;
            _sets[point] = set;
        }
        Places = FindPlaces();
    }

    public PointState this[int point] => _states[point];

    // 0 heißt beide oder unbekannt
    public int SetOf(int point) => _sets.GetValueOrDefault(point);

    public bool IsDifferent(int point) => _states[point] is PointState.Missing or PointState.Extra;

    private List<IReadOnlyList<int>> FindPlaces()
    {
        var left = Enumerable.Range(0, _states.Length).Where(IsDifferent).ToHashSet();
        var places = new List<IReadOnlyList<int>>();
        while (left.Count > 0)
        {
            var place = new List<int> { left.First() };
            left.Remove(place[0]);
            for (var i = 0; i < place.Count; i++)
            {
                var near = left.Where(other => IsNear(place[i], other)).ToList();
                left.ExceptWith(near);
                place.AddRange(near);
            }
            places.Add(place);
        }
        return places.OrderBy(place => Tree.Points[place[0]].IsAscendancy).ThenBy(AngleOf).ToList();
    }

    private bool IsNear(int first, int second)
    {
        var (a, b) = (Tree.Points[first], Tree.Points[second]);
        return a.IsAscendancy == b.IsAscendancy
            && (Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) < PlaceDistance * PlaceDistance || Tree.NeighborsOf(first).Contains(second));
    }

    private double AngleOf(IReadOnlyList<int> place) =>
        Math.Atan2(place.Average(point => Tree.Points[point].Y), place.Average(point => Tree.Points[point].X));
}
