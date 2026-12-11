using System.Numerics;
using Sudoku.Extensions;

namespace Sudoku;

public class Generator : IGenerator
{
    private readonly int[] _candidates = new int[729];

    private readonly int[] _candidateCounts = new int[81];

    private readonly Solver _solver = new();

    private readonly List<int> _filledCells = [];

    private readonly Random _random;

    private readonly int[] _failed = new int[81];

    private readonly int[] _failedDepth = new int[81];

    private readonly int[] _originalPuzzle = new int[81];

    private readonly int[] _digitCounts = new int[10];

    private static readonly Lock FileLock = new();

    private int _failedStamp;

    private int _uniqueDigits;

    private readonly HashSet<Int128> _unavoidableSets = [];

    private readonly List<Int128>[] _setsByCell = [.. Enumerable.Range(0, 81).Select(_ => new List<Int128>())];

    private Int128 _mask;

    private int _uniquenessChecks;

    private int _removalFailures;

    public Generator()
    {
        _random = new Random();
    }

    public Generator(int seed)
    {
        _random = new Random(seed);
    }

    public (bool Succeeded, int[] Puzzle) Generate(int cluesToLeave, bool minimal)
    {
        return Generate(cluesToLeave, minimal, CancellationToken.None);
    }

    public (bool Succeeded, int[] Puzzle) Generate(int cluesToLeave, bool minimal, CancellationToken cancellationToken)
    {
        var puzzle = CreateSolvedPuzzle();

        return Generate(puzzle, cluesToLeave, minimal, cancellationToken);
    }

    public (bool Succeeded, int[] Puzzle) Generate(int[] solvedPuzzle, int cluesToLeave, bool minimal, CancellationToken cancellationToken)
    {
        var puzzle = new int[81];

        solvedPuzzle.AsSpan().CopyTo(puzzle);

        solvedPuzzle.AsSpan().CopyTo(_originalPuzzle);

        var puzzleUseCount = 0;

        ClearUnavoidableSets();

        _uniquenessChecks = 0;

        _removalFailures = 0;

        while (! cancellationToken.IsCancellationRequested)
        {
            InitialiseDigitCounts();
            
            if (minimal)
            {
                var remaining = PuzzleMinimiser.Minimise(puzzle, _originalPuzzle, _solver, _random, cancellationToken);

                if (remaining <= cluesToLeave)
                {
                    return (true, puzzle);
                }
            }
            else if (RemoveCells(puzzle, 81 - cluesToLeave, cluesToLeave, cancellationToken) == RemoveResult.Success)
            {
                return (true, puzzle);
            }
            
            if (RemoveCells(puzzle, 81 - cluesToLeave, cluesToLeave, cancellationToken) == RemoveResult.Success)
            {
                return (true, puzzle);
            }

            puzzleUseCount++;

            if (cluesToLeave < 22 && puzzleUseCount > 20)
            {
                puzzle = CreateSolvedPuzzle();

                puzzle.AsSpan().CopyTo(_originalPuzzle);

                puzzleUseCount = 0;
            }
            else
            {
                _originalPuzzle.AsSpan().CopyTo(puzzle);
            }
        }

        return (false, puzzle);
    }

    private void InitialiseDigitCounts()
    {
        for (var i = 1; i < 10; i++)
        {
            _digitCounts[i] = 9;
        }

        _uniqueDigits = 9;
    }

