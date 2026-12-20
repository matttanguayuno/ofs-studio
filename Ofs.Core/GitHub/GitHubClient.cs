using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ofs.Core.Workspace;

namespace Ofs.Core.GitHub;

/// <param name="CanPush">True when the token may push to the repository (GitHub only says so to a token).</param>
public sealed record GitHubRepoInfo(string Owner, string Name, string DefaultBranch, bool IsPrivate, string HtmlUrl, bool CanPush = false)
{
    public string Slug => $"{Owner}/{Name}";
}

public sealed record GitHubBranch(string Name, string Sha);

/// <param name="HeadRepo">The repository the pull request's branch is in (<c>owner/name</c>): another one for a pull request from a fork.</param>
public sealed record GitHubPull(int Number, string Title, string HeadRef, string HeadSha, string BaseRef, string BaseSha, string HtmlUrl, string? HeadRepo = null);

/// <param name="Mode">Git's file mode: 100644 for a file, 100755 for one that can be run.</param>
public sealed record GitHubTreeEntry(string Path, string Sha, long Size, string Mode = "100644");

/// <summary>A file to write in a commit: its path in the repository, and its new text (null to delete it).</summary>
public sealed record GitHubFileChange(string Path, string? Text, string Mode = "100644");

/// <summary>Every file of one commit, from the Git Trees API.</summary>
public sealed record GitHubTree(string CommitSha, IReadOnlyList<GitHubTreeEntry> Files, bool Truncated)
{
    /// <summary>Folders that hold a factory.yaml ("" is the repository root), shallowest first.</summary>
    public IReadOnlyList<string> FactoryRoots => Files
        .Where(f => f.Path == "factory.yaml" || f.Path.EndsWith("/factory.yaml", StringComparison.Ordinal))
        .Select(f => f.Path.Length == "factory.yaml".Length ? "" : f.Path[..^"/factory.yaml".Length])
        .Where(root => !root.Split('/').Any(FactoryLayout.IsIgnoredDirectory))
        .OrderBy(root => root.Length == 0 ? 0 : root.Count(c => c == '/') + 1)
        .ThenBy(root => root, StringComparer.Ordinal)
        .ToList();
}

/// <summary>A GitHub request that failed, in words a person can act on.</summary>
public sealed class GitHubException(string message, bool tokenMightHelp = false, HttpStatusCode? status = null) : Exception(message)
{
    /// <summary>True when the repository may be private, or the hourly limit for requests without a token was hit.</summary>
    public bool TokenMightHelp { get; } = tokenMightHelp;

    public HttpStatusCode? Status { get; } = status;

    /// <summary>True when GitHub's hourly request limit was reached.</summary>
    public bool IsRateLimited { get; init; }

    /// <summary>When the hourly limit resets, as a local time such as "14:05", if GitHub said.</summary>
    public string? ResetsAt { get; init; }
}

/// <summary>
/// Reads repositories through GitHub's REST API. Without a token, file contents come from raw.githubusercontent.com,
/// which does not count against the API's limit of 60 requests an hour; with a token they come from the API.
/// The token stays in this object: it is never stored.
/// </summary>
public sealed class GitHubClient
{
    public const int MaxFileBytes = 1_000_000;
    public const int MaxFiles = 600;

    private static readonly HashSet<string> s_textExtensions =
        [".yaml", ".yml", ".md", ".json", ".txt", ".py", ".sh", ".js", ".ts", ".toml", ".cfg", ".ini", ""];

    private readonly HttpClient _http;

    public GitHubClient(HttpClient http, string? token = null, string apiBase = "https://api.github.com", string rawBase = "https://raw.githubusercontent.com")
    {
        _http = http;
        Token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        ApiBase = apiBase.TrimEnd('/');
        RawBase = rawBase.TrimEnd('/');
    }

    public string? Token { get; }

    public bool HasToken => Token is not null;

    public string ApiBase { get; }

    public string RawBase { get; }

