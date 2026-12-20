using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OfsStudio.Tests;

/// <summary>
/// A tiny in-memory GitHub: one repository whose branches each hold a set of text files. It can also take commits,
/// branches and pull requests, and make a fork (which shares the repository's commits, as on GitHub).
/// </summary>
public sealed class FakeGitHub : HttpMessageHandler
{
    public const string Api = "https://api.test";
    public const string Raw = "https://raw.test";

    public string Owner { get; init; } = "acme";

    public string Repo { get; init; } = "factory";

    public string DefaultBranch { get; init; } = "main";

    public bool IsPrivate { get; init; }

    public string? AcceptedToken { get; init; }

    /// <summary>Answers every API call with "rate limit exceeded".</summary>
    public bool RateLimited { get; set; }

    public Dictionary<string, Dictionary<string, string>> Branches { get; } = [];

    public Dictionary<int, (string Head, string Base, string Title)> Pulls { get; } = [];

    /// <summary>Branch → the branch whose current commit it started from (its merge base with anything else).</summary>
    public Dictionary<string, string> ForkedFrom { get; } = [];

    public List<string> Requests { get; } = [];

    /// <summary>Whether the token may push to the repository (when false, proposals go through a fork).</summary>
    public bool CanPush { get; set; } = true;

    /// <summary>The token's account, which owns the fork.</summary>
    public string User { get; init; } = "me";

    /// <summary>Set once the fork exists. Its branches are kept in <see cref="Branches"/> as <c>me:branch</c>.</summary>
    public bool Forked { get; private set; }

    /// <summary>Commits made through the API: id → its files, message and parent.</summary>
    public Dictionary<string, (Dictionary<string, string> Files, string Message, string Parent)> Commits { get; } = [];

    /// <summary>File modes other than 100644, by path.</summary>
    public Dictionary<string, string> Modes { get; } = [];

    /// <summary>What each new pull request was opened with.</summary>
    public List<JsonObject> PullRequestsOpened { get; } = [];

    private readonly Dictionary<string, string> _heads = [];
    private readonly Dictionary<string, Dictionary<string, string>> _trees = [];

