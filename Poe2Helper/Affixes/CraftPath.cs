using Poe2Helper.ItemCheck;

namespace Poe2Helper.Affixes;

internal enum StepRepeat { Once, AnyGoal, AllGoals }

internal enum AfterMiss { Next, Restart, Stop }

internal enum PathEnd { Stop, First, Restart }

// Cost: Preis je Benutzung in Exalted. IfMiss gilt, wenn der Schritt kein fehlendes Ziel gebracht hat.
internal sealed record PathStep(OrbChoice Choice, StepRepeat Repeat, AfterMiss IfMiss, double Cost);

// Goals: Mod und schlechtestes Tier, das reicht. Needed: wie viele davon reichen. MayGo: was vom Start weg darf.
internal sealed record PathPlan(
    AffixItem Start, IReadOnlyList<PathStep> Steps, PathEnd AtEnd, IReadOnlyDictionary<string, int> Goals, int Needed,
    Func<ItemAffix, bool> MayGo, double StartCost);

// Alle Werte gelten für den ganzen Weg, mit allen Neuanfängen. Costs gibt es auch für die Fälle, die nicht klappen.
// Tries: wie viele Start-Items. Runs: Stichproben, null heißt genau gerechnet. CutOff: Anteil, der zu keinem Ende kam.
internal sealed record PathResult(
    double Chance, double Lost, double Tries, double AverageCost, IReadOnlyList<double> Uses, PathCosts Costs, double CutOff,
    int? Runs = null, double ChanceError = 0, double CostError = 0);

// Spielt einen Weg aus mehreren Schritten durch: genau, solange es wenige Fälle sind, sonst als Stichprobe mit festem Startwert.
// Die Mods, Gewichte und Mindestlevel kommen aus AffixOdds, die Regeln je Orb sind dieselben wie dort.
internal sealed class CraftPath
{
    public const int MostAffixes = 8;
    public const int MostUses = 5_000;
    private const int MostLayers = 20_000;
    private const int Batches = 20;
    private const int ManyMisses = 60;
    private const double Rest = 1e-9;
    private const double Tiny = 1e-9;
    private const int NoGoal = -1;
    // In 95 % der Fälle liegt der echte Wert innerhalb des genannten Fehlers
    private const double Confidence = 1.96;

    private enum Ending { None, Success, Stop, Restart, CutOff }

    private sealed record Token(
        int Kind, int Goal, int? Level, bool IsFractured, bool IsDesecrated, bool IsCrafted, bool IsMark, bool MustStay, bool IsWanted,
        int[] Blocks, int[] Slots, IReadOnlyList<string> Groups)
    {
        // Vom Reforging Bench, IsBlood: aus einem Bloodvial
        public bool IsReforged { get; init; }
        public bool IsBlood { get; init; }

        // Als Bits: welche Schritte ihn wegnehmen können, und welche Ziele nicht kommen, solange er da ist
        public long Removers { get; init; }
        public int Excludes { get; init; }
    }

    // Woraus ein Schritt zieht: je Seite die Tokens mit aufsummierten Gewichten
    private sealed class Pool
    {
        public required int[][] Tokens { get; init; }
        public required double[][] Weights { get; init; }
        public required double[][] Sums { get; init; }

        public double TotalOf(int kind) => Sums[kind] is { Length: > 0 } sums ? sums[^1] : 0;
    }

    private sealed class Step
    {
        public required PathStep Source { get; init; }
        public required OrbEffect Effect { get; init; }
        public required Func<ItemRarity, bool> Works { get; init; }
        public required Pool Pool { get; init; }
        public required int Draws { get; init; }
        public int Side { get; init; } = -1;
        public int Added { get; init; } = -1;
        public int Marked { get; init; } = -1;
        public bool CanHit { get; init; } = true;
        // Der wievielte Mod in einem Besuch am Reforging Bench. Jedes Item kommt nur einmal hin, aber mit mehreren Marks.
        public int BenchPlace { get; init; }
        public IReadOnlyList<string> AddedGroups { get; init; } = [];
        public bool AddedIsChoice { get; init; }
    }

    // Zustand eines Items, während ein Weg läuft
    private struct Work
    {
        public Affixes8 Affixes;
        public int Count;
        public ItemRarity Rarity;

        public void Add(int token) => Affixes[Count++] = token;

        public void RemoveAt(int position)
        {
            Count--;
            for (var i = position; i < Count; i++)
                Affixes[i] = Affixes[i + 1];
        }
    }

    [System.Runtime.CompilerServices.InlineArray(MostAffixes)]
    private struct Affixes8
    {
        private int _first;
    }

    private record struct Position(int Step, bool HasStarted, bool HasHit, bool HasUsed);

    private readonly record struct Node(ulong Low, ulong High, ItemRarity Rarity, Position Position, long Cost);

    private readonly PathPlan _plan;
    private readonly List<Token> _tokens = [];
    private readonly Dictionary<(int Token, bool IsReforged), int> _fractured = [];
    private readonly List<PoolMod> _mods = [];
    private readonly List<IReadOnlyList<string>> _modGroups = [];
    private readonly List<string> _goals;
    private readonly Step[] _steps;
    private readonly int[] _baseSlots;
    private readonly bool _needsFracture;
    private readonly bool _hasWanted;
    private int[] _tokenMods = [];
    private int[] _stamps = [];
    private int _stamp;
    private Work _start;

    // Für IsHopeless, Schritte und Ziele als Bits
    private readonly int[] _goalsOf = new int[2];
    private readonly long[] _bringers;
    private readonly long[] _atRarity = new long[3];
    private long _upgrades;
    private long _bench;
    private long _marking;
    private long _otherEndings;
    private bool _hasExtraSlots;

