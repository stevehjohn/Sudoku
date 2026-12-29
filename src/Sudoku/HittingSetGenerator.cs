using System.Runtime.InteropServices;
using Sudoku.Extensions;

namespace Sudoku;

public class HittingSetGenerator : IGenerator
{
    private static readonly Int128[] CellBits = [.. Enumerable.Range(0, 81).Select(i => Int128.One << i)];

    private static readonly Int128[] HouseMasks = BuildHouseMasks();

    private static readonly Lock FileLock = new();

    public bool LastSearchExhausted { get; private set; }

    private readonly int[] _candidates = new int[729];

    private readonly int[] _candidateCounts = new int[81];

    private static long NodeLimit => 2_000_000;

    private static bool UseHigherDegreePruning => true;

    private long HigherDegreePrunes { get; set; }

    private Int128[] _degreeTwoSets = [];

    private const int DegreeTwoSeedLimit = 128;

    private const int DegreeTwoSetLimit = 128;

    private const int WindowCount = 400;

    private readonly HashSet<Int128> _setLookup = [];

    private readonly List<Int128>[] _levels = [.. Enumerable.Range(0, 90).Select(_ => new List<Int128>())];

    private readonly int[] _levelSeen = new int[90];

    private readonly int[] _window = new int[81];

    private readonly Solver _solver = new();

    private readonly Random _random;

    public HittingSetGenerator() : this(new Random())
    {
    }

    private HittingSetGenerator(Random random)
    {
        _random = random;
    }

    private readonly List<Int128> _sets = [];

    private readonly int[] _scratch = new int[81];

    private readonly int[,] _position = new int[10, 27];

    private readonly int[] _stack = new int[18];

    private enum NodeResult
    {
        Pruned,
        Found,
        Branch
    }

    private struct SearchFrame
    {
        public Int128 Chosen;
        public Int128 Excluded;
        public bool Entered;
        public int Next;
        public int Count;
    }

    private readonly SearchFrame[] _frames = new SearchFrame[90];

    private readonly int[][] _orders = [.. Enumerable.Range(0, 90).Select(_ => new int[81])];

    private readonly HashSet<Int128> _emitted = [];

    private int _depth = -1;

    private bool _minimal;

    private int[] _solution = [];

    private int _clues;

    private long _nodes;

    private long _nodeLimit;

    private CancellationToken _cancellationToken;

    private Int128 _found;

    public (bool Succeeded, int[] Puzzle) Generate(int[] solvedPuzzle, int cluesToLeave, bool minimal, CancellationToken cancellationToken)
    {
        LastSearchExhausted = false;

        _nodes = 0;

        HigherDegreePrunes = 0;

        _nodeLimit = NodeLimit;

        _cancellationToken = cancellationToken;

        var puzzle = new int[81];

        if (cancellationToken.IsCancellationRequested)
        {
            return (false, puzzle);
        }

        if (_clues != cluesToLeave || _minimal != minimal || ! solvedPuzzle.AsSpan().SequenceEqual(_solution))
        {
            StartSearch(solvedPuzzle, cluesToLeave, minimal);
        }

        while (Search())
        {
            BuildPuzzle(puzzle, minimal);

            var clues = minimal
                ? PuzzleMinimiser.Minimise(puzzle, _solution, _solver, _random, cancellationToken)
                : cluesToLeave;

            Int128 mask = 0;

            for (var i = 0; i < 81; i++)
            {
                if (puzzle[i] != 0)
                {
                    mask |= CellBits[i];
                }
            }

            if (! _emitted.Add(mask))
            {
                continue;
            }

            var solver = new Solver();

            var result = solver.Solve(puzzle);

            if (! result.Solved)
            {
                return (false, puzzle);
            }

            if (clues < 23)
            {
                lock (FileLock)
                {
                    File.AppendAllLines(
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Sudoku.log"),
                        [$"{DateTime.Now:ddd d MMM HH:mm:ss}, {clues}er: {puzzle.FlattenPuzzle()} - Nodes: {_nodes}"]);
                }
            }

            return (true, puzzle);
        }

        LastSearchExhausted = _depth < 0 && ! cancellationToken.IsCancellationRequested;

        return (false, puzzle);
    }

