using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Validation;

/// <summary>Validates YAML documents against the official Open Factory Spec 0.2.0 JSON Schemas.</summary>
public sealed partial class SchemaValidator
{
    private const string BaseUri = "https://open-factory-spec.local/schemas/";
    private static readonly Lazy<SchemaValidator> s_shared = new(() => new SchemaValidator());
    private readonly Dictionary<string, JsonSchema> _schemas = new(StringComparer.Ordinal);

    public static SchemaValidator Shared => s_shared.Value;

    public SchemaValidator()
    {
        var options = new BuildOptions { SchemaRegistry = new SchemaRegistry() };
        var asm = typeof(SchemaValidator).Assembly;
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("Ofs.Schemas.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            var file = res["Ofs.Schemas.".Length..];
            using var stream = asm.GetManifestResourceStream(res)!;
            using var reader = new StreamReader(stream);
            _schemas[file] = JsonSchema.FromText(reader.ReadToEnd(), options, new Uri(BaseUri + file));
        }
    }

    public IReadOnlyCollection<string> SchemaFiles => _schemas.Keys;

    /// <summary>The raw text of an embedded schema, for display.</summary>
    public static string? ReadSchemaText(string file)
    {
        using var stream = typeof(SchemaValidator).Assembly.GetManifestResourceStream("Ofs.Schemas." + file);
        return stream is null ? null : new StreamReader(stream).ReadToEnd();
    }

    public IReadOnlyList<Diagnostic> Validate(string schemaFile, ParsedYaml yaml, string filePath)
    {
        if (yaml.Root is null || !_schemas.TryGetValue(schemaFile, out var schema)) return [];

        var map = new YamlJson.SourceMap();
        var json = YamlJson.Convert(yaml.Root, map);
        using var document = JsonDocument.Parse(json?.ToJsonString() ?? "null");
        var element = document.RootElement;
        var results = schema.Evaluate(element, new EvaluationOptions { OutputFormat = OutputFormat.Hierarchical });
        if (results.IsValid) return [];

        var issues = new List<Issue>();
        Walk(results, issues, element);

        var diagnostics = new List<Diagnostic>();
        foreach (var issue in issues.DistinctBy(i => (i.Pointer, i.Message)))
        {
            var node = map.Find(issue.Pointer, issue.PreferKey);
            var line = node is null ? 1 : yaml.LineOf(node);
            var col = node is null ? 1 : yaml.ColumnOf(node);
            var where = issue.Pointer.Length == 0 ? "" : $"{PrettyPointer(issue.Pointer)}: ";
            diagnostics.Add(new Diagnostic(Severity.Error, "schema", where + issue.Message, filePath, line, col, "schema"));
        }

        return diagnostics;
    }

    private sealed record Issue(string Pointer, string Message, bool PreferKey = false);

    private static void Walk(EvaluationResults r, List<Issue> output, JsonElement root)
    {
        if (r.IsValid) return;
        var pointer = r.InstanceLocation.ToString();
        var details = r.Details ?? [];

        if (r.Errors is not null)
        {
            foreach (var (keyword, message) in r.Errors)
            {
                if (Rewrite(keyword, message, pointer, r, root, details.Count > 0) is { } issue) output.Add(issue);
            }
        }

        var parentPath = r.EvaluationPath.ToString();
        foreach (var group in details.GroupBy(d => Applicator(parentPath, d.EvaluationPath.ToString())))
        {
            switch (group.Key)
            {
                case "if" or "not":
                    continue;
                case "anyOf" when group.Any(d => d.IsValid):
                case "oneOf" when group.Count(d => d.IsValid) >= 1:
                    continue;
                case "anyOf" or "oneOf":
                    Alternatives(group.ToList(), output, root, pointer);
                    break;
                default:
                    foreach (var d in group) Walk(d, output, root);
                    break;
            }
        }
    }

