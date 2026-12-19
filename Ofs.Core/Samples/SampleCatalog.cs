using Ofs.Core.Workspace;

namespace Ofs.Core.Samples;

public sealed record SampleInfo(string Id, string Title, string Description);

/// <summary>Sample Factory trees embedded in the library (usable on every platform, including WebAssembly).</summary>
public static class SampleCatalog
{
    private const string Prefix = "Ofs.Samples/";

    public static IReadOnlyList<SampleInfo> Samples { get; } =
    [
        new("acme-engineering", "Acme engineering", "A complete example: five stages, a human approval and a build-and-review loop."),
        new("uno-app", "Uno app factory", "An Uno Platform app's factory: every change is run and checked on desktop, web, iOS and Windows, with screenshots for the reviewer."),
        new("quickstart", "Single-repo quickstart", "The smallest working factory: a coordinator and one coding agent, no workflow diagram."),
        new("needs-fixes", "Needs fixes", "Broken on purpose, to show how mistakes are reported."),
    ];

    public static FactoryWorkspace Load(string id)
    {
        var asm = typeof(SampleCatalog).Assembly;
        var ws = new FactoryWorkspace(id);
        foreach (var name in asm.GetManifestResourceNames())
        {
            var normalized = name.Replace('\\', '/');
            if (!normalized.StartsWith(Prefix + id + "/", StringComparison.Ordinal)) continue;
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            ws.Add(normalized[(Prefix.Length + id.Length + 1)..], reader.ReadToEnd());
        }

        if (ws.Files.Count == 0) throw new ArgumentException($"Unknown sample '{id}'.", nameof(id));
        return ws;
    }

    /// <summary>A minimal valid Factory to start from.</summary>
    public static FactoryWorkspace CreateNew(string name)
    {
        var ws = new FactoryWorkspace(name);
        ws.Add("factory.yaml", $"""
            schemaVersion: "0.2.0"
            name: {name}
            description: Describe what this factory builds.

            repositories:
              - owner: your-org
                name: your-repo

            workerDefaults:
              model: claude-sonnet-4-6
              runner: linux-standard

            blueprint:
              worker: foreman
              start:
                to: triage
              stages:
                triage:
                  worker: foreman
                  prompt: Assess the incoming request and decide how to proceed.
                  to:
                    - stage: implement
                      when: The request is a well-defined code change.
                    - stage: handoff
                      when: The request is a question or is unclear.
                implement:
                  worker: implementer
                  prompt: Implement the change, run the tests, and open a pull request.
                  to: handoff
                handoff:
                  worker: foreman
                  prompt: Report the result to the requester.
                  to: end

            """, isNew: true);
        ws.Add("workers/foreman/worker.md", """
            ---
            description: Routes incoming work through the blueprint.
            workerRole: foreman
            ---
            You are the foreman. Follow the blueprint in factory.yaml.

            """, isNew: true);
        ws.Add("workers/implementer/worker.md", """
            ---
            description: Implements scoped code changes.
            workerRole: implement
            ---
            Make minimal, well-tested changes and open a pull request.

            """, isNew: true);
        ws.Add("runners/linux-standard.yaml", """
            description: Standard Linux build sandbox.
            instanceShape:
              vcpus: 4
              memoryGb: 8
            platform:
              os: linux
              linux:
                dockerImage: node:22-bookworm

            """, isNew: true);
        return ws;
    }
}