    // countsUnknown: Mods ohne bekanntes Gewicht zählen wie durchschnittliche, siehe TierOdds.Low
    public CraftPath(PathPlan plan, bool countsUnknown)
    {
        _plan = plan;
        _goals = plan.Goals.Keys.ToList();
        var item = plan.Start;
        var marked = plan.Steps.Select(step => step.Choice.Marked).OfType<ItemAffix>().ToHashSet<ItemAffix>(ReferenceEqualityComparer.Instance);
        var wanted = plan.Steps.Where(step => step.Choice.Orb.Effect == OrbEffect.Fracture).Select(step => step.Choice.Marked).OfType<ItemAffix>().FirstOrDefault();
        _hasWanted = wanted is not null;
        _needsFracture = plan.Steps.Any(step => step.Choice.Orb.Effect == OrbEffect.Fracture);
        var hasLevels = plan.Steps.Any(step => step.Choice.Omen is { Kind: null, IsDouble: false, OnlyDesecrated: false });

        _start.Rarity = item.Rarity;
        var startTokens = new Dictionary<ItemAffix, int>(ReferenceEqualityComparer.Instance);
        foreach (var affix in item.Affixes)
        {
            var isMark = affix.IsMark;
            var mustStay = !affix.IsMark && !plan.MayGo(affix) && (!marked.Contains(affix) || ReferenceEquals(affix, wanted));
            var token = AddToken(affix.Kind, affix.Key, affix.Tier, affix.Level, affix.Groups, affix.Text,
                affix.IsFractured, affix.IsDesecrated, affix.IsCrafted, isMark, mustStay, ReferenceEquals(affix, wanted));
            _tokens[token] = _tokens[token] with { IsBlood = affix.IsBlood || affix.IsBloodmark };
            startTokens[affix] = token;
            _start.Add(token);
        }
        _baseSlots = AffixKind.All.Select((kind, index) =>
            item.ExtraSlots.GetValueOrDefault(kind) - item.Affixes.Sum(affix => _tokens[startTokens[affix]].Slots[index])).ToArray();

        // Ein gezogener Mod zählt je Zustand nur einmal: gut genug oder nicht, mit Whittling auch je Level
        var rolled = new Dictionary<(PoolMod Mod, int Goal, int Level), int>();
        _steps = plan.Steps.Select((step, index) => Compile(step, startTokens, rolled, hasLevels, countsUnknown,
            step.Choice.Orb.NeedsMarked ? plan.Steps.Take(index).Reverse().TakeWhile(before => before.Choice.Orb.NeedsMarked).Count() : 0)).ToArray();

        _bringers = new long[_goals.Count];
        FindDeadEnds();
        _stamps = new int[_mods.Count];
        for (var i = 0; i < _tokens.Count; i++)
        {
            var groups = _tokens[i].Groups;
            _tokens[i] = _tokens[i] with
            {
                Blocks = groups.Count == 0 ? [] : Enumerable.Range(0, _mods.Count).Where(mod => _modGroups[mod].Any(groups.Contains)).ToArray(),
            };
        }
    }

    // Was IsHopeless über Schritte und Mods wissen muss
    private void FindDeadEnds()
    {
        var sources = _goals.Select(_ => new List<IReadOnlyList<string>>()).ToList();
        for (var goal = 0; goal < _goals.Count; goal++)
            _goalsOf[_goals[goal].StartsWith(AffixKind.Prefix, StringComparison.Ordinal) ? 0 : 1] |= 1 << goal;
        for (var i = 0; i < _steps.Length; i++)
        {
            var (step, bit) = (_steps[i], 1L << i);
            foreach (var token in step.Pool.Tokens.SelectMany(tokens => tokens).Append(step.Added).Where(token => token >= 0 && _tokens[token].Goal != NoGoal))
            {
                _bringers[_tokens[token].Goal] |= bit;
                sources[_tokens[token].Goal].Add(token == step.Added && step.AddedIsChoice ? [] : _tokens[token].Groups);
            }
            for (var rarity = 0; rarity < 3; rarity++)
                _atRarity[rarity] |= Rarities[rarity..].Any(step.Works) ? bit : 0;
            _upgrades |= step.Effect is OrbEffect.Upgrade or OrbEffect.Recreate || step.Effect == OrbEffect.Essence && step.Works(ItemRarity.Magic) ? bit : 0;
            _bench |= step.Effect is OrbEffect.Reforge or OrbEffect.Bloodmark ? bit : 0;
            _marking |= step.Marked >= 0 ? bit : 0;
            _otherEndings |= step.CanHit && step.Source.IfMiss == (_plan.AtEnd == PathEnd.Restart ? AfterMiss.Stop : AfterMiss.Restart) ? bit : 0;
        }
        _hasExtraSlots = _tokens.Exists(token => token.Slots.Any(count => count != 0));

        for (var i = 0; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            long removers = 0;
            for (var step = 0; step < _steps.Length; step++)
                removers |= CanRemove(_steps[step], i) ? 1L << step : 0;
            var excludes = 0;
            for (var goal = 0; goal < _goals.Count; goal++)
                excludes |= token.Goal != goal && sources[goal].Count > 0 && sources[goal].All(groups => groups.Any(token.Groups.Contains)) ? 1 << goal : 0;
            _tokens[i] = token with { Removers = removers, Excludes = excludes };
        }
    }

    private static readonly ItemRarity[] Rarities = [ItemRarity.Normal, ItemRarity.Magic, ItemRarity.Rare];

    private bool CanRemove(Step step, int index)
    {
        var token = _tokens[index];
        if (token.MustStay || token.IsFractured && step.Effect != OrbEffect.Recreate)
            return false;
        return step.Effect switch
        {
            OrbEffect.Recreate => true,
            OrbEffect.Swap or OrbEffect.Remove or OrbEffect.Essence => (step.Side < 0 || token.Kind == step.Side)
                && (token.IsDesecrated || step.Source.Choice.Omen is not { OnlyDesecrated: true }),
            OrbEffect.Reforge or OrbEffect.Bloodmark or OrbEffect.Finish => step.Marked >= 0 ? index == step.Marked
                : !IsKeptOrGoal(token) && !token.IsMark && !token.IsDesecrated && (step.Effect != OrbEffect.Bloodmark || token.Kind == 1),
            _ => false,
        };
    }