    public static string ShaOf(string text) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));

    public string CommitOf(string branch) => _heads.TryGetValue(branch, out var head) ? head
        : ShaOf("commit:" + branch + ":" + string.Join("|", Branches[branch].OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));

    private string? BranchOfCommit(string sha) => Branches.Keys.FirstOrDefault(b => CommitOf(b) == sha);

    private Dictionary<string, string>? FilesOfCommit(string sha) =>
        Commits.TryGetValue(sha, out var c) ? c.Files : BranchOfCommit(sha) is { } b ? Branches[b] : null;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return Handle(request, body is { Length: > 0 } ? JsonNode.Parse(body)!.AsObject() : null);
    }

    private HttpResponseMessage Handle(HttpRequestMessage request, JsonObject? body)
    {
        var url = request.RequestUri!.ToString();
        Requests.Add(url);
        var auth = request.Headers.Authorization?.Parameter;
        var authorized = !IsPrivate || (auth is not null && auth == AcceptedToken);
        if (auth is not null && auth != AcceptedToken) return (Json(HttpStatusCode.Unauthorized, new { message = "Bad credentials" }));

        if (url.StartsWith(Raw, StringComparison.Ordinal))
        {
            // raw/{owner}/{repo}/{sha}/{path}
            var parts = url[(Raw.Length + 1)..].Split('/', 4);
            var branch = BranchOfCommit(parts[2]);
            var path = Uri.UnescapeDataString(parts[3]);
            if (IsPrivate || branch is null || !Branches[branch].TryGetValue(path, out var text)) return (new HttpResponseMessage(HttpStatusCode.NotFound));
            return (new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }

        if (RateLimited)
        {
            var limited = Json(HttpStatusCode.Forbidden, new { message = "API rate limit exceeded for 1.2.3.4." });
            limited.Headers.Add("x-ratelimit-remaining", "0");
            limited.Headers.Add("x-ratelimit-reset", "1700000000");
            return (limited);
        }

        if (request.Method != HttpMethod.Get && auth is null) return Json(HttpStatusCode.Unauthorized, new { message = "Requires authentication" });
        if (url == $"{Api}/user") return auth is null ? Json(HttpStatusCode.Unauthorized, new { message = "Requires authentication" }) : Json(HttpStatusCode.OK, new { login = User });

        var prefix = $"{Api}/repos/{Owner}/{Repo}";
        var forkPrefix = $"{Api}/repos/{User}/{Repo}";
        var inFork = Forked && url.StartsWith(forkPrefix, StringComparison.Ordinal);
        if (inFork) prefix = forkPrefix;
        if (!url.StartsWith(prefix, StringComparison.Ordinal) || !authorized) return (Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
        var rest = url[prefix.Length..];
        var query = rest.IndexOf('?');
        var route = query < 0 ? rest : rest[..query];
        if (request.Method != HttpMethod.Get) return Write(request.Method.Method, route, body!, inFork);

        if (route == "") return (Json(HttpStatusCode.OK, new
        {
            owner = new { login = inFork ? User : Owner }, name = Repo, default_branch = DefaultBranch, @private = IsPrivate,
            html_url = $"https://github.com/{(inFork ? User : Owner)}/{Repo}", permissions = new { push = inFork || (auth is not null && CanPush) },
        }));
        if (route == "/branches")
        {
            var page = rest.Contains("page=1") ? Branches.Keys.Select(b => new { name = b, commit = new { sha = CommitOf(b) } }).ToArray() : [];
            return (Json(HttpStatusCode.OK, page));
        }

        if (route.StartsWith("/pulls/", StringComparison.Ordinal) && int.TryParse(route["/pulls/".Length..], out var n) && Pulls.TryGetValue(n, out var pr))
        {
            return Json(HttpStatusCode.OK, PullJson(n, pr.Head, pr.Base, pr.Title));
        }

        if (route.StartsWith("/commits/", StringComparison.Ordinal))
        {
            var reference = Uri.UnescapeDataString(route["/commits/".Length..]);
            return (Branches.ContainsKey(reference)
                ? Json(HttpStatusCode.OK, new { sha = CommitOf(reference) })
                : Json(HttpStatusCode.NotFound, new { message = "No commit found for SHA: " + reference }));
        }

        if (route.StartsWith("/compare/", StringComparison.Ordinal))
        {
            var shas = route["/compare/".Length..].Split("...");
            var head = BranchOfCommit(shas[1]);
            var mergeBase = head is not null && ForkedFrom.TryGetValue(head, out var from) ? CommitOf(from) : shas[0];
            return (Json(HttpStatusCode.OK, new { merge_base_commit = new { sha = mergeBase } }));
        }

        if (route.StartsWith("/git/trees/", StringComparison.Ordinal))
        {
            var files = FilesOfCommit(route["/git/trees/".Length..]);
            if (files is null) return (Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
            var tree = files.Select(f => new { path = f.Key, type = "blob", sha = ShaOf(f.Value), size = Encoding.UTF8.GetByteCount(f.Value), mode = Modes.GetValueOrDefault(f.Key, "100644") }).ToArray();
            return (Json(HttpStatusCode.OK, new { sha = "t", tree, truncated = false }));
        }

        if (route.StartsWith("/git/commits/", StringComparison.Ordinal))
        {
            var sha = route["/git/commits/".Length..];
            var files = FilesOfCommit(sha);
            if (files is null) return Json(HttpStatusCode.NotFound, new { message = "Not Found" });
            var treeSha = "tree-" + sha;
            _trees[treeSha] = files;
            return Json(HttpStatusCode.OK, new { sha, tree = new { sha = treeSha } });
        }

        if (route.StartsWith("/git/blobs/", StringComparison.Ordinal))
        {
            var sha = route["/git/blobs/".Length..];
            var text = Branches.Values.SelectMany(b => b.Values).FirstOrDefault(t => ShaOf(t) == sha);
            return (text is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }

        return (Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
    }

    private object PullJson(int n, string head, string @base, string title)
    {
        var headRepo = head.Contains(':') ? $"{User}/{Repo}" : $"{Owner}/{Repo}";
        var headRef = head.Contains(':') ? head[(head.IndexOf(':') + 1)..] : head;
        return new
        {
            number = n, title, html_url = $"https://github.com/{Owner}/{Repo}/pull/{n}",
            head = new { @ref = headRef, sha = CommitOf(head), repo = new { full_name = headRepo } },
            @base = new { @ref = @base, sha = CommitOf(@base) },
        };
    }

    private HttpResponseMessage Write(string method, string route, JsonObject body, bool inFork)
    {
        if (!inFork && !CanPush && route != "/forks" && route != "/pulls") return Json(HttpStatusCode.NotFound, new { message = "Not Found" });
        var branchKey = (string name) => inFork ? $"{User}:{name}" : name;
        switch (method, route)
        {
            case ("POST", "/forks"):
                Forked = true;
                return Json(HttpStatusCode.Accepted, new { owner = new { login = User }, name = Repo, default_branch = DefaultBranch, @private = false, html_url = $"https://github.com/{User}/{Repo}" });

            case ("POST", "/git/trees"):
            {
                var files = new Dictionary<string, string>(_trees[(string)body["base_tree"]!]);
                foreach (var e in body["tree"]!.AsArray())
                {
                    var path = (string)e!["path"]!;
                    if (e["content"] is { } content) files[path] = (string)content!;
                    else files.Remove(path);
                    if ((string)e["mode"]! != "100644") Modes[path] = (string)e["mode"]!;
                }

                var sha = ShaOf("tree:" + string.Join("|", files.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
                _trees[sha] = files;
                return Json(HttpStatusCode.Created, new { sha });
            }

            case ("POST", "/git/commits"):
            {
                var parent = (string)body["parents"]![0]!;
                var tree = (string)body["tree"]!;
                var sha = ShaOf($"commit:{tree}:{parent}");
                Commits[sha] = (_trees[tree], (string)body["message"]!, parent);
                return Json(HttpStatusCode.Created, new { sha });
            }

            case ("POST", "/git/refs"):
            {
                var name = branchKey(((string)body["ref"]!)["refs/heads/".Length..]);
                if (Branches.ContainsKey(name)) return Json(HttpStatusCode.UnprocessableEntity, new { message = "Reference already exists" });
                var sha = (string)body["sha"]!;
                Branches[name] = new Dictionary<string, string>(FilesOfCommit(sha)!);
                _heads[name] = sha;
                return Json(HttpStatusCode.Created, new { @ref = body["ref"]!.ToString() });
            }

            case ("PATCH", _) when route.StartsWith("/git/refs/heads/", StringComparison.Ordinal):
            {
                var name = branchKey(Uri.UnescapeDataString(route["/git/refs/heads/".Length..]));
                var sha = (string)body["sha"]!;
                if (!Branches.ContainsKey(name)) return Json(HttpStatusCode.UnprocessableEntity, new { message = "Reference does not exist" });
                var current = CommitOf(name);
                if (Commits[sha].Parent != current) return Json(HttpStatusCode.UnprocessableEntity, new { message = "Update is not a fast forward" });
                Commits.TryAdd(current, (Branches[name], "", ""));  // the old commit stays readable
                Branches[name] = new Dictionary<string, string>(Commits[sha].Files);
                _heads[name] = sha;
                return Json(HttpStatusCode.OK, new { @ref = $"refs/heads/{name}" });
            }

            case ("POST", "/pulls"):
            {
                var head = (string)body["head"]!;
                var @base = (string)body["base"]!;
                if (!Branches.ContainsKey(head) || !Branches.ContainsKey(@base)) return Json(HttpStatusCode.UnprocessableEntity, new { message = "Validation Failed" });
                var n = Pulls.Count == 0 ? 1 : Pulls.Keys.Max() + 1;
                Pulls[n] = (head, @base, (string)body["title"]!);
                PullRequestsOpened.Add(body);
                return Json(HttpStatusCode.Created, PullJson(n, head, @base, (string)body["title"]!));
            }
        }

        return Json(HttpStatusCode.NotFound, new { message = "Not Found" });
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