    /// <summary>Report the most plausible branch of a failed anyOf/oneOf instead of every branch.</summary>
    private static void Alternatives(List<EvaluationResults> branches, List<Issue> output, JsonElement root, string pointer)
    {
        var collected = branches.Select(b =>
        {
            var list = new List<Issue>();
            Walk(b, list, root);
            return (Branch: b, Issues: list);
        }).ToList();

        // A branch whose value has the wrong type (or is the wrong constant) was clearly not the intended form.
        var plausible = collected.Where(c => !c.Issues.Any(i => i.Pointer == pointer && IsShapeMismatch(i.Message))).ToList();
        if (plausible.Count == 1)
        {
            output.AddRange(plausible[0].Issues);
            return;
        }

        var candidates = plausible.Count > 0 ? plausible : collected;
        var forms = candidates.Select(c => string.Join(", ", c.Issues.Where(i => i.Pointer == pointer).Select(i => i.Message.TrimEnd('.'))))
            .Where(s => s.Length > 0).Distinct().ToList();
        if (forms.Count > 1)
        {
            output.Add(new Issue(pointer, "Does not match any allowed form. Fix one of: " + string.Join(" — or — ", forms) + "."));
        }
        else
        {
            output.AddRange(candidates.OrderBy(c => c.Issues.Count).First().Issues);
        }
    }

    private static bool IsShapeMismatch(string message) => message.StartsWith("Expected type", StringComparison.Ordinal)
        || message.StartsWith("Must be exactly", StringComparison.Ordinal)
        || message.StartsWith("Does not match the required pattern", StringComparison.Ordinal);

    private static string Applicator(string parent, string child)
    {
        var rel = child.StartsWith(parent, StringComparison.Ordinal) ? child[parent.Length..] : child;
        var seg = rel.TrimStart('/').Split('/')[0];
        return seg;
    }

