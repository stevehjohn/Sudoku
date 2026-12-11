namespace Sudoku;

public interface IGenerator
{
    (bool Succeeded, int[] Puzzle) Generate(int[] solvedPuzzle, int cluesToLeave, bool minimal, CancellationToken cancellationToken);

    public bool CreateSolvedPuzzle(Span<int> puzzle, CancellationToken cancellationToken);
    
    public bool LastSearchExhausted => false;
}