    // Ob die Ziele mit den Schritten, die noch kommen, sicher nicht mehr zu erreichen sind. Niemand zahlt dann weiter.
    // Endet der Weg je nach Schritt verschieden, läuft er weiter, sonst änderte sich die Chance.
    private bool IsHopeless(Position at, in Work work)
    {
        var coming = _plan.AtEnd == PathEnd.First ? -1L : -1L << (at.HasStarted && _steps[at.Step].Source.Repeat == StepRepeat.Once ? at.Step + 1 : at.Step);
        // Auch schon gesetzte Marks sind bezahlt
        if ((coming & _otherEndings) != 0 || _steps[at.Step].BenchPlace > 0 && !at.HasStarted)
            return false;
        coming &= _atRarity[work.Rarity == ItemRarity.Rare ? 2 : work.Rarity == ItemRarity.Magic ? 1 : 0];

        var reforged = 0;
        var isLocked = false;
        for (var i = 0; i < work.Count; i++)
        {
            var token = _tokens[work.Affixes[i]];
            reforged += token.IsReforged ? 1 : 0;
            isLocked |= token is { IsFractured: true, IsReforged: false };
        }
        for (var i = 0; (coming & (_bench | _marking)) >> i != 0 && i < _steps.Length; i++)
        {
            var bit = 1L << i;
            if ((coming & _bench & bit) != 0 && (isLocked || reforged > _steps[i].BenchPlace) || (coming & _marking & bit) != 0 && !IsHere(_steps[i].Marked, work))
                coming &= ~bit;
        }

        var (present, blocked, prefixes, suffixes) = (0, 0, 0, 0);
        for (var i = 0; i < work.Count; i++)
        {
            var token = _tokens[work.Affixes[i]];
            if (token.Goal != NoGoal)
                present |= 1 << token.Goal;
            if ((token.Removers & coming) != 0)
                continue;
            blocked |= token.Excludes;
            if (token.Goal != NoGoal)
                continue;
            prefixes += token.Kind == 0 ? 1 : 0;
            suffixes += token.Kind == 1 ? 1 : 0;
        }
        var open = present;
        for (var goal = 0; goal < _goals.Count; goal++)
            open |= (_bringers[goal] & coming) != 0 && (blocked >> goal & 1) == 0 ? 1 << goal : 0;

        var isMagic = work.Rarity != ItemRarity.Rare && (coming & _upgrades) == 0;
        var reachable = 0;
        for (var kind = 0; kind < 2; kind++)
        {
            var count = System.Numerics.BitOperations.PopCount((uint)(open & _goalsOf[kind]));
            reachable += _hasExtraSlots ? count : Math.Min(count, SlotsOf(work, kind, isMagic) - (kind == 0 ? prefixes : suffixes));
        }
        return reachable < _plan.Needed;
    }

    private static bool IsHere(int token, in Work work)
    {
        for (var i = 0; i < work.Count; i++)
        {
            if (work.Affixes[i] == token)
                return true;
        }
        return false;
    }

    private int AddToken(
        string kind, string key, int? tier, int? level, IReadOnlyList<string> groups, string text, bool isFractured, bool isDesecrated,
        bool isCrafted, bool isMark, bool mustStay, bool isWanted)
    {
        var goal = !isMark && _plan.Goals.TryGetValue(key, out var worst) && (tier is not { } known || known <= worst) ? _goals.IndexOf(key) : NoGoal;
        var slots = AffixItem.SlotsIn(text.Split('\n'));
        _tokens.Add(new Token(kind == AffixKind.Prefix ? 0 : 1, goal, level, isFractured, isDesecrated, isCrafted, isMark, mustStay, isWanted,
            [], AffixKind.All.Select(side => slots.GetValueOrDefault(side)).ToArray(), groups));
        return _tokens.Count - 1;
    }

    private Step Compile(
        PathStep source, Dictionary<ItemAffix, int> startTokens, Dictionary<(PoolMod, int, int), int> rolled, bool hasLevels, bool countsUnknown,
        int benchPlace)
    {
        var (orb, strength, omen, _, essence, marked) = source.Choice;
        var item = _plan.Start;
        var side = omen?.Kind is { } name ? name == AffixKind.Prefix ? 0 : 1 : -1;
        var minLevel = orb.Effect == OrbEffect.Finish && marked is { IsBloodmark: false }
            ? CraftingOrbs.MaterialOf(marked, item.Pool.Class).MinLevel : strength?.MinLevel ?? 0;
        var isBlood = orb.Effect == OrbEffect.Bloodmark || orb.Effect == OrbEffect.Finish && marked is { IsBloodmark: true };
        var draws = orb.Effect switch
        {
            OrbEffect.Remove or OrbEffect.Essence or OrbEffect.Fracture => 0,
            _ => AffixOdds.DrawsOf(source.Choice),
        };

        List<(int Token, double Weight)> entries = [];
        if (isBlood)
        {
            foreach (var mod in item.Pool.Specials.Where(mod => mod.Source == SpecialMod.BloodSource && mod.Level <= item.Level
                && (strength is null || mod.ComesFrom(strength.Label))))
            {
                var token = AddToken(mod.Kind, mod.Key, mod.Tier, mod.Level, mod.Groups, mod.Text, true, false, false, false, false, false);
                _tokens[token] = _tokens[token] with { IsReforged = true, IsBlood = true };
                entries.Add((token, 1));
                AddMod(token, new PoolMod(mod.Kind, mod.Groups, mod.Name, []));
            }
        }
        else if (draws > 0)
        {
            var drawable = AffixOdds.DrawableFor(item, minLevel);
            var average = countsUnknown ? AverageOf(drawable, orb, side) : 0;
            foreach (var (mod, tiers) in drawable)
            {
                foreach (var part in tiers.GroupBy(tier => (
                    Goal: _plan.Goals.TryGetValue(mod.Key, out var worst) && tier.Tier <= worst ? 1 : 0, Level: hasLevels ? tier.Level : 0)))
                {
                    if (!rolled.TryGetValue((mod, part.Key.Goal, part.Key.Level), out var token))
                    {
                        var best = part.First();
                        token = AddToken(mod.Kind, mod.Key, part.Key.Goal == 1 ? best.Tier : int.MaxValue, best.Level, mod.Groups, best.Text,
                            false, false, false, false, false, false);
                        rolled[(mod, part.Key.Goal, part.Key.Level)] = token;
                        AddMod(token, mod);
                    }
                    if (part.Sum(tier => tier.Weight ?? average) is > 0 and var weight)
                        entries.Add((token, weight));
                }
            }
        }

        var added = -1;
        if (essence is not null)
            added = AddToken(essence.Kind, essence.Key, essence.Tier ?? 1, essence.Level, essence.Groups, essence.Text, essence.IsFractured, false, true, false, false, false);

        return new Step
        {
            Source = source,
            Effect = orb.Effect,
            Works = rarity => essence is null ? CraftingOrbs.WorksOn(orb, rarity) : rarity == (essence.OnRare ? ItemRarity.Rare : ItemRarity.Magic),
            Side = side,
            Draws = draws,
            Added = added,
            AddedGroups = essence?.Groups ?? [],
            AddedIsChoice = essence?.IsChoice ?? false,
            Marked = marked is null || orb.Effect == OrbEffect.Fracture ? -1 : startTokens[marked],
            CanHit = orb.Effect != OrbEffect.Remove,
            BenchPlace = benchPlace,
            Pool = CreatePool(entries),
        };
    }

