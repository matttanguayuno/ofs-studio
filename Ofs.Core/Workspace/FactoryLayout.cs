namespace Ofs.Core.Workspace;

/// <summary>Classifies paths of a Factory tree per SPEC.md §2 (directory layout and identity).</summary>
public static class FactoryLayout
{
    public readonly record struct Classification(FileKind Kind, string? Name, string? Group = null);

    public static Classification Classify(string path)
    {
        var p = path.Replace('\\', '/').TrimStart('/');
        var parts = p.Split('/');
        var file = parts[^1];

        if (parts.Length == 1)
        {
            if (file == "factory.yaml") return new(FileKind.Factory, "factory");
            if (file.Equals("README.md", StringComparison.OrdinalIgnoreCase)) return new(FileKind.Readme, null);
            return new(FileKind.Other, null);
        }

        switch (parts[0])
        {
            case "imports" when parts.Length == 2 && IsYamlFile(file):
                return new(FileKind.Import, Stem(file));

            case "stages":
                return new(FileKind.StagePrompt, Stem(string.Join('/', parts[1..])));

            case "workers":
            {
                var (name, rest) = SplitIdentity(parts[1..]);
                if (name is null) break;
                if (rest.Length == 1 && rest[0] == "worker.md") return new(FileKind.Worker, name);
                if (rest.Length >= 2 && rest[0] == "skills")
                {
                    return file == "SKILL.md" && rest.Length >= 3
                        ? new(FileKind.WorkerSkill, rest[^2], name)
                        : new(FileKind.SkillAsset, null, name);
                }
                break;
            }

            case "skills":
                return file == "SKILL.md" && parts.Length >= 3
                    ? new(FileKind.Skill, parts[^2])
                    : new(FileKind.SkillAsset, null);

            case "automations":
            {
                var (name, rest) = SplitIdentity(parts[1..]);
                if (name is not null && rest is ["automation.md"]) return new(FileKind.Automation, name);
                break;
            }

            case "runners" or "routers" or "webhooks":
            {
                var kind = parts[0] switch { "runners" => FileKind.Runner, "routers" => FileKind.Router, _ => FileKind.Webhook };
                if (parts.Length == 2 && IsYamlFile(file)) return new(kind, Stem(file));
                if (parts.Length == 3 && parts[1].StartsWith('@') && IsYamlFile(file)) return new(kind, $"{parts[1]}/{Stem(file)}");
                break;
            }

            case "scorers":
            {
                var (name, rest) = SplitIdentity(parts[1..]);
                if (name is not null && rest is ["scorer.md"]) return new(FileKind.Scorer, name);
                break;
            }

            case "benchmarks" when parts.Length >= 3:
                if (parts.Length == 3 && file == "suite.yaml") return new(FileKind.BenchmarkSuite, parts[1]);
                if (parts.Length == 4 && parts[2] == "tasks" && IsYamlFile(file)) return new(FileKind.BenchmarkTask, Stem(file), parts[1]);
                break;
        }

        return new(FileKind.Other, null);
    }

    /// <summary>Handles plain names and direct-import override paths (<c>@alias/name</c>).</summary>
    private static (string? Name, string[] Tail) SplitIdentity(string[] parts)
    {
        if (parts.Length == 0) return (null, []);
        if (parts[0].StartsWith('@'))
        {
            return parts.Length >= 2 ? ($"{parts[0]}/{parts[1]}", parts[2..]) : (null, []);
        }

        return (parts[0], parts[1..]);
    }

    private static bool IsYamlFile(string file) => file.EndsWith(".yaml", StringComparison.Ordinal) || file.EndsWith(".yml", StringComparison.Ordinal);

    private static string Stem(string file)
    {
        var dot = file.LastIndexOf('.');
        return dot > 0 ? file[..dot] : file;
    }

    /// <summary>Directories never read as part of a Factory tree.</summary>
    public static bool IsIgnoredDirectory(string name) => name is ".git" or "node_modules" or "bin" or "obj" or ".vs" or ".idea";
}
