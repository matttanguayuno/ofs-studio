using System.Windows.Input;
using Microsoft.UI.Xaml.Media;
using Ofs.Core.Graph;
using Ofs.Core.Model;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

/// <summary>How a stage or a path differs from the version it is compared with.</summary>
public enum DiffMark
{
    None,
    Added,
    Removed,
    Changed,

    /// <summary>A sub-workflow whose own settings are the same but whose stages changed.</summary>
    ChangedInside,

    /// <summary>The stage is the same, but something it uses changed: its worker, a skill, its runner, its prompt file.</summary>
    Affected,
}

public static class DiffMarks
{
    public static string BrushKey(DiffMark mark) => mark switch
    {
        DiffMark.Added => "DiffAddedBrush",
        DiffMark.Removed => "DiffRemovedBrush",
        DiffMark.Affected => "DiffAffectedBrush",
        _ => "DiffChangedBrush",
    };

    public static string TintKey(DiffMark mark) => mark switch
    {
        DiffMark.Added => "DiffAddedTintBrush",
        DiffMark.Removed => "DiffRemovedTintBrush",
        DiffMark.Affected => "DiffAffectedTintBrush",
        _ => "DiffChangedTintBrush",
    };

    public static DiffMark From(Ofs.Core.Compare.ChangeKind kind) => kind switch
    {
        Ofs.Core.Compare.ChangeKind.Added => DiffMark.Added,
        Ofs.Core.Compare.ChangeKind.Removed => DiffMark.Removed,
        _ => DiffMark.Changed,
    };
}

public enum ChipKind
{
    Gate,
    Scope,
    File,
    Shared,

