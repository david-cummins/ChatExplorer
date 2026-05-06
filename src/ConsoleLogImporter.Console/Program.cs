using ChatLogImporter.Configuration;
using ChatLogImporter.Services;
using ChatLogImporter.Services.Splitter;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;

if (args.Length == 0 || IsHelpToken(args[0]))
{
    PrintGeneralHelp();
    return 0;
}

var verb = args[0];
var verbArgs = args.Skip(1).ToArray();
var verbNormalized = verb.ToLowerInvariant();

var options = new ImporterOptions();
var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables(prefix: "CHATEXPLORER_")
    .Build();

configuration.GetSection("Importer").Bind(options);

var force = false;
var createStructure = false;
var selectors = new List<string>();
for (var i = 0; i < verbArgs.Length; i++)
{
    switch (verbArgs[i])
    {
        case "--force":
            force = true;
            break;
        case "--file" when i + 1 < verbArgs.Length:
            selectors.Add(verbArgs[++i]);
            break;
        case "--data-root" when i + 1 < verbArgs.Length:
            options.DataRoot = verbArgs[++i];
            break;
        case "--create-structure":
            createStructure = true;
            break;
        case "--help" or "-h":
            PrintVerbHelp(verb);
            return 0;
        default:
            Console.WriteLine($"ERROR: Unknown option '{verbArgs[i]}' for verb '{verb}'.");
            PrintVerbHelp(verb);
            return 1;
    }
}

var serilogConfiguration = new LoggerConfiguration()
    .ReadFrom.Configuration(configuration);

using var loggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(
    serilogConfiguration.CreateLogger(),
    dispose: true);
var logger = loggerFactory.CreateLogger<ExportSplitter>();

switch (verbNormalized)
{
    case "split":
    {
        if (!ValidateOrCreateDataRoot(options, createStructure, out var validationError))
        {
            Console.WriteLine($"ERROR: {validationError}");
            return 1;
        }

        var splitter = new ExportSplitter(options, new ManifestStore(), logger);
        var result = await splitter.RunAsync(
            new SplitterRunRequest
            {
                Force = force,
                FileSelectors = selectors.Count == 0 ? null : selectors
            },
            CancellationToken.None);

        foreach (var m in result.Messages)
        {
            var prefix = m.Level switch
            {
                RunMessageLevel.Warning => "WARN: ",
                RunMessageLevel.Error => "ERROR: ",
                _ => ""
            };
            Console.WriteLine(prefix + m.Text);
        }

        return result.HadErrors ? 1 : 0;
    }
    case "normalize":
        Console.WriteLine("ERROR: Verb 'normalize' is not implemented yet.");
        return 1;
    default:
        Console.WriteLine($"ERROR: Unknown verb '{verb}'.");
        PrintGeneralHelp();
        return 1;
}

static void PrintGeneralHelp()
{
    Console.WriteLine("""
        ChatLogImporter pipeline console

        Usage:
          ChatLogImporter <verb> [options]

        Verbs:
          split                 Split raw ChatGPT export files from IncomingRaw to SplitRaw
          normalize             Reserved for future pipeline stage

        Run 'ChatLogImporter <verb> --help' for verb-specific options.
        """);
}

static void PrintVerbHelp(string verb)
{
    var normalized = verb.ToLowerInvariant();
    if (normalized == "normalize")
    {
        Console.WriteLine("""
            ChatLogImporter normalize

            Usage:
              ChatLogImporter normalize [--data-root <path>] [--create-structure] [--file <name-or-glob> ...]

            Shared options:
              --data-root <path>   Root directory for pipeline folders
              --create-structure   Create required data-root folders if missing
              --file <name-or-glob>  Input selector (literal or glob, repeatable)
              --help, -h           Show this help

            Status:
              This verb is reserved for a future pipeline stage and is not implemented yet.
            """);
        return;
    }

    if (normalized != "split")
    {
        PrintGeneralHelp();
        return;
    }

    Console.WriteLine("""
        ChatLogImporter split

        Usage:
          ChatLogImporter split [--data-root <path>] [--create-structure] [--force] [--file <name-or-glob> ...]

        Shared options:
          --data-root <path>   Root directory for pipeline folders
          --create-structure   Create required data-root folders if missing

        Split options:
          --force              Reprocess selected files even if already in manifest (removes prior outputs)
          --file <name-or-glob>  IncomingRaw selector (literal or glob, repeatable)
          --help, -h           Show this help

        Configuration is merged from appsettings.json (section 'Splitter') and environment variables (prefix CHATEXPLORER_).
        """);
}

static bool IsHelpToken(string token) =>
    token is "--help" or "-h" or "help";

static bool ValidateOrCreateDataRoot(ImporterOptions options, bool createStructure, out string error)
{
    var dataRoot = options.ResolveDataRoot();
    var requiredDirs = options.ResolveRequiredDirectories();

    if (!Directory.Exists(dataRoot))
    {
        if (!createStructure)
        {
            error = $"Data root '{dataRoot}' does not exist. Use --create-structure to initialize expected folders.";
            return false;
        }

        Directory.CreateDirectory(dataRoot);
    }

    var missing = requiredDirs.Where(d => !Directory.Exists(d)).ToList();
    if (missing.Count == 0)
    {
        error = string.Empty;
        return true;
    }

    if (!createStructure)
    {
        error =
            $"Data root '{dataRoot}' is missing required folder(s): {string.Join(", ", missing)}. Use --create-structure to create them.";
        return false;
    }

    foreach (var dir in missing)
        Directory.CreateDirectory(dir);

    error = string.Empty;
    return true;
}
