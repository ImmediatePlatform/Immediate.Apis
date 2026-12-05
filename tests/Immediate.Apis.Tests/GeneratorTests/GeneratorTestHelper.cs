using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Immediate.Apis.Generators;
using Immediate.Handlers.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Immediate.Apis.Tests.GeneratorTests;

public static class GeneratorTestHelper
{
	public static GeneratorDriverRunResult RunGenerator(
		[StringSyntax("c#-test")] string source,
		params ReadOnlySpan<string> skippedSteps
	) => RunGenerator(source, skippedSteps, expectedDiagnosticId: null);

	public static Diagnostic RunGeneratorWithDiagnostic(
		[StringSyntax("c#-test")] string source,
		string expectedDiagnosticId
	) => Assert.Single(RunGenerator(source, [], expectedDiagnosticId).Diagnostics);

	private static GeneratorDriverRunResult RunGenerator(
		string source,
		ReadOnlySpan<string> skippedSteps,
		string? expectedDiagnosticId
	)
	{
		var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest);

		var syntaxTree = CSharpSyntaxTree.ParseText(
			source,
			options,
			cancellationToken: TestContext.Current.CancellationToken
		);

		var compilation = CSharpCompilation.Create(
			assemblyName: "Tests",
			syntaxTrees: [syntaxTree],
			references:
			[
				..Utility.NetCoreAssemblies,
				..Utility.GetMetadataReferences(),
			],
			options: new(
				outputKind: OutputKind.DynamicallyLinkedLibrary
			)
		);

		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			generators:
			[
				new ImmediateApisGenerator().AsSourceGenerator(),
				new ImmediateHandlersGenerator().AsSourceGenerator(),
			],
			parseOptions: options,
			optionsProvider: new OptionsProvider(),
			driverOptions: new GeneratorDriverOptions(default, trackIncrementalGeneratorSteps: true)
		);

		driver = RunGenerator(driver, compilation, expectedDiagnosticId);
		var result = driver.GetRunResult();

		VerifyIncrementality(driver, compilation, options, skippedSteps, expectedDiagnosticId);

		return result;
	}

	private static GeneratorDriver RunGenerator(
		GeneratorDriver driver,
		Compilation compilation,
		string? expectedDiagnosticId
	)
	{
		driver = driver
			.RunGeneratorsAndUpdateCompilation(
				compilation,
				out var outputCompilation,
				out var diagnostics,
				TestContext.Current.CancellationToken
			);

		Assert.Empty(
			outputCompilation
				.GetDiagnostics(TestContext.Current.CancellationToken)
				.Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
		);

		if (expectedDiagnosticId is null)
			Assert.Empty(diagnostics);
		else
			Assert.Equal(expectedDiagnosticId, Assert.Single(diagnostics).Id);
		return driver;
	}

	private static void VerifyIncrementality(
		GeneratorDriver driver,
		Compilation compilation,
		CSharpParseOptions options,
		ReadOnlySpan<string> skippedSteps,
		string? expectedDiagnosticId
	)
	{
		var clone = compilation.Clone().AddSyntaxTrees(
			CSharpSyntaxTree.ParseText(
				"// dummy",
				options,
				cancellationToken: TestContext.Current.CancellationToken
			)
		);

		driver = RunGenerator(driver, clone, expectedDiagnosticId);

		if (
			driver.GetRunResult() is not
			{
				Results:
				[
				{
					TrackedOutputSteps: { } outputSteps,
					TrackedSteps: { } trackedSteps,
				},
					_
				],
			}
		)
		{
			Assert.Fail("Unable to verify incrementality.");
			return;
		}

		foreach (var (_, step) in outputSteps)
			AssertSteps(step);

		foreach (var step in TrackedSteps)
		{
			if (skippedSteps.Contains(step))
			{
				if (trackedSteps.ContainsKey(step))
					Assert.Fail($"Step `{step}` should have been skipped, but is present.");
			}
			else
			{
				if (!trackedSteps.TryGetValue(step, out var outputs))
					Assert.Fail($"Step `{step}` expected, but is missing.");

				AssertSteps(outputs);
			}
		}
	}

	private static ReadOnlySpan<string> TrackedSteps =>
		new string[]
		{
			"AssemblyName",
			"RootNamespace",
			"Endpoints",
			"EndpointsDictionary",
			"RouteGroupsDictionary",
		};

	private static void AssertSteps(
		ImmutableArray<IncrementalGeneratorRunStep> steps
	)
	{
		var outputs = steps.SelectMany(o => o.Outputs);

		Assert.All(outputs, o => Assert.True(o.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached));
	}

	private sealed class OptionsProvider : AnalyzerConfigOptionsProvider
	{
		private static readonly AnalyzerConfigOptions s_options =
			new DictionaryAnalyzerOptions(
				new(StringComparer.OrdinalIgnoreCase)
				{
					["build_property.rootnamespace"] = "Immediate.Apis.Testing",
				}
			);

		public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => s_options;
		public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => s_options;
		public override AnalyzerConfigOptions GlobalOptions => s_options;
	}

	private sealed class DictionaryAnalyzerOptions(Dictionary<string, string> properties) : AnalyzerConfigOptions
	{
		public override bool TryGetValue(string key, out string value)
			=> properties.TryGetValue(key, out value!);
	}
}