    /// <summary>This factory changed a borrowed stage (who does it, its settings, its gates).</summary>
    Changed,
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class ChipViewModel(ChipKind kind, string glyph, string text, string? tooltip = null)
{
    public ChipKind Kind { get; } = kind;

    public string Glyph { get; } = glyph;

    public string Text { get; } = text;

    public string Tooltip { get; } = tooltip ?? text;

    public bool IsGate => Kind == ChipKind.Gate;

    public bool IsScope => Kind == ChipKind.Scope;

    public bool IsNeutral => Kind is ChipKind.File;

    public bool IsShared => Kind == ChipKind.Shared;

    public bool IsChanged => Kind == ChipKind.Changed;
}

/// <summary>Visual model of one node of the blueprint canvas.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class StageNodeViewModel : ObservableObject
{
    public string Id { get; init; } = "";

    public NodeKind Kind { get; init; }

    public BlueprintStage? Stage { get; init; }

    public string Title { get; init; } = "";

    /// <summary>The stage key when it differs from the title (displayName set).</summary>
    public string? Key { get; init; }

    public bool HasKey => !string.IsNullOrEmpty(Key);

    public string Glyph { get; init; } = Glyphs.Document;

    public string? WorkerText { get; init; }

    public bool HasWorker => !string.IsNullOrEmpty(WorkerText);

    public Brush? WorkerBrush { get; init; }

    public Brush? WorkerTint { get; init; }

    /// <summary>"inline" or "child run" (SPEC §5.3 execution model).</summary>
    public string? ModeText { get; init; }

    public bool HasMode => !string.IsNullOrEmpty(ModeText);

    public IReadOnlyList<ChipViewModel> Chips { get; init; } = [];

    public bool HasChips => Chips.Count > 0;

    public int ErrorCount { get; init; }

    public bool HasErrors => ErrorCount > 0;

    public string ErrorText => ErrorCount.ToString();

    public bool IsTerminal => Kind is NodeKind.Start or NodeKind.End;

    /// <summary>An automation's tag, drawn above what it starts.</summary>
    public bool IsEntry => Kind == NodeKind.Entry;

    public AutomationEntry? Automation { get; init; }

    /// <summary>Shown on hover over the card (automation tags).</summary>
    public string? Tooltip { get; init; }

    /// <summary>A turned-off automation is drawn faded.</summary>
    public bool IsDisabled { get; init; }

    public bool IsStart => Kind == NodeKind.Start;

    public bool IsEnd => Kind == NodeKind.End;

    /// <summary>Double-clicking opens the stages inside (its own, or borrowed ones).</summary>
    public bool IsScope => Stage?.Nested is not null;

    public ICommand? OpenScopeCommand { get; init; }

    /// <summary>Shows the Open button on the card: the stage has stages inside and they can be opened.</summary>
    public bool CanOpen => IsScope && OpenScopeCommand is not null;

    /// <summary>The parameter of <see cref="OpenScopeCommand"/>.</summary>
    public string? StageName => Stage?.Name;

    public string OpenTooltip => Stage?.Nested is { } inside ? $"See the {inside.Stages.Count} stages inside" : "";

    public string OpenAutomationName => $"Open {Title}";

    /// <summary>Opens an automation's file (given its path), on double-click of its tag.</summary>
    public ICommand? OpenCommand { get; init; }

    /// <summary>False on a comparison diagram, which cannot be edited.</summary>
    public bool IsEditable { get; init; } = true;

    public string? WorkerTooltip => IsEditable ? "Click to choose who does this stage" : null;

    public DiffMark Diff { get; init; }

    public bool HasDiff => Diff != DiffMark.None;

    /// <summary>Overrides the tag's text, as in "Worker changed" on a stage whose worker changed.</summary>
    public string? DiffNote { get; init; }

    /// <summary>A longer explanation of the tag, shown on hover.</summary>
    public string? DiffTooltip { get; init; }

    public string DiffText => DiffNote ?? Diff switch
    {
        DiffMark.Added => "New",
        DiffMark.Removed => "Removed",
        DiffMark.Changed => "Changed",
        DiffMark.ChangedInside => "Changed inside",
        _ => "",
    };

    public Brush? DiffBrush => HasDiff ? WorkerPalette.Resource(DiffMarks.BrushKey(Diff)) : null;

    public Brush? DiffTint => HasDiff ? WorkerPalette.Resource(DiffMarks.TintKey(Diff)) : null;

    /// <summary>A removed stage, or an automation that is turned off, is drawn faded.</summary>
    public double CardOpacity => Diff == DiffMark.Removed || IsDisabled ? 0.55 : 1;

    [ObservableProperty]
    private bool _isSelected;
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class EdgeLabelViewModel : ObservableObject
{
    public string Text { get; init; } = "";

    public int Order { get; init; }

    public string OrderText => Order.ToString();

    public bool IsLoop { get; init; }

    public string Tooltip { get; init; } = "";

    public DiffMark Diff { get; init; }

    public bool HasDiff => Diff != DiffMark.None;

    public Brush? DiffBrush => HasDiff ? WorkerPalette.Resource(DiffMarks.BrushKey(Diff)) : null;

    [ObservableProperty]
    private bool _isHighlighted;
}

/// <summary>Everything the canvas needs to draw one scope.</summary>
public sealed class BlueprintGraph
{
    public GraphLayout Layout { get; init; } = new();

    public IReadOnlyDictionary<string, StageNodeViewModel> Nodes { get; init; } = new Dictionary<string, StageNodeViewModel>();

    public IReadOnlyDictionary<LayoutEdge, EdgeLabelViewModel> Labels { get; init; } = new Dictionary<LayoutEdge, EdgeLabelViewModel>();

    /// <summary>On a comparison diagram: the paths that were added, removed or changed.</summary>
    public IReadOnlyDictionary<LayoutEdge, DiffMark> EdgeDiffs { get; init; } = new Dictionary<LayoutEdge, DiffMark>();
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class BreadcrumbItem(string title, BlueprintScope scope, bool isLast, ICommand? command = null)
{
    public ICommand? Command { get; } = command;

    public bool IsLink => !IsLast;

    public string Title { get; } = title;

    public BlueprintScope Scope { get; } = scope;

    public bool IsLast { get; } = isLast;

    public bool HasSeparator => !IsLast;
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class LegendItem(string name, Brush brush, int stageCount)
{
    public string Name { get; } = name;

    public Brush Brush { get; } = brush;

    public string Detail { get; } = stageCount == 1 ? "1 stage" : $"{stageCount} stages";
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class SettingRow(string setting, string value, string source, bool isOverride)
{
    public string Setting { get; } = setting;

    public string Value { get; } = value;

    public string Source { get; } = source;

    public bool IsOverride { get; } = isOverride;

    public bool IsInherited => !IsOverride;

    public bool HasSource => !string.IsNullOrEmpty(Source);
}
