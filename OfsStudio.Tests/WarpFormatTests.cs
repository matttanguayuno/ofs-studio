using Ofs.Core;
using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

/// <summary>Factories written by Warp Factories (schemaVersion v1alpha1) should open without false errors.</summary>
public class WarpFormatTests
{
    [Test]
    public void Capitalized_roles_count()
    {
        var ws = new FactoryWorkspace("linear");
        ws.Add("factory.yaml", """
            schemaVersion: v1alpha1
            name: blueprint-linear
            repositories: []
            workerDefaults:
              model: auto
            blueprint:
              worker: foreman
              start:
                to: extract
              stages:
                extract:
                  worker: foreman
                  prompt: Extract the facts.
                  to: end
            """);
        ws.Add("workers/foreman/worker.md", "---\ndescription: Routes work.\nworkerRole: FOREMAN\n---\nYou are the foreman.\n");
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty(string.Join("\n", result.Diagnostics));
        result.Model.Foreman!.Name.Should().Be("foreman");
    }

    [Test]
    public void Workers_from_a_shared_blueprint_count()
    {
        var ws = new FactoryWorkspace("uno-lab");
        ws.Add("factory.yaml", """
            schemaVersion: v1alpha1
            name: Uno Lab
            codeForges:
              - GITHUB
            repositories:
              - owner: someone
                name: app
                codeForge: GITHUB
            workerDefaults:
              model: auto-genius
              runner: default
            blueprint:
              extends: warp/core@^1
              workers:
                warp/core/task-worker: warp.core.task-worker
            """);
        ws.Add("runners/default.yaml", "description: Default sandbox.\n");
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity != Severity.Info && d.Code != "schema-version").Should().BeEmpty(string.Join("\n", result.Diagnostics));
    }
}
