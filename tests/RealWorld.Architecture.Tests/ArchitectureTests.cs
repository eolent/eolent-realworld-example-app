using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Eolent.Architecture;

namespace RealWorld.Architecture.Tests;

/// <summary>The architecture rules of Eolent modules (ADR 0004 and 0009) applied to this solution. They pass today and fail the pull request that breaks them.</summary>
public sealed class ArchitectureTests
{
    private static readonly ArchitectureOptions Options = new() { Prefix = "RealWorld", HostProjects = ["RealWorld.Host"], SolutionTestProjects = ["RealWorld.Architecture.Tests", "RealWorld.Integration.Tests"] };
    private static readonly ArchitectureChecks Rules = new(Options);
    private static readonly string Root = ProjectGraph.FindRoot("RealWorld.slnx");
    private static readonly ProjectGraph Graph = ProjectGraph.Load(Root, Options);

    private static string RulesFolder => typeof(ArchitectureTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(static a => a.Key == "EolentLayerRulesFolder").Value
        ?? throw new InvalidOperationException("The rules folder of the Eolent.Architecture package is not known.");

    [Fact]
    public void The_graph_is_not_empty_so_no_rule_passes_vacuously()
    {
        Assert.NotEmpty(Graph.Sources);
    }

    [Fact]
    public void Projects_follow_the_naming_and_folder_layout()
    {
        var layout = Rules.Layout(Graph);
        Assert.True(layout.Count == 0, string.Join(Environment.NewLine, layout));
    }

    [Fact]
    public void Project_references_point_inward_and_between_modules_only_through_Contracts()
    {
        Assert.Empty(Rules.References(Graph));
    }

    [Fact]
    public void A_module_declares_in_its_manifest_every_module_it_uses()
    {
        Assert.Empty(Rules.DeclaredDependencies(Graph));
    }

    [Fact]
    public void Layer_projects_reference_no_package_or_framework_their_layer_bans()
    {
        Assert.Empty(Rules.Packages(Graph, RulesFolder));
    }

    // Examines every layer assembly that the test project can see (it references every project under src): the types must depend on no namespace their layer bans.
    [Fact]
    public void Compiled_layer_types_depend_on_no_namespace_their_layer_bans()
    {
        var failures = new List<string>();
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "RealWorld.*.dll"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var (kind, _, layer) = Rules.Classify(name);
            if (kind != "layer")
            {
                continue;
            }

            failures.AddRange(TypeRules.Violations(Assembly.LoadFrom(file), LayerRules.Load(RulesFolder, layer)).Select(type => $"{name}: {type} depends on a namespace the {layer} layer bans"));
        }

        Assert.Empty(failures);
    }
}
