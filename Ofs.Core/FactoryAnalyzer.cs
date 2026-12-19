using Ofs.Core.Model;
using Ofs.Core.Validation;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;

namespace Ofs.Core;

public sealed class AnalysisResult
{
    public AnalysisResult(FactoryModel model, IReadOnlyList<Diagnostic> diagnostics)
    {
        Model = model;
        Diagnostics = diagnostics;
    }

    public FactoryModel Model { get; }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public int ErrorCount => Diagnostics.Count(d => d.Severity == Severity.Error);

    public int WarningCount => Diagnostics.Count(d => d.Severity == Severity.Warning);

    public IEnumerable<Diagnostic> For(string path) => Diagnostics.Where(d => d.FilePath == path);
}

/// <summary>Parses a Factory tree, validates every file against its schema, and checks the spec's cross-file rules.</summary>
public static class FactoryAnalyzer
{
    public static AnalysisResult Analyze(FactoryWorkspace workspace, SchemaValidator? schemas = null)
    {
        schemas ??= SchemaValidator.Shared;
        var model = new FactoryModel(workspace);
        var diags = new List<Diagnostic>();

        // factory.yaml first: its schemaVersion decides which schema applies to every file (SPEC §1).
        var factoryFile = workspace.FactoryYaml;
        if (factoryFile is null)
        {
            diags.Add(new Diagnostic(Severity.Error, "factory-missing", "A Factory tree must contain exactly one factory.yaml at its root.", null));
        }
        else
        {
            model.FactoryYaml = ParsedYaml.Parse(factoryFile.Text, factoryFile.Path);
            if (model.FactoryYaml.Error is { } e) diags.Add(e);
        }

        var validateSchemas = model.IsSupportedVersion;
        if (factoryFile is not null && model.FactoryYaml?.Root is not null && !validateSchemas)
        {
            var v = model.SchemaVersion;
            var line = model.FactoryYaml.Root.KeyNode("schemaVersion") is { } k ? model.FactoryYaml.LineOf(k) : 1;
            diags.Add(new Diagnostic(Severity.Warning, "schema-version",
                v is null
                    ? $"schemaVersion is missing. Open Factory Spec trees must declare schemaVersion: \"{FactoryModel.SpecVersion}\"; schema validation is skipped."
                    : v == "0.1"
                        ? "schemaVersion \"0.1\" is the historical v0.1 format; only the 0.2.0 schemas are bundled, so schema validation is skipped."
                        : $"schemaVersion \"{v}\" is not a public Open Factory Spec version (Warp Factories uses its own runtime schema). Schema validation is skipped; structural checks still run.",
                factoryFile.Path, line, 1));
        }

        if (validateSchemas && model.FactoryYaml is { Error: null })
        {
            diags.AddRange(schemas.Validate("factory.schema.json", model.FactoryYaml, factoryFile!.Path));
        }

        if (model.FactoryYaml?.Root is not null)
        {
            foreach (var repo in model.Root.Items("repositories"))
            {
                if (repo.Str("owner") is { } o && repo.Str("name") is { } n)
                {
                    model.Repositories.Add(new RepositoryRef(o, n, repo.Str("codeForge"), repo.Bool("deferred") ?? false, model.FactoryYaml.LineOf(repo)));
                }
            }

            try
            {
                model.Blueprint = BlueprintModel.Read(model.FactoryYaml);
            }
            catch (Exception ex)
            {
                diags.Add(new Diagnostic(Severity.Error, "blueprint", $"Could not read the blueprint: {ex.Message}", factoryFile!.Path));
            }
        }

        foreach (var file in workspace.Files)
        {
            if (file.Kind == FileKind.Factory) continue;
            var (yaml, body) = Parse(file, diags);

            if (validateSchemas && yaml is { Error: null } && file.Kind.SchemaFile() is { } schemaFile)
            {
                diags.AddRange(schemas.Validate(schemaFile, yaml, file.Path));
            }

            switch (file.Kind)
            {
                case FileKind.Worker:
                    model.Workers[file.Name!] = new WorkerModel(file, yaml, body);
                    break;
                case FileKind.Automation:
                    model.Automations.Add(new AutomationModel(file, yaml, body));
                    break;
                case FileKind.Runner:
                    model.Runners[file.Name!] = new RunnerModel(file, yaml, body);
                    break;
                case FileKind.Webhook:
                    model.Webhooks.Add(new WebhookModel(file, yaml, body));
                    break;
                case FileKind.Scorer:
                    model.Scorers.Add(new ScorerModel(file, yaml, body));
                    break;
                case FileKind.BenchmarkSuite:
                    model.Benchmarks.Add(new BenchmarkSuiteModel(file, yaml, body));
                    break;
                case FileKind.Import:
                    model.Imports[file.Name!] = new ImportModel(file, yaml, body);
                    break;
                case FileKind.Skill or FileKind.WorkerSkill:
                    model.Skills.Add(new SkillModel(file, yaml, body));
                    break;
                case FileKind.BenchmarkTask or FileKind.StagePrompt or FileKind.Router:
                    model.Others.Add(new GenericResource(file, yaml, body));
                    break;
            }
        }

        // Borrowed parts, once the host has loaded the shared sources onto the workspace.
        Sharing.SharedResolver.Apply(model, diags);

        // Link benchmark tasks to suites and worker skills to workers.
        foreach (var task in model.Others.Where(o => o.File.Kind == FileKind.BenchmarkTask).ToList())
        {
            var suite = model.Benchmarks.FirstOrDefault(b => b.Slug == task.File.Group);
            if (suite is null) continue;
            model.Others.Remove(task);
            suite.Tasks.Add(new BenchmarkTaskModel(task.File, task.Yaml, task.Body));
        }

        foreach (var skill in model.Skills.Where(s => s.Worker is not null).ToList())
        {
            if (model.Workers.TryGetValue(skill.Worker!, out var w))
            {
                model.Skills.Remove(skill);
                w.Skills.Add(skill);
            }
        }

        SpecRules.Check(model, diags);

        var ordered = diags
            .OrderBy(d => d.Severity)
            .ThenBy(d => d.FilePath == "factory.yaml" ? "" : d.FilePath, StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ToList();
        return new AnalysisResult(model, ordered);
    }

    internal static (ParsedYaml? Yaml, string? Body) Parse(FactoryFile file, List<Diagnostic> diags)
    {
        if (file.Kind.IsYaml())
        {
            var yaml = ParsedYaml.Parse(file.Text, file.Path);
            if (yaml.Error is { } e) diags.Add(e);
            else if (yaml.Root is not YamlDotNet.RepresentationModel.YamlMappingNode)
                diags.Add(new Diagnostic(Severity.Error, "yaml-shape", "The document must be a YAML mapping.", file.Path, 1, 1, "yaml"));
            return (yaml, null);
        }

        if (file.Kind.HasFrontmatter())
        {
            var fm = FrontmatterDocument.Split(file.Text);
            if (fm.Error is not null)
            {
                diags.Add(new Diagnostic(Severity.Error, "frontmatter", fm.Error, file.Path, 1, 1, "yaml"));
                if (!fm.HasFrontmatter) return (null, file.Text);
            }

            var yaml = ParsedYaml.Parse(fm.Yaml, file.Path, fm.YamlLineOffset);
            if (yaml.Error is { } e) diags.Add(e);
            return (yaml, fm.Body);
        }

        return (null, null);
    }
}