    // Wie AffixOdds für den Start, damit derselbe Orb hier dieselbe Schätzung ergibt
    private double AverageOf(IReadOnlyList<(PoolMod Mod, IReadOnlyList<PoolTier> Tiers)> drawable, CraftingOrb orb, int side)
    {
        var item = _plan.Start;
        var isMagic = item.IsMagic && orb.Effect == OrbEffect.Add;
        var taken = orb.Effect == OrbEffect.Recreate ? [] : item.Affixes.SelectMany(affix => affix.Groups).ToHashSet();
        var kinds = AffixKind.All.Where((_, index) => side < 0 || side == index || orb.Effect != OrbEffect.Add).ToList();
        var free = kinds.Where(kind => orb.Effect == OrbEffect.Recreate || item.Affixes.Count(affix => affix.Kind == kind) < item.SlotsFor(kind, isMagic)).ToList();
        return drawable.Where(entry => (free.Count > 0 ? free : kinds).Contains(entry.Mod.Kind) && !entry.Mod.Groups.Any(taken.Contains))
            .SelectMany(entry => entry.Tiers).Average(tier => tier.Weight) ?? 0;
    }

    private void AddMod(int token, PoolMod mod)
    {
        var index = _mods.FindIndex(known => ReferenceEquals(known, mod));
        if (index < 0)
        {
            index = _mods.Count;
            _mods.Add(mod);
            _modGroups.Add(mod.Groups);
        }
        if (_tokenMods.Length <= token)
            Array.Resize(ref _tokenMods, Math.Max(token + 1, _tokenMods.Length * 2));
        _tokenMods[token] = index;
    }

    private Pool CreatePool(List<(int Token, double Weight)> entries)
    {
        var sides = AffixKind.All.Select((_, kind) => entries.Where(entry => _tokens[entry.Token].Kind == kind).ToList()).ToList();
        return new Pool
        {
            Tokens = sides.Select(side => side.Select(entry => entry.Token).ToArray()).ToArray(),
            Weights = sides.Select(side => side.Select(entry => entry.Weight).ToArray()).ToArray(),
            Sums = sides.Select(side =>
            {
                double sum = 0;
                return side.Select(entry => sum += entry.Weight).ToArray();
            }).ToArray(),
        };
    }

    // Ein verborgener oder gezogener Mod, der danach nicht mehr weg kann
    private int FracturedOf(int token, bool isReforged)
    {
        if (_tokens[token].IsFractured)
            return token;
        if (!_fractured.TryGetValue((token, isReforged), out var locked))
        {
            _tokens.Add(_tokens[token] with { IsFractured = true, IsReforged = isReforged, Removers = 0 });
            _fractured[(token, isReforged)] = locked = _tokens.Count - 1;
        }
        return locked;
    }

    // budget: wie viele Orbs die Rechnung höchstens durchspielt. Die Uhr greift nur auf langsamen Rechnern, sonst wäre das Ergebnis jedes Mal anders.
    public PathResult Calculate(int budget, DateTime start, TimeSpan limit) => Enumerate(budget, start + limit / 2) ?? Sample(budget, start + limit);

    private bool IsReached(in Work work)
    {
        var found = 0;
        var isLocked = !_needsFracture;
        for (var i = 0; i < _goals.Count && found < _plan.Needed; i++)
            found += Has(work, i) ? 1 : 0;
        for (var i = 0; i < work.Count && !isLocked; i++)
            isLocked = IsLocked(_tokens[work.Affixes[i]]);
        return found >= _plan.Needed && isLocked;
    }

    // Ob der Fracturing Orb den richtigen Mod getroffen hat, ohne Angabe irgendeinen, der bleiben soll
    private bool IsLocked(Token token) => token.IsFractured && (_hasWanted ? token.IsWanted : IsKeptOrGoal(token));

    private static bool IsKeptOrGoal(Token token) => token.MustStay || token.Goal != NoGoal;

    private bool Has(in Work work, int goal)
    {
        for (var i = 0; i < work.Count; i++)
        {
            if (_tokens[work.Affixes[i]].Goal == goal)
                return true;
        }
        return false;
    }

    private int SlotsOf(in Work work, int kind, bool isMagic)
    {
        var slots = _plan.Start.SlotsFor(AffixKind.All[kind], isMagic) - _plan.Start.ExtraSlots.GetValueOrDefault(AffixKind.All[kind]) + _baseSlots[kind];
        for (var i = 0; i < work.Count; i++)
            slots += _tokens[work.Affixes[i]].Slots[kind];
        return Math.Max(0, slots);
    }

