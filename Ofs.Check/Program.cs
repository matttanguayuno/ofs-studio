using System.Text;
using Ofs.Core;
using Ofs.Core.Checking;
using Ofs.Core.GitHub;
using Ofs.Core.Sharing;

// ofs-check: the factory checker behind the GitHub Action in action.yml. See Usage below.

const string Usage = """
    ofs-check: checks Open Factory Spec factories, and says what changed.

    Usage: ofs-check [options] [folder ...]

    Every folder under the given ones (default: the whole repository) that holds a factory.yaml is
    checked: each file against the spec's schemas, plus the rules that span files.

    Options:
      --repo <dir>       The repository's root; folders are relative to it. Default: the current folder.
      --base <dir>       The same repository as it was (the base of a pull request): also report what changed.
      --report <file>    Write the report as Markdown, for a pull request comment or a job summary.
      --link <url>       Prefix that turns a file path into a link in the report,
                         such as https://github.com/<owner>/<repo>/blob/<commit>/
      --pull <url>       The pull request (https://github.com/<owner>/<repo>/pull/<n>): the report links to
                         its comparison in OFS Studio.
      --tree <url>       Without a pull request, the commit (https://github.com/<owner>/<repo>/tree/<commit>):
                         the report links to each factory in OFS Studio.
      --fail-on <level>  error (default), warning or never: when to exit with code 1.
      --no-borrow        Don't read borrowed parts (imports) from GitHub.
      -h, --help         Show this help.

    Borrowed parts are read from GitHub with the token in GITHUB_TOKEN or GH_TOKEN, if one is set.
    Inside GitHub Actions, each problem is also written as an annotation on its file.
    """;

Console.OutputEncoding = Encoding.UTF8;
string repo = ".", failOn = "error";
string? baseRoot = null, report = null, link = null, pull = null, tree = null;
var borrow = true;
var folders = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
    try
    {
        switch (args[i])
        {
            case "-h" or "--help":
                Console.WriteLine(Usage);
                return 0;
            case "--repo": repo = Next(); break;
            case "--base": baseRoot = Next(); break;
            case "--report": report = Next(); break;
            case "--link": link = Next(); break;
            case "--pull": pull = Next(); break;
            case "--tree": tree = Next(); break;
            case "--fail-on": failOn = Next(); break;
            case "--no-borrow": borrow = false; break;
            default:
                if (args[i].StartsWith('-')) throw new ArgumentException($"Unknown option {args[i]}.");
                folders.Add(args[i]);
                break;
        }
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine($"{ex.Message}\n\n{Usage}");
        return 2;
    }
}

if (failOn is not ("error" or "warning" or "never"))
{
    Console.Error.WriteLine($"--fail-on takes error, warning or never, not \"{failOn}\".");
    return 2;
}

if (!Directory.Exists(repo))
{
    Console.Error.WriteLine($"The folder {repo} doesn't exist.");
    return 2;
}

// Folders are relative to the repository (an absolute path works too).
var repoRoot = Path.GetFullPath(repo);
var searchPaths = folders.Count == 0 ? ["."] : folders.Select(f => Path.GetRelativePath(repoRoot, Path.GetFullPath(f, repoRoot))).ToList();

using var http = new HttpClient();
var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN") is { Length: > 0 } t ? t : Environment.GetEnvironmentVariable("GH_TOKEN");
var reader = borrow ? SharedParts.FromGitHub(new GitHubClient(http, token)) : null;
var checkedFactories = await FactoryChecker.CheckAsync(repoRoot, searchPaths, baseRoot is null ? null : Path.GetFullPath(baseRoot), reader);

// What people read in the job's log.
Console.WriteLine(CheckReport.Headline(checkedFactories).Replace("**", ""));
foreach (var f in checkedFactories)
{
    var state = f.IsRemoved ? "removed" : f.ErrorCount + f.WarningCount == 0 ? "valid" : $"{f.ErrorCount} error(s), {f.WarningCount} warning(s)";
    Console.WriteLine($"  {f.Where} ({f.Name}): {state}{(f.IsNew ? ", new" : "")}{(f.Comparison is { IsEmpty: false } c ? $", {c.Items.Count} change(s)" : "")}");
    foreach (var d in f.Problems.Where(d => d.Severity != Severity.Info))
    {
        Console.WriteLine($"    {(d.Severity == Severity.Error ? "error  " : "warning")} {f.RepoPath(d.FilePath) ?? d.FilePath ?? ""}{(d.Line > 0 ? $":{d.Line}" : "")}  {d.Message}");
    }
}

if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true")
{
    foreach (var line in checkedFactories.SelectMany(CheckReport.Annotations)) Console.WriteLine(line);
}

if (report is not null)
{
    var dir = Path.GetDirectoryName(Path.GetFullPath(report));
    if (dir is not null) Directory.CreateDirectory(dir);
    var options = new ReportOptions
    {
        FileLinkBase = link,
        StudioLink = pull is { Length: > 0 } ? f => CheckReport.StudioLinkTo(pull, f.Folder)
            : tree is { Length: > 0 } ? f => CheckReport.StudioLinkTo($"{tree.TrimEnd('/')}/{f.Folder}".TrimEnd('/'), null)
            : null,
    };
    await File.WriteAllTextAsync(report, CheckReport.Markdown(checkedFactories, options));
}

var errors = checkedFactories.Sum(f => f.ErrorCount);
var warnings = checkedFactories.Sum(f => f.WarningCount);

// For the GitHub Action's outputs.
if (Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } outputs)
{
    await File.AppendAllTextAsync(outputs, $"errors={errors}\nwarnings={warnings}\n");
}
return failOn switch
{
    "error" when errors > 0 => 1,
    "warning" when errors + warnings > 0 => 1,
    _ => 0,
};
