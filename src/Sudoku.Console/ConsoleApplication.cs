using System.Diagnostics;
using System.IO.Compression;
using System.Runtime;
using Sudoku.Extensions;

namespace Sudoku.Console;

public class ConsoleApplication
{
    private List<string> _files;

    private StreamWriter _writer;

    private int[] _lastPuzzle;

    private int _target;

    private int _count;

    public void Run()
    {
        System.Console.Title = "Sudoku";

        while (true)
        {
            Clear();

            EnumeratePuzzleFiles();

            Out("Please select the puzzle set to solve or an option below:");

            Out();

            var count = 1;

            foreach (var file in _files)
            {
                var name = Path.GetFileName(file);

                name = name[..name.IndexOf('.')];

                Out($"  {count,2}: {name}");

                count++;
            }

            Out();

            Out("   B: Generate tree branch diagram for last most steps");

            Out("   V: Visualise last most steps");

            Out("   L: See log of last most steps");

            Out("   E: Enter manually");

            Out("   C: Canonise puzzle");

            Out("   F: Canonise file");

            Out("   S: Sort file");

            Out("   I: Create isomorphs");

            Out("   T: Test suite");

            Out("   G: Generate puzzles");

            Out("   M: Generate minimal puzzles");

            Out("   R: Generate puzzles, custom thread count");

            Out("   Q: Exit application\n");

            while (true)
            {
                var response = In().ToLowerInvariant().Trim();

                if (int.TryParse(response, out var id))
                {
                    if (id > _files.Count)
                    {
                        Out();

                        Out("Invalid puzzle set number, please try again.\n");

                        continue;
                    }

                    SolvePuzzles(id - 1);

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "q")
                {
                    Out();

                    Out("Thanks for playing. Bye.\n");

                    return;
                }

                if (response == "b")
                {
                    TreeMostSteps();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "v")
                {
                    VisualiseMostSteps();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "l")
                {
                    DumpMostStepsLog();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "t")
                {
                    RunTestSuite();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "e")
                {
                    SolveUserPuzzle();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "c")
                {
                    CanonisePuzzle();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "f")
                {
                    CanoniseFile();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "s")
                {
                    SortFile();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "i")
                {
                    CreateIsomorphs();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "g")
                {
                    GeneratePuzzles();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "m")
                {
                    GenerateMinimalPuzzles();

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                if (response == "r")
                {
                    GeneratePuzzles(true);

                    Out();

                    Out("Press any key to continue.");

                    System.Console.ReadKey();

                    break;
                }

                Out();

                Out("Unknown command, please try again.\n");
            }
        }
    }

    private static void TreeMostSteps()
    {
        System.Console.Clear();

        var puzzle = LoadPuzzles($"{FileHelper.GetPuzzlesPath()}/Most Steps.txt")[0];

        var filename = $"Tree {DateTime.UtcNow:yy-MM-dd hh-mm-ss}";

        TreeGenerator.Generate(puzzle.Puzzle, filename);

        Out($"Tree file saved to {filename}.html");

        Process.Start(new ProcessStartInfo
        {
            FileName = $"{filename}.html",
            UseShellExecute = true
        });
    }

    private static void DumpMostStepsLog()
    {
        System.Console.Clear();

        var puzzle = LoadPuzzles($"{FileHelper.GetPuzzlesPath()}/Most Steps.txt")[0];

        puzzle.Puzzle.DumpToConsole(1);

        var solver = new Solver(HistoryType.AllSteps, SolveMethod.FindFirst);

        var result = solver.Solve(puzzle.Puzzle);

        Out();

        result.LogToConsole();

        Out();

        Out($"Solved in {result.ElapsedMicroseconds:N0}μs with {result.History.Count:N0} steps taken.\n");

        result.DumpToConsole(1);
    }

    private static void VisualiseMostSteps()
    {
        var puzzle = LoadPuzzles($"{FileHelper.GetPuzzlesPath()}/Most Steps.txt")[0];

        var solver = new Solver(HistoryType.AllSteps, SolveMethod.FindFirst);

        var result = solver.Solve(puzzle.Puzzle);

        var visualiser = new ConsoleSolveVisualiser(puzzle.Puzzle, result);

        visualiser.Visualise(1, 1);
    }

    private void GenerateMinimalPuzzles()
    {
        System.Console.Write("\n Maximum clues to leave (17 - 72): ");

        var response = System.Console.ReadLine();

        if (! int.TryParse(response, out var clues) || clues is < 17 or > 72)
        {
            Out("\n Invalid input.");

            return;
        }

        System.Console.Write("\n Total number of puzzles to generate (0 to keep churning): ");

        response = System.Console.ReadLine();

        if (! int.TryParse(response, out var puzzles))
        {
            Out("\n Invalid input.");

            return;
        }

        System.Console.Write("\n Threads to use (0 for default, 3/4 of processor count): ");

        response = System.Console.ReadLine();

        if (! int.TryParse(response, out var threads))
        {
            Out("\n Invalid input.");

            return;
        }

        GeneratePuzzles(clues, puzzles, 0, true, threads);
    }

    private void GeneratePuzzles(bool customThreads = false)
    {
        System.Console.Write("\n Clues to leave (17 - 72): ");

        var response = System.Console.ReadLine();

        if (! int.TryParse(response, out var clues) || clues is < 17 or > 72)
        {
            Out("\n Invalid input.");

            return;
        }

        System.Console.Write("\n Total number of puzzles to generate: ");

        response = System.Console.ReadLine();

        if (! int.TryParse(response, out var puzzles))
        {
            Out("\n Invalid input.");

            return;
        }

        System.Console.Write("\n Number of isomorphs to generate: ");

        response = System.Console.ReadLine();

        if (! int.TryParse(response, out var isomorphs))
        {
            Out("\n Invalid input.");

            return;
        }

        var threads = 0;

        if (customThreads)
        {
            System.Console.Write("\n Number of threads to use: ");

            response = System.Console.ReadLine();

            if (! int.TryParse(response, out threads))
            {
                Out("\n Invalid input.");

                return;
            }
        }

        GeneratePuzzles(clues, puzzles, isomorphs, false, threads);
    }

    private void GeneratePuzzles(int clues, int puzzleCount, int isomorphCount, bool minimal, int threads)
    {
        System.Console.Clear();

        System.Console.Title = "Sudoku";

        var stopwatch = Stopwatch.StartNew();

        System.Console.CursorVisible = false;

        var filename = $"{FileHelper.GetPuzzlesPath()}/Generated.txt";

        if (File.Exists(filename))
        {
            File.Delete(filename);
        }

        Out($"\n {DateTime.Now:ddd d MMM HH:mm:ss}: Generating {clues} clue puzzle{(puzzleCount != 1 ? "s" : string.Empty)}...\n");

        using var stream = new FileStream(filename, FileMode.Create);

        _target = puzzleCount;

        _count = 0;

        using (_writer = new StreamWriter(stream))
        {
            _writer.AutoFlush = true;

            var oldMode = GCSettings.LatencyMode;

            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

            BulkGenerator.Generate(puzzleCount, clues, isomorphCount, minimal, PuzzleGenerated, threads);

            GCSettings.LatencyMode = oldMode;

            stopwatch.Stop();
        }

        if (puzzleCount > 1)
        {
            System.Console.WriteLine();
            System.Console.WriteLine();
            System.Console.WriteLine();
        }

        Out($"\n Puzzles have been written to {filename}.");

        var rate = puzzleCount / stopwatch.Elapsed.TotalSeconds;

        var rateText = rate < 1
            ? $"{stopwatch.Elapsed.TotalSeconds / puzzleCount:N2} second(s)/puzzle"
            : $"{puzzleCount / stopwatch.Elapsed.TotalSeconds:N2} puzzle(s)/second";

        Out($"\n {puzzleCount:N0} {clues} clue puzzle(s) generated in {stopwatch.Elapsed:dd\\.hh\\:mm\\:ss\\.fff}, {rateText}.");

        if (_lastPuzzle != null)
        {
            System.Console.WriteLine();

            System.Console.WriteLine(" Last puzzle:");

            System.Console.WriteLine();

            _lastPuzzle.DumpToConsole(1);
        }

        System.Console.CursorVisible = true;

        System.Console.Title = "Sudoku";
    }

    private void PuzzleGenerated(int[] puzzle)
    {
        _lastPuzzle = puzzle;

        _count++;

        var flattenedPuzzle = puzzle.FlattenPuzzle();

        _writer.WriteLine(flattenedPuzzle);

        var length = 0;
        
        var i = _target;
        
        while (i > 0)
        {
            i /= 10;
        
            length++;
        }

        System.Console.Title = $"Sudoku ({_count}/{(_target == 0 ? "∞" : _target.ToString())})";
        
        Out($"{DateTime.Now:ddd d MMM HH:mm:ss} ({_count.ToString().PadLeft(length)}/{(_target == 0 ? "∞" : _target.ToString())}):");
        
        System.Console.WriteLine();
        
        Out(flattenedPuzzle);
        
        if (_target > 1)
        {
            System.Console.CursorTop -= 3;
        }
    }

    private static void RunTestSuite()
    {
        // Easy, medium, hard, diabolical, min clues, benchmarks, 2m.
        var files = new[] { "Easy", "Medium", "Hard", "Diabolical", "Minimum Clues", "Benchmarks", "2 Million" };

        System.Console.Clear();

        System.Console.CursorVisible = false;

        System.Console.WriteLine();

        var stopwatch = Stopwatch.StartNew();

        System.Console.Write(" Warming up...");

        var solver = new BulkSolver(LoadPuzzles($"{FileHelper.GetPuzzlesPath()}/Easy.zip"));

        solver.Solve(true, true);

        System.Console.WriteLine("\n");

        foreach (var file in files)
        {
            System.Console.Write(" Loading...");

            solver = new BulkSolver(LoadPuzzles($"{FileHelper.GetPuzzlesPath()}/{file}.zip"));

            System.Console.CursorLeft = 0;

            System.Console.Write("                    ");

            System.Console.CursorLeft = 0;

            System.Console.Write($" {file}: ");

            solver.Solve(true);

            System.Console.CursorVisible = false;

            System.Console.WriteLine();
        }

        stopwatch.Stop();

        System.Console.WriteLine($" Tests run in {stopwatch.Elapsed.Minutes:N0}:{stopwatch.Elapsed.Seconds:D2}.{stopwatch.Elapsed.Milliseconds:N0}.");

        System.Console.CursorVisible = true;
    }

    private static void SolveUserPuzzle()
    {
        Out();

        Out("Please enter the puzzle flattened into one row.");

        Out();

        Out("E.g. ......6....59.....82....8....45........3........6..3.54...325..6..................\n");

        var puzzle = new int[81];

        var clues = 0;

        retry:
        System.Console.Write(" Puzzle: ");

        var line = System.Console.ReadLine();

        try
        {
            for (var i = 0; i < 81; i++)
            {
                // ReSharper disable once PossibleNullReferenceException
                if (line[i] == '.')
                {
                    continue;
                }

                puzzle[i] = line[i] - '0';

                clues++;
            }
        }
        catch
        {
            Out("");

            Out("That appears to be an invalid line. Please try again.\n");

            goto retry;
        }

        var puzzles = new (int[] Puzzle, int Clues)[1];

        puzzles[0].Puzzle = puzzle;

        puzzles[0].Clues = clues;

        var solver = new Solver();

        var result = solver.Solve(puzzles[0].Puzzle);

        if (! result.Solved || result.SolutionCount > 1)
        {
            Out();

            Out("The puzzle has more than one solution.");

            return;
        }

        var bulkSolver = new BulkSolver(puzzles);

        bulkSolver.Solve();
    }

    private static void CanonisePuzzle()
    {
        Out();

        Out("Please enter the puzzle flattened into one row.");

        Out();

        Out("E.g. ......6....59.....82....8....45........3........6..3.54...325..6..................\n");

        var puzzle = new int[81];

        retry:
        System.Console.Write(" Puzzle: ");

        var line = System.Console.ReadLine();

        try
        {
            for (var i = 0; i < 81; i++)
            {
                // ReSharper disable once PossibleNullReferenceException
                if (line[i] == '.')
                {
                    continue;
                }

                puzzle[i] = line[i] - '0';
            }
        }
        catch
        {
            Out();

            Out("That appears to be an invalid line. Please try again.\n");

            goto retry;
        }

        var canon = Canoniser.CanonisePuzzle(puzzle);

        Out();

        Out($"Canon: {canon.ToArray().FlattenPuzzle()}");
    }

    private static void CanoniseFile()
    {
        Out();

        Out("Please enter the path to the text file.");

        Out();

        retry:
        System.Console.Write(" Path: ");

        var path = System.Console.ReadLine();

        if (string.IsNullOrWhiteSpace(path) || ! Path.Exists(path))
        {
            Out();

            Out("That appears to be an invalid path. Please try again.\n");

            goto retry;
        }

        var lines = File.ReadAllLines(path);

        var outputPath = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} Canonised.txt");

        File.Delete(outputPath);

        foreach (var line in lines)
        {
            var puzzle = line.ParsePuzzle();

            var canon = Canoniser.CanonisePuzzle(puzzle);

            File.AppendAllLines(outputPath, [canon.FlattenPuzzle()]);

            Out(canon.FlattenPuzzle());
        }

        Out();

        Out($"Canonised file: {Path.GetFileName(outputPath)}");
    }

