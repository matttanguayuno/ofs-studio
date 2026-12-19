using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OfsStudio.Tests;

/// <summary>A tiny in-memory GitHub: one repository whose branches each hold a set of text files.</summary>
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

    public static string ShaOf(string text) => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(text)));

    public string CommitOf(string branch) => ShaOf("commit:" + branch + ":" + string.Join("|", Branches[branch].OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));

    private string? BranchOfCommit(string sha) => Branches.Keys.FirstOrDefault(b => CommitOf(b) == sha);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        Requests.Add(url);
        var auth = request.Headers.Authorization?.Parameter;
        var authorized = !IsPrivate || (auth is not null && auth == AcceptedToken);
        if (auth is not null && auth != AcceptedToken) return Task.FromResult(Json(HttpStatusCode.Unauthorized, new { message = "Bad credentials" }));

        if (url.StartsWith(Raw, StringComparison.Ordinal))
        {
            // raw/{owner}/{repo}/{sha}/{path}
            var parts = url[(Raw.Length + 1)..].Split('/', 4);
            var branch = BranchOfCommit(parts[2]);
            var path = Uri.UnescapeDataString(parts[3]);
            if (IsPrivate || branch is null || !Branches[branch].TryGetValue(path, out var text)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }

        if (RateLimited)
        {
            var limited = Json(HttpStatusCode.Forbidden, new { message = "API rate limit exceeded for 1.2.3.4." });
            limited.Headers.Add("x-ratelimit-remaining", "0");
            limited.Headers.Add("x-ratelimit-reset", "1700000000");
            return Task.FromResult(limited);
        }

        var prefix = $"{Api}/repos/{Owner}/{Repo}";
        if (!url.StartsWith(prefix, StringComparison.Ordinal) || !authorized) return Task.FromResult(Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
        var rest = url[prefix.Length..];
        var query = rest.IndexOf('?');
        var route = query < 0 ? rest : rest[..query];

        if (route == "") return Task.FromResult(Json(HttpStatusCode.OK, new { owner = new { login = Owner }, name = Repo, default_branch = DefaultBranch, @private = IsPrivate, html_url = $"https://github.com/{Owner}/{Repo}" }));
        if (route == "/branches")
        {
            var page = rest.Contains("page=1") ? Branches.Keys.Select(b => new { name = b, commit = new { sha = CommitOf(b) } }).ToArray() : [];
            return Task.FromResult(Json(HttpStatusCode.OK, page));
        }

        if (route.StartsWith("/pulls/", StringComparison.Ordinal) && int.TryParse(route["/pulls/".Length..], out var n) && Pulls.TryGetValue(n, out var pr))
        {
            return Task.FromResult(Json(HttpStatusCode.OK, new
            {
                title = pr.Title, html_url = $"https://github.com/{Owner}/{Repo}/pull/{n}",
                head = new { @ref = pr.Head, sha = CommitOf(pr.Head) },
                @base = new { @ref = pr.Base, sha = CommitOf(pr.Base) },
            }));
        }

        if (route.StartsWith("/commits/", StringComparison.Ordinal))
        {
            var reference = Uri.UnescapeDataString(route["/commits/".Length..]);
            return Task.FromResult(Branches.ContainsKey(reference)
                ? Json(HttpStatusCode.OK, new { sha = CommitOf(reference) })
                : Json(HttpStatusCode.NotFound, new { message = "No commit found for SHA: " + reference }));
        }

        if (route.StartsWith("/compare/", StringComparison.Ordinal))
        {
            var shas = route["/compare/".Length..].Split("...");
            var head = BranchOfCommit(shas[1]);
            var mergeBase = head is not null && ForkedFrom.TryGetValue(head, out var from) ? CommitOf(from) : shas[0];
            return Task.FromResult(Json(HttpStatusCode.OK, new { merge_base_commit = new { sha = mergeBase } }));
        }

        if (route.StartsWith("/git/trees/", StringComparison.Ordinal))
        {
            var branch = BranchOfCommit(route["/git/trees/".Length..]);
            if (branch is null) return Task.FromResult(Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
            var tree = Branches[branch].Select(f => new { path = f.Key, type = "blob", sha = ShaOf(f.Value), size = Encoding.UTF8.GetByteCount(f.Value) }).ToArray();
            return Task.FromResult(Json(HttpStatusCode.OK, new { sha = "t", tree, truncated = false }));
        }

        if (route.StartsWith("/git/blobs/", StringComparison.Ordinal))
        {
            var sha = route["/git/blobs/".Length..];
            var text = Branches.Values.SelectMany(b => b.Values).FirstOrDefault(t => ShaOf(t) == sha);
            return Task.FromResult(text is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }

        return Task.FromResult(Json(HttpStatusCode.NotFound, new { message = "Not Found" }));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
