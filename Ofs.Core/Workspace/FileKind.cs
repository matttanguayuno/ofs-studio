namespace Ofs.Core.Workspace;

public enum FileKind
{
    Factory,
    Import,
    StagePrompt,
    Worker,
    WorkerSkill,
    Skill,
    SkillAsset,
    Automation,
    Runner,
    Router,
    Webhook,
    Scorer,
    BenchmarkSuite,
    BenchmarkTask,
    Readme,
    Other,
}

public static class FileKindExtensions
{
    /// <summary>True for Markdown files with a YAML frontmatter block that the spec defines.</summary>
    public static bool HasFrontmatter(this FileKind kind) => kind is FileKind.Worker or FileKind.Automation or FileKind.Scorer
        or FileKind.Skill or FileKind.WorkerSkill;

    public static bool IsYaml(this FileKind kind) => kind is FileKind.Factory or FileKind.Import or FileKind.Runner or FileKind.Router
        or FileKind.Webhook or FileKind.BenchmarkSuite or FileKind.BenchmarkTask;

    /// <summary>The official JSON Schema file validating this kind, if any.</summary>
    public static string? SchemaFile(this FileKind kind) => kind switch
    {
        FileKind.Factory => "factory.schema.json",
        FileKind.Import => "import.schema.json",
        FileKind.Worker => "worker.schema.json",
        FileKind.Automation => "automation.schema.json",
        FileKind.Runner => "runner.schema.json",
        FileKind.Webhook => "webhook.schema.json",
        FileKind.Scorer => "scorer.schema.json",
        FileKind.BenchmarkSuite => "benchmark-suite.schema.json",
        FileKind.BenchmarkTask => "benchmark-task.schema.json",
        _ => null,
    };
}