    private int FreeOf(in Work work, int kind, bool isMagic)
    {
        var free = SlotsOf(work, kind, isMagic);
        for (var i = 0; i < work.Count; i++)
            free -= _tokens[work.Affixes[i]].Kind == kind ? 1 : 0;
        return Math.Max(0, free);
    }

    // Geht der Orb gerade? gone: Stellen, von denen genau eine gewählt wird, alle gleich wahrscheinlich. Leer heißt, nichts geht weg.
    private bool CanUse(Step step, in Work work, Span<int> gone, out int count)
    {
        count = 0;
        if (!step.Works(work.Rarity))
            return false;
        switch (step.Effect)
        {
            case OrbEffect.Add or OrbEffect.Upgrade:
                var isMagic = step.Effect == OrbEffect.Add && work.Rarity != ItemRarity.Rare;
                var free = 0;
                for (var kind = 0; kind < 2; kind++)
                    free += step.Side < 0 || step.Side == kind ? FreeOf(work, kind, isMagic) : 0;
                return free >= step.Draws && CanDraw(step, work, isMagic, step.Side);
            case OrbEffect.Recreate:
                return true;
            case OrbEffect.Swap or OrbEffect.Remove:
                count = Removable(step, work, gone, -1);
                return count > 0;
            case OrbEffect.Essence:
                if (IsOn(step, work))
                    return false;
                var kindOfAdded = _tokens[step.Added].Kind;
                var isFull = FreeOf(work, kindOfAdded, false) == 0;
                if (work.Rarity == ItemRarity.Magic)
                    return !isFull;
                for (var i = 0; i < work.Count; i++)
                {
                    if (_tokens[work.Affixes[i]].IsCrafted)
                        return false;
                }
                count = Removable(step, work, gone, isFull ? kindOfAdded : -1);
                return count > 0;
            case OrbEffect.Fracture:
                for (var i = 0; i < work.Count; i++)
                {
                    var token = _tokens[work.Affixes[i]];
                    if (token.IsFractured || token.IsMark)
                        return false;
                    if (!token.IsDesecrated)
                        gone[count++] = i;
                }
                return count >= CraftingOrbs.MinFracturable;
            default:
                return FindMarked(step, work, gone, out count);
        }
    }

    // Den neuen Mod bringt Forgemark oder Bloodvial auf derselben Seite
    private bool FindMarked(Step step, in Work work, Span<int> gone, out int count)
    {
        count = 0;
        var best = -1;
        var reforged = 0;
        for (var i = 0; i < work.Count && step.Effect != OrbEffect.Finish; i++)
        {
            var token = _tokens[work.Affixes[i]];
            reforged += token.IsReforged ? 1 : 0;
            if (token is { IsFractured: true, IsReforged: false } || step.Effect == OrbEffect.Bloodmark && token.IsBlood)
                return false;
        }
        if (reforged > step.BenchPlace)
            return false;
        for (var i = 0; i < work.Count; i++)
        {
            var token = _tokens[work.Affixes[i]];
            if (token.IsFractured)
                continue;
            if (step.Marked >= 0 ? work.Affixes[i] != step.Marked : IsKeptOrGoal(token) || token.IsMark || token.IsDesecrated)
                continue;
            if (step.Effect == OrbEffect.Bloodmark && token.Kind != 1)
                continue;
            if (best < 0 || RankOf(i, work).CompareTo(RankOf(best, work)) < 0)
                best = i;
        }
        if (best < 0)
            return false;
        gone[count++] = best;
        var after = work;
        after.RemoveAt(best);
        return CanDraw(step, after, false, _tokens[work.Affixes[best]].Kind);

        // Ohne Angabe lieber dort, wo noch ein Ziel fehlt, sonst immer in derselben Reihenfolge
        (int, int, int) RankOf(int place, in Work state) =>
            (IsMissingOn(step, state, _tokens[state.Affixes[place]].Kind) ? 0 : 1, _tokens[state.Affixes[place]].Kind, state.Affixes[place]);
    }

    private bool IsMissingOn(Step step, in Work work, int kind)
    {
        foreach (var token in step.Pool.Tokens[kind])
        {
            if (_tokens[token].Goal is not NoGoal and var goal && !Has(work, goal))
                return true;
        }
        return false;
    }

    private int Removable(Step step, in Work work, Span<int> gone, int kind)
    {
        var omen = step.Source.Choice.Omen;
        var count = 0;
        int? lowest = null;
        for (var i = 0; i < work.Count; i++)
        {
            var token = _tokens[work.Affixes[i]];
            if (token.IsFractured || omen is { OnlyDesecrated: true } && !token.IsDesecrated || step.Side >= 0 && token.Kind != step.Side)
                continue;
            gone[count++] = i;
            if (token.Level is { } level && (lowest is null || level < lowest))
                lowest = level;
        }
        var isWhittling = omen is { Kind: null, OnlyDesecrated: false };
        var left = 0;
        for (var i = 0; i < count; i++)
        {
            var token = _tokens[work.Affixes[gone[i]]];
            if ((!isWhittling || token.Level == lowest) && (kind < 0 || token.Kind == kind))
                gone[left++] = gone[i];
        }
        return left;
    }

    private bool IsOn(Step step, in Work work)
    {
        var taken = 0;
        foreach (var group in step.AddedGroups)
        {
            for (var i = 0; i < work.Count; i++)
            {
                if (_tokens[work.Affixes[i]].Groups.Contains(group))
                {
                    taken++;
                    break;
                }
            }
        }
        return step.AddedIsChoice ? taken == step.AddedGroups.Count : taken > 0;
    }

    private void Block(in Work work)
    {
        _stamp++;
        for (var i = 0; i < work.Count; i++)
        {
            foreach (var mod in _tokens[work.Affixes[i]].Blocks)
                _stamps[mod] = _stamp;
        }
    }

    private bool IsOpen(int token) => _stamps[_tokenMods[token]] != _stamp;

