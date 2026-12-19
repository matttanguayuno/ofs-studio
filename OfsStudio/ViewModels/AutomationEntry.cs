using Ofs.Core.Model;

namespace OfsStudio.ViewModels;

/// <summary>
/// An automation drawn on the blueprint: a tag above the stage it starts, or above Start when it hands the work to
/// the worker that leads the blueprint. Automations that hand work straight to another worker skip the blueprint, so
/// they are not drawn.
/// </summary>
public sealed record AutomationEntry(AutomationModel Model, string? Stage, DiffMark Diff = DiffMark.None, int ErrorCount = 0)
{
    /// <summary>Starts the id of an automation's tag on the canvas, so it cannot clash with a stage name.</summary>
    public const string Prefix = "automation:";

    public string Id => Prefix + Model.Name;

    public string Name => Model.Name;

    public string Title => Model.Title;

    public string Path => Model.Path;

    public bool Enabled => Model.Enabled;

    /// <summary>The automation name in a canvas id, or null when the id is a stage.</summary>
    public static string? NameOf(string? id) =>
        id is not null && id.StartsWith(Prefix, StringComparison.Ordinal) ? id[Prefix.Length..] : null;

    public static bool IsEntryId(string? id) => NameOf(id) is not null;

    /// <summary>The automations that start work at this level of the blueprint.</summary>
    /// <param name="scope">The level drawn.</param>
    /// <param name="automations">Every automation to consider (on a comparison: those of both versions).</param>
    /// <param name="foreman">The factory's foreman, which an automation with no worker or stage hands its work to.</param>
    /// <param name="mark">How each automation changed, on a comparison.</param>
    /// <param name="errors">How many errors each automation file has.</param>
    public static List<AutomationEntry> For(BlueprintScope scope, IEnumerable<AutomationModel> automations, string? foreman,
        Func<AutomationModel, DiffMark>? mark = null, Func<AutomationModel, int>? errors = null)
    {
        var list = new List<AutomationEntry>();
        foreach (var a in automations)
        {
            if (a.Root is null || list.Any(x => x.Name == a.Name)) continue;
            string? stage;
            if (a.Stage is { } s)
            {
                if (scope.Find(s) is null) continue;
                stage = s;
            }
            else if (scope.Parent is null && (a.Worker is null || a.Worker == foreman || a.Worker == scope.Worker))
            {
                stage = null;
            }
            else
            {
                continue;
            }

            list.Add(new AutomationEntry(a, stage, mark?.Invoke(a) ?? DiffMark.None, errors?.Invoke(a) ?? 0));
        }

        return list;
    }

    /// <summary>An icon for what starts the automation: a clock for a schedule, a message for Slack, and so on.</summary>
    public string Glyph => Model.Triggers.FirstOrDefault()?.Provider switch
    {
        "schedule" => "\uE823",
        "slack" => "\uE8BD",
        "webhook" => Glyphs.Webhook,
        "github" => "\uE943",
        "linear" => "\uE9D5",
        _ => Glyphs.Automation,
    };

    /// <summary>"Slack: app mention", "Schedule: 0 14 * * 1 (UTC)".</summary>
    public static string TriggerText(TriggerModel t)
    {
        var provider = t.Provider switch
        {
            null => "Unknown",
            "github" => "GitHub",
            var p => char.ToUpperInvariant(p[0]) + p[1..],
        };
        if (t.IsSchedule && t.Cron is { } cron)
            return t.ScheduleName is { } n ? $"Schedule {n}: {cron} (UTC)" : $"Schedule: {cron} (UTC)";
        var what = t.Event?.Replace('_', ' ');
        return what is null ? provider : $"{provider}: {what}";
    }

    /// <summary>Where the automation hands over the work, in words.</summary>
    public string StartsText(BlueprintScope scope) => Stage is { } s
        ? $"Starts the work at the {scope.Find(s)?.Title ?? s} stage"
        : "Starts the work at Start";

    public string Tooltip(BlueprintScope scope)
    {
        var lines = new List<string> { Title };
        lines.AddRange(Model.Triggers.Select(t => "When: " + TriggerText(t)));
        lines.Add(StartsText(scope));
        if (!Enabled) lines.Add("Turned off");
        lines.Add("Double-click to open it.");
        return string.Join("\n", lines);
    }
}
