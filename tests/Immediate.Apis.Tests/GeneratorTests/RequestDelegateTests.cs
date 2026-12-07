using System.Globalization;
using Microsoft.CodeAnalysis;
using static Immediate.Apis.Tests.Utility;

namespace Immediate.Apis.Tests.GeneratorTests;

public sealed class RequestDelegateTests
{
	[Theory]
	[InlineData(false)]
#if NET10_0_OR_GREATER
	[InlineData(true)]
#endif
	public async Task SupportedQueryUsesCompiledDelegateWhenEnabled(bool enableGeneration) =>
		_ = await VerifyIgnoreImmediateHandlers(GenerateSupportedQuery(enableGeneration)).UseParameters(enableGeneration);

#if !NET10_0_OR_GREATER
	[Fact]
	public void OlderAspNetCoreVersionsUseRuntimeDelegatesWhenGenerationIsEnabled()
	{
		var baseline = GenerateSupportedQuery(enableGeneration: false);
		var optIn = GenerateSupportedQuery(enableGeneration: true);

		Assert.Equal(baseline.GeneratedTrees.Select(tree => tree.ToString()), optIn.GeneratedTrees.Select(tree => tree.ToString()));
	}
#endif

	[Fact]
	public async Task BodyBindingUsesRuntimeDelegate() =>
		_ = await VerifyIgnoreImmediateHandlers(GeneratorTestHelper.RunGenerator(BodyBindingSource(requireAll: false)));

	[Fact]
	public void BodyBindingReportsAnErrorWhenCompiledDelegatesAreRequired()
	{
		var diagnostic = GeneratorTestHelper.RunGeneratorWithDiagnostic(BodyBindingSource(requireAll: true), "IAPI0015");

		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("SaveUserCommand", diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
	}

	private static GeneratorDriverRunResult GenerateSupportedQuery(bool enableGeneration) =>
		GeneratorTestHelper.RunGenerator(
			$$"""
			#nullable enable
			using System.Threading;
			using System.Threading.Tasks;
			using Immediate.Apis.Shared;
			using Immediate.Handlers.Shared;
			using Microsoft.AspNetCore.Http;
			using Microsoft.AspNetCore.Mvc;

			{{(enableGeneration ? "[assembly: GenerateRequestDelegates]" : "")}}

			namespace Dummy;

			[Handler]
			[MapGet("/users/{userId}")]
			public static partial class GetUserQuery
			{
				public sealed class Query
				{
					[FromRoute(Name = "userId")]
					public required int Id { get; init; }

					[FromQuery]
					public int? Limit { get; init; }

					[FromHeader(Name = "X-Tenant")]
					public required string Tenant { get; init; }
				}

				private static ValueTask<int> HandleAsync([AsParameters] Query query, CancellationToken token) =>
					ValueTask.FromResult(query.Id + query.Limit.GetValueOrDefault());

				internal static IResult TransformResult(int count) => TypedResults.Ok(count);
			}
			""");

	private static string BodyBindingSource(bool requireAll) =>
		$$"""
		using System.Threading;
		using System.Threading.Tasks;
		using Immediate.Apis.Shared;
		using Immediate.Handlers.Shared;
		using Microsoft.AspNetCore.Mvc;

		[assembly: GenerateRequestDelegates(RequireAll = {{(requireAll ? "true" : "false")}})]

		namespace Dummy;

		[Handler]
		[MapPost("/users")]
		public static partial class SaveUserCommand
		{
			public sealed record Command(string Name);

			private static ValueTask<string> HandleAsync([FromBody] Command command, CancellationToken token) =>
				ValueTask.FromResult(command.Name);
		}
		""";
}