    // Gewicht aller Mods, die jetzt kommen können
    private double OpenWeight(Step step, in Work work, bool isMagic, int side)
    {
        Block(work);
        double total = 0;
        for (var kind = 0; kind < 2; kind++)
        {
            if (side >= 0 && side != kind || FreeOf(work, kind, isMagic) == 0)
                continue;
            var tokens = step.Pool.Tokens[kind];
            for (var i = 0; i < tokens.Length; i++)
                total += IsOpen(tokens[i]) ? step.Pool.Weights[kind][i] : 0;
        }
        return total;
    }

    // Fast immer steht schon nach wenigen Mods fest, dass etwas kommen kann
    private bool CanDraw(Step step, in Work work, bool isMagic, int side)
    {
        Block(work);
        for (var kind = 0; kind < 2; kind++)
        {
            if (side >= 0 && side != kind || FreeOf(work, kind, isMagic) == 0)
                continue;
            foreach (var token in step.Pool.Tokens[kind])
            {
                if (IsOpen(token))
                    return true;
            }
        }
        return false;
    }

    private static int DrawSide(Step step, int markedKind) =>
        markedKind >= 0 ? markedKind : step.Effect == OrbEffect.Add ? step.Side : -1;

    // Nimmt weg, was der Orb wegnimmt. markedKind: die Seite, auf der Forgemark oder Bloodvial den neuen Mod bringt.
    private void Take(Step step, ref Work work, int position, ref bool isLost, out int markedKind)
    {
        markedKind = -1;
        if (step.Effect == OrbEffect.Recreate)
        {
            for (var i = 0; i < work.Count; i++)
                isLost |= _tokens[work.Affixes[i]].MustStay;
            work.Count = 0;
        }
        if (position >= 0 && step.Effect == OrbEffect.Fracture)
        {
            work.Affixes[position] = FracturedOf(work.Affixes[position], false);
        }
        else if (position >= 0)
        {
            var token = _tokens[work.Affixes[position]];
            isLost |= token.MustStay;
            if (step.Effect is OrbEffect.Reforge or OrbEffect.Bloodmark or OrbEffect.Finish)
                markedKind = token.Kind;
            work.RemoveAt(position);
        }
        if (step.Effect is OrbEffect.Upgrade or OrbEffect.Recreate or OrbEffect.Essence)
            work.Rarity = ItemRarity.Rare;
        else if (work.Rarity == ItemRarity.Normal)
            work.Rarity = ItemRarity.Magic;
        if (step.Added >= 0)
            work.Add(step.Added);
    }

    private int Drawn(Step step, int token) => step.Effect is OrbEffect.Reforge or OrbEffect.Finish or OrbEffect.Bloodmark ? FracturedOf(token, true) : token;

    // Ob der Orb ein Ziel gebracht hat, das vorher fehlte
    private bool HasNewGoal(Step step, in Work before, in Work after)
    {
        if (step.Effect == OrbEffect.Fracture)
        {
            for (var i = 0; i < after.Count; i++)
            {
                if (IsLocked(_tokens[after.Affixes[i]]))
                    return true;
            }
            return false;
        }
        for (var goal = 0; goal < _goals.Count; goal++)
        {
            if (Has(after, goal) && !Has(before, goal))
                return true;
        }
        return false;
    }

    // Geht weiter bis zum nächsten Schritt, der einen Orb benutzt, oder zum Ende
    private Ending Advance(ref Position at, in Work work, Span<int> gone, out int count)
    {
        count = 0;
        if (IsReached(work))
        {
            // Alle Marks eines Besuchs am Bench sind schon gesetzt und bezahlt
            if (!at.HasStarted || at.Step + 1 == _steps.Length || _steps[at.Step + 1].BenchPlace == 0 || !CanUse(_steps[at.Step + 1], work, gone, out count))
                return Ending.Success;
            at = new Position(at.Step + 1, false, false, at.HasUsed);
            return Ending.None;
        }
        for (var guard = 0; guard <= 2 * _steps.Length; guard++)
        {
            var step = _steps[at.Step];
            var goesOn = !at.HasStarted || step.Source.Repeat switch
            {
                StepRepeat.AnyGoal => !at.HasHit,
                StepRepeat.AllGoals => true,
                _ => false,
            };
            if (goesOn && CanUse(step, work, gone, out count))
                return IsHopeless(at, work) ? AfterLoss : Ending.None;
            if (!at.HasHit && step.CanHit && step.Source.IfMiss != AfterMiss.Next)
                return step.Source.IfMiss == AfterMiss.Restart ? Ending.Restart : Ending.Stop;
            at = new Position(at.Step + 1, false, false, at.HasUsed);
            if (at.Step < _steps.Length)
                continue;
            if (_plan.AtEnd != PathEnd.First || !at.HasUsed)
                return _plan.AtEnd == PathEnd.Restart ? Ending.Restart : Ending.Stop;
            at = default;
        }
        return Ending.Stop;
    }

    private Ending AfterLoss => _plan.AtEnd == PathEnd.Restart ? Ending.Restart : Ending.Stop;

    private sealed class Tally(int steps)
    {
        public double Success;
        public double Stop;
        public double Restart;
        public double Lost;
        public double CutOff;
        public readonly double[] Uses = new double[steps];
        public readonly Dictionary<long, (double Success, double Stop, double Restart)> Costs = [];

        public void Add(Ending ending, long cost, double mass)
        {
            var (success, stop, restart) = Costs.GetValueOrDefault(cost);
            switch (ending)
            {
                case Ending.Success:
                    Success += mass;
                    Costs[cost] = (success + mass, stop, restart);
                    break;
                case Ending.Restart:
                    Restart += mass;
                    Costs[cost] = (success, stop, restart + mass);
                    break;
                default:
                    Stop += mass;
                    Costs[cost] = (success, stop + mass, restart);
                    break;
            }
        }
    }