    public async Task<GitHubRepoInfo> GetRepositoryAsync(string owner, string repo, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}", $"{owner}/{repo}", ct);
        var r = doc.RootElement;
        return new GitHubRepoInfo(
            r.GetProperty("owner").GetProperty("login").GetString() ?? owner,
            r.GetProperty("name").GetString() ?? repo,
            r.TryGetProperty("default_branch", out var b) ? b.GetString() ?? "main" : "main",
            r.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True,
            r.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : $"https://github.com/{owner}/{repo}",
            r.TryGetProperty("permissions", out var perms) && perms.TryGetProperty("push", out var push) && push.ValueKind == JsonValueKind.True);
    }

    /// <summary>Branches with the commit each points to (the first 300).</summary>
    public async Task<IReadOnlyList<GitHubBranch>> GetBranchesAsync(string owner, string repo, CancellationToken ct = default)
    {
        var all = new List<GitHubBranch>();
        for (var page = 1; page <= 3; page++)
        {
            using var doc = await GetJsonAsync($"repos/{owner}/{repo}/branches?per_page=100&page={page}", $"{owner}/{repo}", ct);
            var count = 0;
            foreach (var b in doc.RootElement.EnumerateArray())
            {
                count++;
                all.Add(new GitHubBranch(b.GetProperty("name").GetString()!, b.GetProperty("commit").GetProperty("sha").GetString()!));
            }

            if (count < 100) break;
        }

        return all;
    }

    public async Task<GitHubPull> GetPullAsync(string owner, string repo, int number, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}/pulls/{number}", $"pull request #{number} in {owner}/{repo}", ct);
        var r = doc.RootElement;
        return ReadPull(doc.RootElement);
    }

    private static GitHubPull ReadPull(JsonElement r)
    {
        var head = r.GetProperty("head");
        var @base = r.GetProperty("base");
        var number = r.GetProperty("number").GetInt32();
        return new GitHubPull(number, r.GetProperty("title").GetString() ?? $"#{number}",
            head.GetProperty("ref").GetString()!, head.GetProperty("sha").GetString()!,
            @base.GetProperty("ref").GetString()!, @base.GetProperty("sha").GetString()!,
            r.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "",
            head.TryGetProperty("repo", out var repo) && repo.ValueKind == JsonValueKind.Object && repo.TryGetProperty("full_name", out var name) ? name.GetString() : null);
    }

    /// <summary>The commit a branch, tag or commit id points to.</summary>
    public async Task<string> ResolveCommitAsync(string owner, string repo, string reference, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}/commits/{Uri.EscapeDataString(reference)}", $"'{reference}' in {owner}/{repo}", ct);
        return doc.RootElement.GetProperty("sha").GetString()!;
    }

    /// <summary>The newest commit both commits come from (where a branch started), from the Compare API.</summary>
    public async Task<string> GetMergeBaseAsync(string owner, string repo, string baseSha, string headSha, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}/compare/{baseSha}...{headSha}?per_page=1", $"the comparison of two commits in {owner}/{repo}", ct);
        return doc.RootElement.GetProperty("merge_base_commit").GetProperty("sha").GetString()!;
    }

    public async Task<GitHubTree> GetTreeAsync(string owner, string repo, string commitSha, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}/git/trees/{commitSha}?recursive=1", $"the files of {owner}/{repo}", ct);
        var files = new List<GitHubTreeEntry>();
        foreach (var e in doc.RootElement.GetProperty("tree").EnumerateArray())
        {
            if (e.GetProperty("type").GetString() != "blob") continue;
            files.Add(new GitHubTreeEntry(e.GetProperty("path").GetString()!, e.GetProperty("sha").GetString()!,
                e.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0,
                e.TryGetProperty("mode", out var m) ? m.GetString() ?? "100644" : "100644"));
        }

        var truncated = doc.RootElement.TryGetProperty("truncated", out var t) && t.ValueKind == JsonValueKind.True;
        return new GitHubTree(commitSha, files, truncated);
    }

    /// <summary>
    /// Reads the factory in folder <paramref name="root"/> ("" for the repository root) of a commit. Paths in the
    /// workspace are relative to that folder. Binary, large and ignored files are skipped.
    /// </summary>
    public async Task<FactoryWorkspace> LoadFactoryAsync(string owner, string repo, GitHubTree tree, string root, string displayName,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var prefix = root.Length == 0 ? "" : root.TrimEnd('/') + "/";
        var candidates = tree.Files
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(f => (Entry: f, Rel: f.Path[prefix.Length..]))
            .Where(f => f.Entry.Size <= MaxFileBytes)
            .Where(f => s_textExtensions.Contains(System.IO.Path.GetExtension(f.Rel).ToLowerInvariant()))
            .Where(f => !f.Rel.Split('/')[..^1].Any(FactoryLayout.IsIgnoredDirectory))
            // Files the spec gives a meaning first, so a factory inside a large repository keeps them all.
            .OrderBy(f => FactoryLayout.Classify(f.Rel).Kind == FileKind.Other ? 1 : 0)
            .ThenBy(f => f.Rel, StringComparer.Ordinal)
            .Take(MaxFiles)
            .ToList();
        if (!candidates.Any(c => c.Rel == "factory.yaml"))
            throw new GitHubException(root.Length == 0 ? "There is no factory.yaml at the root of this repository." : $"There is no factory.yaml in {root}.");

        var ws = new FactoryWorkspace(displayName);
        var texts = await GetTextsAsync(owner, repo, tree.CommitSha, candidates.Select(c => c.Entry).ToList(), progress, ct);
        for (var i = 0; i < candidates.Count; i++)
        {
            if (texts[i] is { } text) ws.Add(candidates[i].Rel, text);
        }

        return ws;
    }

    /// <summary>
    /// Reads the text files of a commit whose paths <paramref name="include"/> accepts, keyed by path. Binary,
    /// large and ignored files are skipped.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> GetTextFilesAsync(string owner, string repo, GitHubTree tree, Func<string, bool> include,
        CancellationToken ct = default)
    {
        var entries = tree.Files
            .Where(f => f.Size <= MaxFileBytes && include(f.Path))
            .Where(f => s_textExtensions.Contains(System.IO.Path.GetExtension(f.Path).ToLowerInvariant()))
            .Where(f => !f.Path.Split('/')[..^1].Any(FactoryLayout.IsIgnoredDirectory))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Take(MaxFiles)
            .ToList();
        var texts = await GetTextsAsync(owner, repo, tree.CommitSha, entries, null, ct);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < entries.Count; i++)
        {
            if (texts[i] is { } text) files[entries[i].Path] = text;
        }

        return files;
    }

    /// <summary>Reads files eight at a time. A binary file comes back as null.</summary>
    private async Task<string?[]> GetTextsAsync(string owner, string repo, string commitSha, IReadOnlyList<GitHubTreeEntry> entries,
        IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        var texts = new string?[entries.Count];
        var done = 0;
        using var gate = new SemaphoreSlim(8);
        var tasks = entries.Select(async (entry, i) =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var text = await GetFileTextAsync(owner, repo, commitSha, entry, ct);
                texts[i] = text.Contains('\0') ? null : text.TrimStart('\uFEFF');
            }
            finally
            {
                gate.Release();
                progress?.Report((Interlocked.Increment(ref done), entries.Count));
            }
        });
        await Task.WhenAll(tasks);
        return texts;
    }

    private async Task<string> GetFileTextAsync(string owner, string repo, string commitSha, GitHubTreeEntry entry, CancellationToken ct)
    {
        HttpRequestMessage request;
        if (HasToken)
        {
            request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/repos/{owner}/{repo}/git/blobs/{entry.Sha}");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.raw+json"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }
        else
        {
            var path = string.Join('/', entry.Path.Split('/').Select(Uri.EscapeDataString));
            request = new HttpRequestMessage(HttpMethod.Get, $"{RawBase}/{owner}/{repo}/{commitSha}/{path}");
        }

        using (request)
        {
            AddClientHeaders(request);
            using var response = await SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, entry.Path, ct);
            return await response.Content.ReadAsStringAsync(ct);
        }
    }

    // ---- writing (needs a token that may write) -----------------------------------------------------------------

    /// <summary>The login of the token's account.</summary>
    public async Task<string> GetLoginAsync(CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync("user", "your GitHub account", ct);
        return doc.RootElement.GetProperty("login").GetString()!;
    }

    /// <summary>
    /// The token's own copy (fork) of a repository, made if it has none. GitHub makes it in the background: its
    /// files can take a few seconds to show.
    /// </summary>
    public async Task<GitHubRepoInfo> ForkAsync(string owner, string repo, CancellationToken ct = default)
    {
        using var doc = await SendJsonAsync(HttpMethod.Post, $"repos/{owner}/{repo}/forks", new JsonObject(), $"a copy of {owner}/{repo} for you", ct);
        var r = doc.RootElement;
        return new GitHubRepoInfo(r.GetProperty("owner").GetProperty("login").GetString()!, r.GetProperty("name").GetString()!,
            r.TryGetProperty("default_branch", out var b) ? b.GetString() ?? "main" : "main",
            r.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True,
            r.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "", CanPush: true);
    }

    /// <summary>The tree (folder listing) of a commit.</summary>
    public async Task<string> GetCommitTreeAsync(string owner, string repo, string commitSha, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"repos/{owner}/{repo}/git/commits/{commitSha}", $"commit {commitSha[..Math.Min(7, commitSha.Length)]} in {owner}/{repo}", ct);
        return doc.RootElement.GetProperty("tree").GetProperty("sha").GetString()!;
    }

    /// <summary>A commit on top of <paramref name="parentSha"/> that changes <paramref name="files"/>; returns its id. No branch moves yet.</summary>
    public async Task<string> CreateCommitAsync(string owner, string repo, string parentSha, IReadOnlyList<GitHubFileChange> files, string message,
        CancellationToken ct = default)
    {
        var baseTree = await GetCommitTreeAsync(owner, repo, parentSha, ct);
        var entries = new JsonArray();
        foreach (var f in files)
        {
            var entry = new JsonObject { ["path"] = f.Path, ["mode"] = f.Mode, ["type"] = "blob" };
            if (f.Text is null) entry["sha"] = null;
            else entry["content"] = f.Text;
            entries.Add(entry);
        }

        string tree;
        using (var doc = await SendJsonAsync(HttpMethod.Post, $"repos/{owner}/{repo}/git/trees", new JsonObject { ["base_tree"] = baseTree, ["tree"] = entries }, $"the files of {owner}/{repo}", ct))
        {
            tree = doc.RootElement.GetProperty("sha").GetString()!;
        }

        var body = new JsonObject { ["message"] = message, ["tree"] = tree, ["parents"] = new JsonArray(parentSha) };
        using var commit = await SendJsonAsync(HttpMethod.Post, $"repos/{owner}/{repo}/git/commits", body, $"a commit in {owner}/{repo}", ct);
        return commit.RootElement.GetProperty("sha").GetString()!;
    }

    /// <summary>Makes a branch at a commit. Returns false when a branch of that name already exists.</summary>
    public async Task<bool> TryCreateBranchAsync(string owner, string repo, string branch, string commitSha, CancellationToken ct = default)
    {
        try
        {
            using var _ = await SendJsonAsync(HttpMethod.Post, $"repos/{owner}/{repo}/git/refs",
                new JsonObject { ["ref"] = $"refs/heads/{branch}", ["sha"] = commitSha }, $"branch '{branch}' in {owner}/{repo}", ct);
            return true;
        }
        catch (GitHubException ex) when (ex.Status == HttpStatusCode.UnprocessableEntity && ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
    }

    /// <summary>
    /// Moves a branch forward to a commit made on top of it. Fails, changing nothing, when the branch got other
    /// commits in the meantime.
    /// </summary>
    public async Task MoveBranchAsync(string owner, string repo, string branch, string commitSha, CancellationToken ct = default)
    {
        try
        {
            using var _ = await SendJsonAsync(new HttpMethod("PATCH"), $"repos/{owner}/{repo}/git/refs/heads/{Escape(branch)}",
                new JsonObject { ["sha"] = commitSha, ["force"] = false }, $"branch '{branch}' in {owner}/{repo}", ct);
        }
        catch (GitHubException ex) when (ex.Status == HttpStatusCode.UnprocessableEntity)
        {
            throw new GitHubException($"Branch '{branch}' got new commits since you opened it, so your edits weren't added. Open it again to get them, or propose your edits as a new pull request.", false, ex.Status);
        }
    }

    public async Task<GitHubPull> CreatePullAsync(string owner, string repo, string title, string body, string head, string baseBranch, CancellationToken ct = default)
    {
        var request = new JsonObject { ["title"] = title, ["body"] = body, ["head"] = head, ["base"] = baseBranch };

        // From a fork (owner:branch), the repository's maintainers may then push fixes to it.
        if (head.Contains(':')) request["maintainer_can_modify"] = true;
        using var doc = await SendJsonAsync(HttpMethod.Post, $"repos/{owner}/{repo}/pulls", request, $"a pull request in {owner}/{repo}", ct);
        return ReadPull(doc.RootElement);
    }

    private static string Escape(string branch) => string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));

    private async Task<JsonDocument> SendJsonAsync(HttpMethod method, string relative, JsonNode body, string what, CancellationToken ct)
    {
        if (!HasToken) throw new GitHubException("Proposing a change needs a GitHub token that can write to the repository.", true);
        using var request = new HttpRequestMessage(method, $"{ApiBase}/{relative}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        AddClientHeaders(request);
        using var response = await SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, what, ct, writing: true);
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private async Task<JsonDocument> GetJsonAsync(string relative, string what, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/{relative}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (HasToken) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        AddClientHeaders(request);
        using var response = await SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, what, ct);
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static void AddClientHeaders(HttpRequestMessage request)
    {
        // GitHub requires a User-Agent; browsers send their own and refuse to let pages set it.
        if (!OperatingSystem.IsBrowser()) request.Headers.UserAgent.ParseAdd("OfsStudio");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new GitHubException($"Could not reach GitHub: {ex.Message}");
        }
    }

    private async Task<GitHubException> ErrorAsync(HttpResponseMessage response, string what, CancellationToken ct, bool writing = false)
    {
        var status = response.StatusCode;
        var message = "";
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? "";
            }
        }
        catch (Exception)
        {
            // Keep the status alone.
        }

        var limited = response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.FirstOrDefault() == "0";
        if (limited || (status == HttpStatusCode.Forbidden && message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)))
        {
            var at = response.Headers.TryGetValues("x-ratelimit-reset", out var r) && long.TryParse(r.FirstOrDefault(), out var epoch)
                ? $"{DateTimeOffset.FromUnixTimeSeconds(epoch).ToLocalTime():HH:mm}"
                : null;
            var reset = at is null ? "" : $" It resets at {at}.";
            return HasToken
                ? new GitHubException($"GitHub's request limit for this token was reached.{reset}", false, status) { IsRateLimited = true, ResetsAt = at }
                : new GitHubException($"GitHub allows 60 requests an hour without a token, and that limit was reached.{reset} Add a token to keep going.", true, status) { IsRateLimited = true, ResetsAt = at };
        }

        // GitHub answers 404 rather than 403 when a token can read a repository but not change it.
        if (writing && status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            return new GitHubException($"GitHub didn't let this token make {what}{(message.Length > 0 && message != "Not Found" ? $" ({message})" : "")}. The token needs Contents and Pull requests set to \"Read and write\" for this repository.", false, status);
        }

        if (writing && status == HttpStatusCode.UnprocessableEntity)
        {
            return new GitHubException($"GitHub couldn't make {what}{(message.Length > 0 ? $": {message}" : ".")}", false, status);
        }

        return status switch
        {
            HttpStatusCode.NotFound when HasToken => new GitHubException($"GitHub could not find {what}. Check the name, and that the token can read this repository.", false, status),
            HttpStatusCode.NotFound => new GitHubException($"GitHub could not find {what}. If the repository is private, add a token.", true, status),
            HttpStatusCode.Unauthorized => new GitHubException("GitHub did not accept the token. Check it, or leave the token empty for public repositories.", true, status),
            HttpStatusCode.Forbidden => new GitHubException($"GitHub refused to show {what}{(message.Length > 0 ? $": {message}" : ".")}", !HasToken, status),
            _ => new GitHubException($"GitHub answered {(int)status} for {what}{(message.Length > 0 ? $": {message}" : ".")}", false, status),
        };
    }
}