    private void StartSearch(int[] solvedPuzzle, int cluesToLeave, bool minimal)
    {
        _solution = (int[]) solvedPuzzle.Clone();

        _clues = cluesToLeave;

        _minimal = minimal;

        _sets.Clear();

        _setLookup.Clear();

        _emitted.Clear();

        SeedTwoDigitSets();

        SeedWindowSets();

        _sets.Sort((a, b) => Int128.PopCount(a).CompareTo(Int128.PopCount(b)));

        _degreeTwoSets = UseHigherDegreePruning ? BuildDegreeTwoSets(_sets) : [];

        _levels[0].Clear();

        _levelSeen[0] = 0;

        _frames[0] = default;

        _depth = 0;
    }

    private bool Search()
    {
        while (_depth >= 0)
        {
            if (_cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            ref var frame = ref _frames[_depth];

            if (! frame.Entered)
            {
                if (_nodes >= _nodeLimit)
                {
                    return false;
                }

                _nodes++;

                var result = PrepareNode(_depth, frame.Chosen, frame.Excluded, _orders[_depth], out var count);

                // ReSharper disable once SwitchStatementHandlesSomeKnownEnumValuesWithDefault
                switch (result)
                {
                    case NodeResult.Pruned:
                        _depth--;
                        continue;

                    case NodeResult.Found:
                        _depth--;
                        return true;

                    case NodeResult.Branch:
                        frame.Entered = true;
                        frame.Count = count;
                        frame.Next = 0;
                        break;
                }
            }

            if (frame.Next >= frame.Count)
            {
                _depth--;
                continue;
            }

            var bit = CellBits[_orders[_depth][frame.Next++]];

            var unhit = _levels[_depth];

            var child = _levels[_depth + 1];

            child.Clear();

            for (var i = 0; i < unhit.Count; i++)
            {
                if ((unhit[i] & bit) == 0)
                {
                    child.Add(unhit[i]);
                }
            }

            _levelSeen[_depth + 1] = _levelSeen[_depth];

            _frames[_depth + 1] = new SearchFrame
            {
                Chosen = frame.Chosen | bit,
                Excluded = frame.Excluded
            };

            frame.Excluded |= bit;

            _depth++;
        }

        return false;
    }

    private NodeResult PrepareNode(int depth, Int128 chosen, Int128 excluded, Span<int> order, out int orderCount)
    {
        orderCount = 0;

        var unhit = _levels[depth];

        Span<int> score = stackalloc int[81];

        Span<Int128> packedSets = stackalloc Int128[81];

        while (true)
        {
            while (_levelSeen[depth] < _sets.Count)
            {
                var learned = _sets[_levelSeen[depth]++];

                if ((learned & chosen) == 0)
                {
                    var learnedSize = Int128.PopCount(learned);

                    var position = unhit.Count;

                    while (position > 0 && Int128.PopCount(unhit[position - 1]) > learnedSize)
                    {
                        position--;
                    }

                    unhit.Insert(position, learned);
                }
            }

            Int128 best = 0;

            var bestSize = int.MaxValue;

            Int128 packed = 0;

            var packing = 0;

            var sets = CollectionsMarshal.AsSpan(unhit);

            for (var i = 0; i < sets.Length; i++)
            {
                var available = sets[i] & ~excluded;

                var size = (int) Int128.PopCount(available);

                if (size == 0)
                {
                    return NodeResult.Pruned;
                }

                if (size < bestSize)
                {
                    best = available;

                    bestSize = size;
                }

                if ((available & packed) == 0)
                {
                    packed |= available;

                    if (UseHigherDegreePruning)
                    {
                        packedSets[packing] = available;
                    }

                    packing++;
                }
            }

            if (depth + packing > _clues)
            {
                return NodeResult.Pruned;
            }

            if (UseHigherDegreePruning && packing > 0 &&
                (depth + packing == _clues
                    ? HigherDegreeContradiction(chosen, packedSets[..packing], sets)
                    : depth + packing == _clues - 1 &&
                      HigherDegreePackingContradiction(chosen, excluded, packedSets[..packing])))
            {
                HigherDegreePrunes++;

                return NodeResult.Pruned;
            }

            if (bestSize == int.MaxValue)
            {
                for (var i = 0; i < 81; i++)
                {
                    _scratch[i] = (chosen & CellBits[i]) != 0 ? _solution[i] : 0;
                }

                if (! _solver.TryFindAlternative(_scratch, _solution, out var differences))
                {
                    _found = chosen;

                    return NodeResult.Found;
                }

                AddSet(Minimise(differences));

                continue;
            }

            orderCount = 0;

            var remainingCells = best;

            while (remainingCells != 0)
            {
                order[orderCount++] = (int) Int128.TrailingZeroCount(remainingCells);

                remainingCells &= remainingCells - 1;
            }

            for (var i = orderCount - 1; i > 0; i--)
            {
                var j = _random.Next(i + 1);

                (order[i], order[j]) = (order[j], order[i]);
            }

            for (var o = 0; o < orderCount; o++)
            {
                var cellBit = CellBits[order[o]];

                var covered = 0;

                for (var i = 0; i < unhit.Count; i++)
                {
                    if ((unhit[i] & cellBit) != 0)
                    {
                        covered++;
                    }
                }

                score[o] = covered;
            }

            for (var i = 1; i < orderCount; i++)
            {
                var cellValue = order[i];

                var scoreValue = score[i];

                var j = i - 1;

                while (j >= 0 && score[j] < scoreValue)
                {
                    order[j + 1] = order[j];

                    score[j + 1] = score[j];

                    j--;
                }

                order[j + 1] = cellValue;

                score[j + 1] = scoreValue;
            }

            return NodeResult.Branch;
        }
    }

    private static Int128[] BuildDegreeTwoSets(List<Int128> sets)
    {
        var lookup = new HashSet<Int128>();

        var count = Math.Min(sets.Count, DegreeTwoSeedLimit);

        for (var i = 0; i < count; i++)
        {
            var a = sets[i];

            for (var j = i + 1; j < count; j++)
            {
                var b = sets[j];

                var intersection = a & b;

                if (intersection == 0)
                {
                    continue;
                }

                for (var k = j + 1; k < count; k++)
                {
                    var c = sets[k];

                    if ((intersection & c) != 0 || (a & c) == 0 || (b & c) == 0)
                    {
                        continue;
                    }

                    lookup.Add(a | b | c);
                }
            }
        }

        var result = new List<Int128>(DegreeTwoSetLimit);

        foreach (var mask in lookup.OrderBy(Int128.PopCount).ThenBy(mask => mask))
        {
            if (result.Any(smaller => (smaller & mask) == smaller))
            {
                continue;
            }

            result.Add(mask);

            if (result.Count == DegreeTwoSetLimit)
            {
                break;
            }
        }

        return [.. result];
    }

    private static bool HigherDegreeContradiction(Int128 _, ReadOnlySpan<Int128> packedSets, ReadOnlySpan<Int128> unhit)
    {
        Int128 available = 0;

        foreach (var mask in packedSets)
        {
            available |= mask;
        }

        Span<Int128> domains = stackalloc Int128[packedSets.Length];

        packedSets.CopyTo(domains);

        Span<int> groupByCell = stackalloc int[81];

        for (var group = 0; group < packedSets.Length; group++)
        {
            var bits = packedSets[group];

            while (bits != 0)
            {
                groupByCell[(int) Int128.TrailingZeroCount(bits)] = group;

                bits &= bits - 1;
            }
        }

        foreach (var set in unhit)
        {
            var candidates = set & available;

            if (candidates == 0)
            {
                return true;
            }

            var group = groupByCell[(int) Int128.TrailingZeroCount(candidates)];

            if ((candidates & packedSets[group]) == candidates)
            {
                domains[group] &= candidates;

                if (domains[group] == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool HigherDegreePackingContradiction(Int128 chosen, Int128 excluded, ReadOnlySpan<Int128> packedSets)
    {
        Int128 occupied = 0;

        foreach (var mask in packedSets)
        {
            occupied |= mask;
        }

        Span<Int128> groups = stackalloc Int128[packedSets.Length];

        packedSets.CopyTo(groups);

        Int128 upgraded = 0;

        foreach (var region in _degreeTwoSets)
        {
            if ((region & chosen) != 0)
            {
                continue;
            }

            var candidates = region & ~excluded;

            if ((candidates & upgraded) != 0)
            {
                continue;
            }

            var overlap = candidates & occupied;

            if (overlap == 0)
            {
                return true;
            }

            for (var i = 0; i < groups.Length; i++)
            {
                var group = groups[i];

                if ((group & overlap) == 0)
                {
                    continue;
                }

                if ((group & overlap) == overlap)
                {
                    if (upgraded != 0)
                    {
                        return true;
                    }

                    occupied = (occupied & ~group) | candidates;

                    groups[i] = 0;

                    upgraded = candidates;
                }

                break;
            }
        }

        return false;
    }

    private Int128 Minimise(Int128 set)
    {
        for (var i = 0; i < 81; i++)
        {
            _scratch[i] = (set & CellBits[i]) == 0 ? _solution[i] : 0;
        }

        for (var i = 0; i < 81; i++)
        {
            if ((set & CellBits[i]) == 0)
            {
                continue;
            }

            _scratch[i] = _solution[i];

            if (_solver.TryFindAlternative(_scratch, _solution, out var smaller))
            {
                var dropped = set & ~smaller;

                while (dropped != 0)
                {
                    var cell = (int) Int128.TrailingZeroCount(dropped);

                    _scratch[cell] = _solution[cell];

                    dropped &= dropped - 1;
                }

                set = smaller;
            }
            else
            {
                _scratch[i] = 0;
            }
        }

        return set;
    }

    private void SeedTwoDigitSets()
    {
        for (var cell = 0; cell < 81; cell++)
        {
            var digit = _solution[cell];

            var row = UnitTables.CellRow(cell);

            var column = UnitTables.CellColumn(cell);

            var box = UnitTables.CellBox(cell);

            _position[digit, row] = cell;

            _position[digit, 9 + column] = cell;

            _position[digit, 18 + box] = cell;
        }

        for (var a = 1; a < 10; a++)
        {
            for (var b = a + 1; b < 10; b++)
            {
                Int128 seen = 0;

                for (var start = 0; start < 81; start++)
                {
                    if (_solution[start] != a || (seen & CellBits[start]) != 0)
                    {
                        continue;
                    }

                    var component = CellBits[start];

                    var top = 0;

                    _stack[top++] = start;

                    while (top > 0)
                    {
                        var cell = _stack[--top];

                        var other = _solution[cell] == a ? b : a;

                        for (var house = 0; house < 3; house++)
                        {
                            var unit = house switch
                            {
                                0 => UnitTables.CellRow(cell),
                                1 => 9 + UnitTables.CellColumn(cell),
                                _ => 18 + UnitTables.CellBox(cell)
                            };

                            var next = _position[other, unit];

                            if ((component & CellBits[next]) == 0)
                            {
                                component |= CellBits[next];

                                _stack[top++] = next;
                            }
                        }
                    }

                    seen |= component;

                    if (Int128.PopCount(component) <= 12)
                    {
                        AddSet(component);
                    }
                }
            }
        }
    }

    private void BuildPuzzle(int[] puzzle, bool minimal)
    {
        var count = 0;

        for (var i = 0; i < 81; i++)
        {
            if ((_found & CellBits[i]) != 0)
            {
                puzzle[i] = _solution[i];

                count++;
            }
            else
            {
                puzzle[i] = 0;
            }
        }

        if (minimal)
        {
            return;
        }

        while (count < _clues)
        {
            var cell = _random.Next(81);

            if (puzzle[cell] != 0)
            {
                continue;
            }

            puzzle[cell] = _solution[cell];

            count++;
        }
    }

    private void AddSet(Int128 set)
    {
        if (_setLookup.Add(set))
        {
            _sets.Add(set);
        }
    }

    private static Int128[] BuildHouseMasks()
    {
        var masks = new Int128[27];

        for (var cell = 0; cell < 81; cell++)
        {
            masks[UnitTables.CellRow(cell)] |= CellBits[cell];

            masks[9 + UnitTables.CellColumn(cell)] |= CellBits[cell];

            masks[18 + UnitTables.CellBox(cell)] |= CellBits[cell];
        }

        return masks;
    }

    private Int128 CreateWindow(int index)
    {
        Int128 window = 0;

        if (index < 6)
        {
            var first = index < 3 ? index * 3 : 9 + (index - 3) * 3;

            for (var i = 0; i < 3; i++)
            {
                window |= HouseMasks[first + i];
            }

            return window;
        }

        var houses = 2 + _random.Next(3);

        for (var i = 0; i < houses; i++)
        {
            window |= HouseMasks[_random.Next(27)];
        }

        return window;
    }

    private void SeedWindowSets()
    {
        for (var w = 0; w < WindowCount; w++)
        {
            var window = CreateWindow(w);

            Int128 fixedCells = 0;

            while (true)
            {
                for (var i = 0; i < 81; i++)
                {
                    _window[i] = (window & CellBits[i]) != 0 && (fixedCells & CellBits[i]) == 0 ? 0 : _solution[i];
                }

                if (! _solver.TryFindAlternative(_window, _solution, out var differences))
                {
                    break;
                }

                var set = Minimise(differences);

                if (Int128.PopCount(set) <= 12)
                {
                    AddSet(set);
                }

                var skip = _random.Next((int) Int128.PopCount(set));

                var bits = set;

                for (var i = 0; i < skip; i++)
                {
                    bits &= bits - 1;
                }

                fixedCells |= CellBits[(int) Int128.TrailingZeroCount(bits)];
            }
        }
    }

    public bool CreateSolvedPuzzle(Span<int> puzzle, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 81; i++)
        {
            puzzle[i] = 0;
        }

        InitialiseCandidates();

        return CreateSolvedPuzzle(puzzle, 0, cancellationToken);
    }

    private bool CreateSolvedPuzzle(Span<int> puzzle, int cell, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (cell == 81)
        {
            return true;
        }

        var offset = cell * 9;

        var count = _candidateCounts[cell];

        while (count > 0)
        {
            var candidateIndex = _random.Next(count);

            var candidate = _candidates[offset + candidateIndex];

            _candidates[offset + candidateIndex] = _candidates[offset + count - 1];

            count--;

            puzzle[cell] = candidate;

            if (puzzle.IsValidSudoku(cell) && CreateSolvedPuzzle(puzzle, cell + 1, cancellationToken))
            {
                return true;
            }
        }

        puzzle[cell] = 0;

        for (var i = 0; i < 9; i++)
        {
            _candidates[offset + i] = i + 1;
        }

        _candidateCounts[cell] = 9;

        return false;
    }

    private void InitialiseCandidates()
    {
        for (var i = 0; i < 81; i++)
        {
            for (var j = 0; j < 9; j++)
            {
                _candidates[i * 9 + j] = j + 1;
            }

            _candidateCounts[i] = 9;
        }
    }
}