    private PathResult Finish(Tally tally, int? runs, IReadOnlyList<Tally> batches)
    {
        var again = 1 - tally.Restart;
        double CostOf(Tally part) => _plan.StartCost + part.Uses.Select((uses, i) => uses * _plan.Steps[i].Cost).Sum();
        // Ohne einen einzigen Erfolg oder Abbruch endet der Weg nie
        if (again < Tiny)
            return new PathResult(0, tally.Lost, double.PositiveInfinity, double.PositiveInfinity, tally.Uses, new PathCosts([], 0), tally.CutOff, runs);

        double ErrorOf(Func<Tally, double> value)
        {
            var values = batches.Where(batch => batch.Restart < 1 - Tiny).Select(value).ToList();
            if (values.Count < 2)
                return double.PositiveInfinity;
            var mean = values.Average();
            return Confidence * Math.Sqrt(values.Sum(part => (part - mean) * (part - mean)) / (values.Count - 1) / values.Count);
        }

        var costs = tally.Costs.Select(entry => (Cost: _plan.StartCost + entry.Key * CostUnit, entry.Value.Success, entry.Value.Stop, entry.Value.Restart)).ToList();
        return new PathResult(
            tally.Success / again, tally.Lost, 1 / again, CostOf(tally) / again, tally.Uses.Select(uses => uses / again).ToList(),
            new PathCosts(costs, CostOf(tally) / again), tally.CutOff, runs)
        {
            ChanceError = runs is null ? 0 : ErrorOf(batch => batch.Success / (1 - batch.Restart)),
            CostError = runs is null ? 0 : ErrorOf(batch => CostOf(batch) / (1 - batch.Restart)),
        };
    }

    // Ganze Zahlen, damit gleiche Kosten auch gleich sind
    private const double CostUnit = 1e-6;

    private long CostOf(int step) => (long)Math.Round(_plan.Steps[step].Cost / CostUnit);

    private static Node Pack(in Work work, Position at, long cost)
    {
        Span<int> sorted = stackalloc int[MostAffixes];
        for (var i = 0; i < work.Count; i++)
            sorted[i] = work.Affixes[i] + 1;
        sorted[..work.Count].Sort();
        ulong low = 0, high = 0;
        for (var i = 0; i < 4; i++)
        {
            low |= (ulong)(ushort)sorted[i] << (16 * i);
            high |= (ulong)(ushort)sorted[i + 4] << (16 * i);
        }
        return new Node(low, high, work.Rarity, at, cost);
    }

    private static Work Unpack(in Node node)
    {
        var work = new Work { Rarity = node.Rarity };
        for (var i = 0; i < MostAffixes; i++)
        {
            var token = (int)((i < 4 ? node.Low : node.High) >> (16 * (i % 4)) & 0xFFFF);
            if (token > 0)
                work.Add(token - 1);
        }
        return work;
    }

    // Alle Fälle mit ihrer Chance, Orb für Orb. null heißt, es sind zu viele.
    private PathResult? Enumerate(int budget, DateTime deadline)
    {
        var tally = new Tally(_steps.Length);
        var layer = new Dictionary<Node, double>();
        var next = new Dictionary<Node, double>();
        var left = budget;
        Span<int> gone = stackalloc int[MostAffixes];

        var first = new Position();
        var ending = Advance(ref first, _start, gone, out _);
        if (ending == Ending.None)
            layer[Pack(_start, first, 0)] = 1;
        else
            tally.Add(ending, 0, 1);

        for (var depth = 0; layer.Count > 0; depth++)
        {
            if (depth == MostLayers || left < 0 || DateTime.UtcNow > deadline)
                return null;
            double open = 0;
            foreach (var (node, mass) in layer)
            {
                var work = Unpack(node);
                var step = _steps[node.Position.Step];
                CanUse(step, work, gone, out var count);
                tally.Uses[node.Position.Step] += mass;
                var cost = node.Cost + CostOf(node.Position.Step);
                Spread(step, node, work, mass, cost, gone[..count]);
                if (left < 0)
                    return null;
            }
            foreach (var mass in next.Values)
                open += mass;
            (layer, next) = (next, layer);
            next.Clear();
            if (open < Rest)
                break;
        }
        return Finish(tally, null, []);

        void Spread(Step step, in Node node, in Work before, double mass, long cost, Span<int> places)
        {
            if (places.Length == 0)
            {
                Use(step, node, before, -1, mass, cost);
                return;
            }
            var chance = mass / places.Length;
            if (step.Effect == OrbEffect.Swap)
            {
                var valid = 0;
                foreach (var place in places)
                    valid += CanFollow(step, before, place) ? 1 : 0;
                chance = valid == 0 ? 0 : mass / valid;
            }
            foreach (var place in places)
            {
                if (step.Effect != OrbEffect.Swap || CanFollow(step, before, place))
                    Use(step, node, before, place, chance, cost);
            }
        }

        void Use(Step step, in Node node, in Work before, int place, double mass, long cost)
        {
            var work = before;
            var isLost = false;
            Take(step, ref work, place, ref isLost, out var markedKind);
            Draw(step, node, before, work, step.Draws, DrawSide(step, markedKind), mass, cost, isLost);
        }

        void Draw(Step step, in Node node, in Work before, in Work work, int draws, int side, double mass, long cost, bool isLost)
        {
            var isMagic = work.Rarity != ItemRarity.Rare;
            var total = draws == 0 ? 0 : OpenWeight(step, work, isMagic, side);
            if (total <= 0)
            {
                Settle(step, node, before, work, mass, cost, isLost);
                return;
            }
            for (var kind = 0; kind < 2; kind++)
            {
                if (side >= 0 && side != kind || FreeOf(work, kind, isMagic) == 0)
                    continue;
                var tokens = step.Pool.Tokens[kind];
                for (var i = 0; i < tokens.Length; i++)
                {
                    // Tiefere Züge setzen eigene Sperren
                    if (i > 0 || kind > 0)
                        Block(work);
                    if (!IsOpen(tokens[i]))
                        continue;
                    var after = work;
                    after.Add(Drawn(step, tokens[i]));
                    Draw(step, node, before, after, draws - 1, side, mass * step.Pool.Weights[kind][i] / total, cost, isLost);
                    if (left < 0)
                        return;
                }
            }
        }

        void Settle(Step step, in Node node, in Work before, in Work after, double mass, long cost, bool isLost)
        {
            left--;
            Span<int> places = stackalloc int[MostAffixes];
            var at = node.Position with { HasStarted = true, HasUsed = true, HasHit = node.Position.HasHit || HasNewGoal(step, before, after) };
            var end = isLost ? AfterLoss : Advance(ref at, after, places, out _);
            if (isLost)
                tally.Lost += mass;
            if (end != Ending.None)
            {
                tally.Add(end, cost, mass);
                return;
            }
            System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(next, Pack(after, at, cost), out _) += mass;
        }
    }

