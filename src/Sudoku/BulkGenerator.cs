// ReSharper disable AccessToDisposedClosure

using System.Runtime.InteropServices;

namespace Sudoku;

public static partial class BulkGenerator
{
    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(ref LastInputInfo info);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetTickCount();

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial double CGEventSourceSecondsSinceLastEventType(int stateId, uint eventType);

    private static readonly Lock FileLock = new();

    public static void Generate(int quantity, int cluesToLeave, int isomorphCount, bool minimal, Action<int[]> callback, int threads = 0)
    {
        var workers = Math.Max(threads == 0 ? Environment.ProcessorCount * 3 / 4 : threads, 1);

        var count = 0;

        using var cancellationTokenSource = new CancellationTokenSource();

        var cancellationToken = cancellationTokenSource.Token;

        var tasks = new Task[workers];

        var callbackLock = new Lock();

        var solvedPuzzleReuseCount = cluesToLeave switch
        {
            < 18 => 10,
            < 22 => 50,
            < 25 => 100,
            _ => 1_000
        };

        lock (FileLock)
        {
            File.AppendAllLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Sudoku.log"), [$"{DateTime.Now:ddd d MMM HH:mm:ss}: Started search for {cluesToLeave} clue puzzle(s)."]);
        }

        for (var i = 0; i < workers; i++)
        {
            IGenerator generator = cluesToLeave < 24 ? new HittingSetGenerator() : new Generator();

            var quietWorkers = Math.Min(workers, 4);

            var workerIndex = i;

            tasks[i] = Task.Run(async () =>
            {
                var nextIdleCheck = 0L;

                var puzzleUsages = -1;

                var puzzle = new int[81];

                while (! cancellationToken.IsCancellationRequested)
                {
                    if (OperatingSystem.IsMacOS() && workerIndex >= quietWorkers && Environment.TickCount64 >= nextIdleCheck)
                    {
                        if (GetIdleSeconds() < 300)
                        {
                            try
                            {
                                await Task.Delay(1000, cancellationToken);
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                break;
                            }

                            continue;
                        }

                        nextIdleCheck = Environment.TickCount64 + 1000;
                    }

                    if (Volatile.Read(ref count) >= quantity && quantity > 0)
                    {
                        await cancellationTokenSource.CancelAsync();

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

                    if (Interlocked.Increment(ref count) > quantity && quantity > 0)
                    {
                        await cancellationTokenSource.CancelAsync();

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
                                await cancellationTokenSource.CancelAsync();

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

    private static double GetIdleSeconds()
    {
        if (OperatingSystem.IsMacOS())
        {
            return CGEventSourceSecondsSinceLastEventType(0, uint.MaxValue);
        }

        if (OperatingSystem.IsWindows())
        {
            var info = new LastInputInfo
            {
                Size = (uint) Marshal.SizeOf<LastInputInfo>()
            };

            return GetLastInputInfo(ref info) != 0
                ? unchecked(GetTickCount() - info.Time) / 1000.0
                : 0;
        }

        return double.PositiveInfinity;
    }
}