    private static void SortFile()
    {
        Out();

        Out("Please enter the path to the text file.");

        Out();

        retry:
        System.Console.Write(" Path: ");

        var path = System.Console.ReadLine();

        if (string.IsNullOrWhiteSpace(path) || ! Path.Exists(path))
        {
            Out();

            Out("That appears to be an invalid path. Please try again.\n");

            goto retry;
        }

        var lines = File.ReadAllLines(path);

        var count = lines.Length;

        lines = [.. lines.Distinct()];

        lines.Sort();

        var outputPath = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} Sorted.txt");

        File.Delete(outputPath);

        File.WriteAllLines(outputPath, lines);

        Out();

        foreach (var line in lines)
        {
            Out(line);
        }

        Out();

        Out($"Sorted file: {Path.GetFileName(outputPath)}. {count - lines.Length} duplicate(s) removed.");
    }

    private static void CreateIsomorphs()
    {
        Out();

        Out("Please enter the puzzle flattened into one row.");

        Out();

        Out("E.g. ......6....59.....82....8....45........3........6..3.54...325..6..................\n");

        var puzzle = new int[81];

        retry1:
        System.Console.Write(" Puzzle: ");

        var line = System.Console.ReadLine();

        try
        {
            for (var i = 0; i < 81; i++)
            {
                // ReSharper disable once PossibleNullReferenceException
                if (line[i] == '.')
                {
                    continue;
                }

                puzzle[i] = line[i] - '0';
            }
        }
        catch
        {
            Out();

            Out("That appears to be an invalid line. Please try again.\n");

            goto retry1;
        }

        Out();

        Out("How many isomorphs should be created?");

        Out();

        retry2:
        System.Console.Write(" Count: ");

        var countString = System.Console.ReadLine();

        int count;

        try
        {
            count = int.Parse(countString!);
        }
        catch
        {
            Out();

            Out("That appears to be an invalid line. Please try again.\n");

            goto retry2;
        }

        var isomorphs = IsomorphGenerator.CreateIsomorphs(puzzle, count, CancellationToken.None);

        Out();

        for (var i = 0; i < count; i++)
        {
            Out(isomorphs[i].FlattenPuzzle());
        }

        var filename = $"{FileHelper.GetPuzzlesPath()}/Generated.txt";

        File.WriteAllLines(filename, isomorphs.Select(i => i.FlattenPuzzle()));

        Out($"\n Puzzles have been written to {filename}.");
    }

    private void SolvePuzzles(int fileId)
    {
        Out();

        Out("Loading puzzles...");

        var solver = new BulkSolver(LoadPuzzles(_files[fileId]));

        solver.Solve();
    }

    private static (int[] Puzzle, int Clues)[] LoadPuzzles(string filename)
    {
        if (! filename.EndsWith('1'))
        {
            return LoadPuzzlesInternal(filename);
        }

        List<(int[] Puzzle, int Clues)> puzzles =
        [
            .. LoadPuzzlesInternal(filename)
        ];

        filename = $"{filename[..^1]}2";

        puzzles.AddRange(LoadPuzzlesInternal(filename));


        return [.. puzzles];
    }

    private static (int[] Puzzle, int Clues)[] LoadPuzzlesInternal(string filename)
    {
        if (Path.GetExtension(filename).Equals(".txt", StringComparison.InvariantCultureIgnoreCase))
        {
            var data = File.ReadAllLines(filename);

            return ParseData(data);
        }

        using var file = File.OpenRead(filename);

        using var zip = new ZipArchive(file, ZipArchiveMode.Read);

        var lines = new List<string>();

        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();

            using var reader = new StreamReader(stream);

            while (reader.ReadLine() is { } line)
            {
                if (line[0] == '\0')
                {
                    continue;
                }

                lines.Add(line);
            }
        }

        return ParseData([.. lines]);
    }

    private static (int[] Puzzle, int Clues)[] ParseData(string[] data)
    {
        var puzzles = new (int[] Puzzle, int Clues)[data.Length];

        var count = 0;

        foreach (var line in data)
        {
            var clues = 0;

            puzzles[count].Puzzle = new int[81];

            for (var i = 0; i < 81; i++)
            {
                var character = line[i];

                if (character is <= '0' or > '9')
                {
                    continue;
                }

                puzzles[count].Puzzle[i] = character - '0';

                if (character != '0')
                {
                    clues++;
                }
            }

            puzzles[count].Clues = clues;

            count++;
        }

        return puzzles;
    }

    private static void Out(string text = null)
    {
        if (text == null)
        {
            System.Console.WriteLine();
        }
        else
        {
            System.Console.WriteLine($" {text}");
        }
    }

    private static void Clear()
    {
        System.Console.Clear();

        System.Console.WriteLine();
    }

    private static string In()
    {
        System.Console.Write(" > ");

        return System.Console.ReadLine();
    }

    private void EnumeratePuzzleFiles()
    {
        _files = [.. Directory.EnumerateFiles(FileHelper.GetPuzzlesPath(), "*").Order()];

        _files.RemoveAll(f => f.Contains(".DS_"));

        _files.RemoveAll(f => f.EndsWith('2'));
    }
}