    // Ein Chaos Orb nimmt nur weg, wofür danach etwas Neues kommen kann
    private bool CanFollow(Step step, in Work work, int place)
    {
        var after = work;
        after.RemoveAt(place);
        return CanDraw(step, after, false, -1);
    }

    private PathResult Sample(int budget, DateTime deadline)
    {
        var random = new Random(1);
        var tallies = Enumerable.Range(0, Batches).Select(_ => new Tally(_steps.Length)).ToArray();
        var counts = new int[Batches];
        var runs = 0;
        Span<int> gone = stackalloc int[MostAffixes];
        for (long left = budget; left > 0 && (runs % 64 != 0 || runs == 0 || DateTime.UtcNow < deadline); runs++)
        {
            var tally = tallies[runs % Batches];
            counts[runs % Batches]++;
            var work = _start;
            var at = new Position();
            long cost = 0;
            for (var uses = 0; ; uses++)
            {
                var ending = Advance(ref at, work, gone, out var count);
                if (ending != Ending.None)
                {
                    tally.Add(ending, cost, 1);
                    break;
                }
                if (uses == MostUses)
                {
                    tally.CutOff++;
                    tally.Add(Ending.CutOff, cost, 1);
                    break;
                }
                left--;
                var step = _steps[at.Step];
                tally.Uses[at.Step]++;
                cost += CostOf(at.Step);
                var before = work;
                var isLost = false;
                Play(step, ref work, gone[..count], ref isLost, random);
                at = at with { HasStarted = true, HasUsed = true, HasHit = at.HasHit || HasNewGoal(step, before, work) };
                if (!isLost)
                    continue;
                tally.Lost++;
                tally.Add(AfterLoss, cost, 1);
                break;
            }
        }

        var all = new Tally(_steps.Length);
        for (var i = 0; i < Batches; i++)
        {
            Merge(all, tallies[i], 1.0 / runs);
            var share = new Tally(_steps.Length);
            Merge(share, tallies[i], 1.0 / Math.Max(1, counts[i]));
            tallies[i] = share;
        }
        return Finish(all, runs, tallies);
    }

    private static void Merge(Tally target, Tally part, double factor)
    {
        target.Success += part.Success * factor;
        target.Stop += part.Stop * factor;
        target.Restart += part.Restart * factor;
        target.Lost += part.Lost * factor;
        target.CutOff += part.CutOff * factor;
        for (var i = 0; i < target.Uses.Length; i++)
            target.Uses[i] += part.Uses[i] * factor;
        foreach (var (cost, value) in part.Costs)
        {
            var (success, stop, restart) = target.Costs.GetValueOrDefault(cost);
            target.Costs[cost] = (success + value.Success * factor, stop + value.Stop * factor, restart + value.Restart * factor);
        }
    }

    private void Play(Step step, ref Work work, Span<int> gone, ref bool isLost, Random random)
    {
        var place = gone.Length == 0 ? -1 : gone[random.Next(gone.Length)];
        while (step.Effect == OrbEffect.Swap && !CanFollow(step, work, place))
        {
            // Ist gar kein Tausch möglich, bleibt das Item, wie es ist
            var isAny = false;
            foreach (var other in gone)
                isAny |= CanFollow(step, work, other);
            if (!isAny)
                return;
            place = gone[random.Next(gone.Length)];
        }
        Take(step, ref work, place, ref isLost, out var markedKind);
        var side = DrawSide(step, markedKind);
        for (var draw = 0; draw < step.Draws; draw++)
        {
            var token = DrawOne(step, work, side, random);
            if (token < 0)
                return;
            work.Add(Drawn(step, token));
        }
    }

    // Zieht aus allen Mods und versucht es noch mal, wenn der gezogene gesperrt ist
    private int DrawOne(Step step, in Work work, int side, Random random)
    {
        var isMagic = work.Rarity != ItemRarity.Rare;
        Block(work);
        var prefixes = side != 1 && FreeOf(work, 0, isMagic) > 0 ? step.Pool.TotalOf(0) : 0;
        var suffixes = side != 0 && FreeOf(work, 1, isMagic) > 0 ? step.Pool.TotalOf(1) : 0;
        if (prefixes + suffixes <= 0)
            return -1;
        for (var misses = 0; misses < ManyMisses; misses++)
        {
            var value = random.NextDouble() * (prefixes + suffixes);
            var kind = value < prefixes ? 0 : 1;
            var token = Pick(step.Pool, kind, kind == 0 ? value : value - prefixes);
            if (IsOpen(token))
                return token;
        }
        var open = random.NextDouble() * OpenWeight(step, work, isMagic, side);
        var last = -1;
        for (var kind = 0; kind < 2; kind++)
        {
            if (kind == 0 ? prefixes <= 0 : suffixes <= 0)
                continue;
            for (var i = 0; i < step.Pool.Tokens[kind].Length; i++)
            {
                if (!IsOpen(step.Pool.Tokens[kind][i]))
                    continue;
                last = step.Pool.Tokens[kind][i];
                if ((open -= step.Pool.Weights[kind][i]) < 0)
                    return last;
            }
        }
        return last;
    }

    private static int Pick(Pool pool, int kind, double value)
    {
        var sums = pool.Sums[kind];
        var index = Array.BinarySearch(sums, value);
        index = index < 0 ? ~index : index + 1;
        return pool.Tokens[kind][Math.Min(index, sums.Length - 1)];
    }
}
