// ReSharper disable AccessToDisposedClosure

namespace Sudoku;

public static class BulkGenerator
{
    private static readonly Lock FileLock = new();

    public static void Generate(int quantity, int cluesToLeave, int isomorphCount, bool minimal, Action<int[]> callback, int threads = 0)
    {
        var workers = Math.Max(threads == 0 ? Environment.ProcessorCount / 2 : threads, 1);

        var count = 0;

        using var cancellationTokenSource = new CancellationTokenSource();

        var cancellationToken = cancellationTokenSource.Token;

        var tasks = new Task[workers];

        var callbackLock = new Lock();

        var solvedPuzzleReuseCount = cluesToLeave switch
        {
            < 18 => 1,
            < 22 => 10,
            < 25 => 100,
            _ => 1_000
        };

        if (cluesToLeave < 21)
        {
            lock (FileLock)
            {
                File.AppendAllLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Sudoku.log"), [$"{DateTime.Now:ddd d MMM HH:mm:ss}: Started search for {cluesToLeave} clue puzzle(s)."]);
            }
        }

        for (var i = 0; i < workers; i++)
        {
            IGenerator generator = cluesToLeave < 22 ? new HittingSetGenerator() : new Generator();
            
            tasks[i] = Task.Run(() =>
            {
                var puzzleUsages = -1;

                var puzzle = new int[81];

                while (! cancellationToken.IsCancellationRequested)
                {
                    if (Volatile.Read(ref count) >= quantity && quantity > 0)
                    {
                        cancellationTokenSource.Cancel();

                        break;
                    }

                    if (puzzleUsages < 0 || puzzleUsages >= solvedPuzzleReuseCount)
                    {
                        var solved = false;

                        while (! solved && ! cancellationToken.IsCancellationRequested)
                        {
                            solved = generator.CreateSolvedPuzzle(puzzle, cancellationToken);
                        }

                        puzzleUsages = 0;
                    }

                    var result = generator.Generate(puzzle, cluesToLeave, minimal, cancellationToken);

                    puzzleUsages++;

                    if (! result.Succeeded && generator.LastSearchExhausted)
                    {
                        puzzleUsages = solvedPuzzleReuseCount;
                    }

                    if (! result.Succeeded || cancellationToken.IsCancellationRequested)
                    {
                        continue;
                    }

                    puzzleUsages = solvedPuzzleReuseCount;

                    if (Interlocked.Increment(ref count) > quantity && quantity > 0)
                    {
                        cancellationTokenSource.Cancel();

                        break;
                    }

                    lock (callbackLock)
                    {
                        callback(result.Puzzle);
                    }

                    if (isomorphCount > 0 && ! cancellationToken.IsCancellationRequested)
                    {
                        var isomorphs = IsomorphGenerator.CreateIsomorphs(result.Puzzle, isomorphCount, cancellationToken);

                        for (var isomorph = 0; isomorph < isomorphCount; isomorph++)
                        {
                            if (Interlocked.Increment(ref count) > quantity && quantity > 0)
                            {
                                cancellationTokenSource.Cancel();

                                break;
                            }

                            lock (callbackLock)
                            {
                                callback(isomorphs[isomorph]);
                            }
                        }
                    }
                }
            }, CancellationToken.None);
        }

        Task.WaitAll(tasks, CancellationToken.None);
    }
}