namespace Sudoku;

public static class PuzzleMinimiser
{
    public static int Minimise(int[] puzzle, int[] solution, Solver solver, Random random, CancellationToken cancellationToken)
    {
        Span<int> cells = stackalloc int[81];

        var count = 0;

        for (var i = 0; i < 81; i++)
        {
            if (puzzle[i] != 0)
            {
                cells[count++] = i;
            }
        }

        var indices = cells[..count];

        random.Shuffle(indices);

        var remaining = count;

        foreach (var cell in indices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var value = puzzle[cell];

            puzzle[cell] = 0;

            if (solver.TryFindAlternative(puzzle, solution, out _))
            {
                puzzle[cell] = value;
            }
            else
            {
                remaining--;
            }
        }

        return remaining;
    }
}