    private static Issue? Rewrite(string keyword, string message, string pointer, EvaluationResults r, JsonElement root, bool hasDetails)
    {
        switch (keyword)
        {
            case "properties" or "patternProperties" or "items" or "prefixItems" or "allOf" or "$ref" or "if" or "then"
                or "else" or "propertyNames" or "dependentSchemas" or "contains":
                return null;
            case "additionalProperties" when hasDetails:
                return null;
            case "anyOf" or "oneOf" when message.Contains("found 0", StringComparison.Ordinal):
                return null; // Reported by Alternatives().
            case "required":
            {
                var names = QuotedNames().Matches(message).Select(m => m.Groups[1].Value).ToList();
                return new Issue(pointer, names.Count == 1 ? $"Missing required property '{names[0]}'." : $"Missing required properties {string.Join(", ", names.Select(n => $"'{n}'"))}.");
            }

            case "type":
            {
                var m = TypeMessage().Match(message);
                return new Issue(pointer, m.Success ? $"Expected type {m.Groups[2].Value.Replace("\"", "")}, but found {m.Groups[1].Value}." : message);
            }

            case "const":
                return new Issue(pointer, $"Must be exactly {ConstValue(r) ?? message}.");
            case "enum":
                return new Issue(pointer, $"Value {Describe(root, pointer)} is not one of the allowed values{EnumValues(r)}.");
            case "pattern":
                return new Issue(pointer, $"Does not match the required pattern ({Describe(root, pointer)}).");
            case "minLength":
                return new Issue(pointer, "Must not be empty.");
            case "minItems":
                return new Issue(pointer, "Must contain at least one item.");
            case "minProperties":
                return new Issue(pointer, "Must contain at least one entry.");
            case "uniqueItems":
                return new Issue(pointer, "Items must be unique.");
            case "not":
                return new Issue(pointer, NotMessage(r) ?? "Uses a combination of properties that is not allowed here.");
            case "oneOf":
                return new Issue(pointer, "Matches more than one allowed form; remove the conflicting properties.");
            case "dependentRequired":
                return new Issue(pointer, message);
            case "":
            case "false":
            {
                var name = pointer[(pointer.LastIndexOf('/') + 1)..].Replace("~1", "/").Replace("~0", "~");
                var parentPath = r.EvaluationPath.ToString();
                return parentPath.EndsWith("/additionalProperties", StringComparison.Ordinal)
                    ? new Issue(pointer, $"Unknown property '{name}'. Use an 'x-' prefix for extensions.", PreferKey: true)
                    : new Issue(pointer, $"Property '{name}' is not allowed here.", PreferKey: true);
            }

            default:
                return new Issue(pointer, message);
        }
    }

    private static string? NotMessage(EvaluationResults r)
    {
        if (r.SchemaLocation.ToString().Contains("modelXorHarness", StringComparison.Ordinal))
            return "'model' and 'harness' are mutually exclusive.";

        switch (SubschemaKeyword(r, "not"))
        {
            case JsonObject o when o["enum"] is JsonArray values:
                return "Must not be one of: " + string.Join(", ", values.Select(v => v?.ToJsonString() ?? "null")) + ".";
            case JsonObject o when o["required"] is JsonArray req:
                return "Must not declare " + string.Join(" together with ", req.Select(v => $"'{v}'")) + ".";
            case JsonObject o when o["anyOf"] is JsonArray any && any.All(a => a?["required"] is JsonArray):
                var names = any.SelectMany(a => a!["required"]!.AsArray()).Select(v => $"'{v}'").Distinct();
                return "Must not declare any of " + string.Join(", ", names) + " here.";
            case JsonObject o when o["pattern"] is not null:
                return "Uses a reserved or disallowed value.";
            default:
                return null;
        }
    }

    private static string? ConstValue(EvaluationResults r) => SubschemaKeyword(r, "const")?.ToJsonString();

    private static string EnumValues(EvaluationResults r) =>
        SubschemaKeyword(r, "enum") is JsonArray arr ? " (" + string.Join(", ", arr.Select(v => v?.ToJsonString() ?? "null")) + ")" : "";

    private static JsonNode? SubschemaKeyword(EvaluationResults r, string keyword)
    {
        try
        {
            var loc = r.SchemaLocation;
            var file = loc.GetLeftPart(UriPartial.Path)[BaseUri.Length..];
            var fragment = Uri.UnescapeDataString(loc.Fragment.TrimStart('#'));
            var text = ReadSchemaText(file);
            if (text is null) return null;
            JsonNode? node = JsonNode.Parse(text);
            foreach (var seg in fragment.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var key = seg.Replace("~1", "/").Replace("~0", "~");
                if (node is JsonArray a && int.TryParse(key, out var i) && i < a.Count) node = a[i];
                else if (node is JsonObject o && o.ContainsKey(key)) node = o[key];
                else break; // Locations can end with a keyword index; stop at the deepest real subschema.
            }

            return node?[keyword];
        }
        catch
        {
            return null;
        }
    }

    private static string Describe(JsonElement root, string pointer)
    {
        var e = root;
        foreach (var seg in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = seg.Replace("~1", "/").Replace("~0", "~");
            if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var c)) e = c;
            else if (e.ValueKind == JsonValueKind.Array && int.TryParse(key, out var i) && i < e.GetArrayLength()) e = e[i];
            else return "?";
        }

        var s = e.ValueKind == JsonValueKind.String ? $"'{e.GetString()}'" : e.GetRawText();
        return s.Length > 60 ? s[..57] + "…" : s;
    }

    /// <summary>Turns <c>/blueprint/stages/a/to/0</c> into <c>blueprint.stages.a.to[0]</c>.</summary>
    public static string PrettyPointer(string pointer)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var seg in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = seg.Replace("~1", "/").Replace("~0", "~");
            if (int.TryParse(key, out _)) sb.Append('[').Append(key).Append(']');
            else sb.Append(sb.Length > 0 ? "." : "").Append(key);
        }

        return sb.ToString();
    }

    [GeneratedRegex("\"([^\"]+)\"")]
    private static partial Regex QuotedNames();

    [GeneratedRegex("Value is \"([^\"]+)\" but should be (.+)$")]
    private static partial Regex TypeMessage();
}