    public int[] CreateSolvedPuzzle()
    {
        ClearUnavoidableSets();

        var puzzle = new int[81];

        var solved = false;

        while (! solved)
        {
            solved = CreateSolvedPuzzle(puzzle, CancellationToken.None);
        }

        return puzzle;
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

    private RemoveResult RemoveCells(int[] puzzle, int cellsToRemove, int targetClues, CancellationToken cancellationToken)
    {
        _mask = (Int128.One << 81) - 1;

        CreateAndShuffleFilledCells();

        _failedStamp++;

        var result = RemoveCell(puzzle, cellsToRemove, targetClues, 0, cancellationToken);

        return result;
    }

    private RemoveResult RemoveCell(int[] puzzle, int cellsToRemove, int targetClues, int start, CancellationToken cancellationToken)
    {
        if (cellsToRemove == 0)
        {
            if (targetClues < 21)
            {
                lock (FileLock)
                {
                    File.AppendAllLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Sudoku.log"), [$"{DateTime.Now:ddd d MMM HH:mm:ss}, {targetClues}er: {puzzle.FlattenPuzzle()} - Uniqueness checks: {_uniquenessChecks:N0}, removal failures: {_removalFailures:N0}"]);
                }
            }

            return RemoveResult.Success;
        }

        if (_filledCells.Count - start < cellsToRemove)
        {
            _removalFailures++;

            return RemoveResult.Failure;
        }

        var filledCount = _filledCells.Count;

        outer: for (var i = start; i <= filledCount - cellsToRemove; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return RemoveResult.Cancelled;
            }

            var cellIndex = _filledCells[i];

            if (_failed[cellIndex] == _failedStamp && _failedDepth[cellIndex] >= start)
            {
                continue;
            }

            var cellValue = puzzle[cellIndex];

            if (_digitCounts[cellValue] == 1 && _uniqueDigits < 9)
            {
                continue;
            }

            var cellBit = Int128.One << cellIndex;

            foreach (var set in _setsByCell[cellIndex])
            {
                if ((set & _mask) == cellBit)
                {
                    continue outer;
                }
            }

            puzzle[cellIndex] = 0;

            _mask &= ~cellBit;

            _digitCounts[cellValue]--;

            if (_digitCounts[cellValue] == 0)
            {
                _uniqueDigits--;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return RemoveResult.Cancelled;
            }

            var removedCount = 81 - targetClues - cellsToRemove + 1;

            if (removedCount < 4)
            {
                var result = RemoveCell(puzzle, cellsToRemove - 1, targetClues, i + 1, cancellationToken);

                if (result != RemoveResult.Failure)
                {
                    return result;
                }
            }
            else
            {
                var (isUnique, set, differenceCount) = _solver.HasUniqueSolution(puzzle, _originalPuzzle, cellIndex);

                _uniquenessChecks++;

                if (isUnique)
                {
                    var result = RemoveCell(puzzle, cellsToRemove - 1, targetClues, i + 1, cancellationToken);

                    if (result != RemoveResult.Failure)
                    {
                        return result;
                    }
                }
                else if (differenceCount >= 4 && differenceCount <= 8)
                {
                    if (_unavoidableSets.Add(set))
                    {
                        IndexUnavoidableSet(set);
                    }
                }
            }

            puzzle[cellIndex] = cellValue;

            _mask |= Int128.One << cellIndex;

            _digitCounts[cellValue]++;

            if (_digitCounts[cellValue] == 1)
            {
                _uniqueDigits++;
            }

            _failed[cellIndex] = _failedStamp;

            _failedDepth[cellIndex] = start;
        }

        _removalFailures++;

        return RemoveResult.Failure;
    }

    private void IndexUnavoidableSet(Int128 set)
    {
        var bits = (UInt128) set;

        while (bits != 0)
        {
            var low = (ulong) bits;

            var cell = low != 0
                ? BitOperations.TrailingZeroCount(low) 
                : 64 + BitOperations.TrailingZeroCount((ulong) (bits >> 64));

            _setsByCell[cell].Add(set);

            bits &= bits - 1;
        }
    }

    private void CreateAndShuffleFilledCells()
    {
        _filledCells.Clear();

        for (var i = 0; i < 40; i++)
        {
            _filledCells.Add(i);
        }

        for (var left = 0; left < 39; left++)
        {
            var right = left + _random.Next(40 - left);

            (_filledCells[left], _filledCells[right]) = (_filledCells[right], _filledCells[left]);
        }

        for (var i = 39; i >= 0; i--)
        {
            _filledCells.Insert(i + 1, 80 - _filledCells[i]);
        }

        var centre = _random.Next(39) * 2;

        _filledCells.Insert(centre, 40);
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

    private void ClearUnavoidableSets()
    {
        _unavoidableSets.Clear();

        foreach (var sets in _setsByCell)
        {
            sets.Clear();
        }
    }
}