using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immediate.Apis.Generators;

public sealed partial class ImmediateApisGenerator
{
	private static readonly DiagnosticDescriptor s_unsupportedCompiledEndpoint = new(
		id: "IAPI0015",
		title: "Endpoint requires runtime request delegate creation",
		messageFormat: "Cannot generate a request delegate for `{0}` because {1}",
		category: "ImmediateApis",
		defaultSeverity: DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	private sealed record CompiledEndpoint(
		CompiledRequest Request,
		string HttpMethod,
		string HandlerReturnType,
		string? ResultType,
		bool IsTextResult,
		string? ResultMetadataType,
		bool HasRequestMetadata,
		bool HasRequestParameterMetadata
	);

	private sealed record RequestDelegateError(Location Location, string Reason);

	private static (CompiledEndpoint? Endpoint, RequestDelegateError? Error) GetCompiledEndpoint(
		Compilation compilation,
		INamedTypeSymbol endpoint,
		IMethodSymbol handleMethod,
		IMethodSymbol? transformMethod,
		string parameterAttribute,
		string mapMethod,
		string? httpMethod
	)
	{
		if (compilation.GetTypeByMetadataName("Immediate.Apis.Shared.GenerateRequestDelegatesAttribute") is not { } attributeType
			|| compilation.Assembly.GetAttributes().FirstOrDefault(
				attribute => SymbolEqualityComparer.Default.Equals(attributeType, attribute.AttributeClass)
			) is not { } optIn)
		{
			return default;
		}

		var requireAll = optIn.NamedArguments.Any(pair => pair is { Key: "RequireAll", Value.Value: true });
		(CompiledEndpoint?, RequestDelegateError?) Unsupported(string reason) =>
			(default, requireAll ? new(endpoint.Locations[0], reason) : null);

		if (compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Routing.RouteHandlerServices")
			is not { ContainingAssembly.Identity.Version.Major: >= 11 })
		{
			return Unsupported("compile-time request delegates require ASP.NET Core 11 or later");
		}

		var parameter = handleMethod.Parameters[0];
		if (parameterAttribute is not "global::Microsoft.AspNetCore.Http.AsParametersAttribute"
			|| parameter.NullableAnnotation is NullableAnnotation.Annotated
			|| GetCompiledRequest(parameter.Type) is not { } request)
		{
			return Unsupported("the request must be a non-nullable AsParameters type with a public parameterless constructor and explicitly bound scalar route, query, or header properties");
		}

		var resultType = transformMethod?.ReturnType
			?? (handleMethod.ReturnType is INamedTypeSymbol { IsValueTask1: true, TypeArguments: [{ } result] } ? result : null);
		var isTextResult = resultType?.SpecialType is SpecialType.System_String;
		if (resultType is not null && !isTextResult
			&& !Implements(resultType, compilation, "Microsoft.AspNetCore.Http.IResult"))
		{
			return Unsupported("the endpoint must return IResult, string, or no result");
		}

		var resultTypeName = resultType?.ToDisplayString(DisplayNameFormatters.FullyQualifiedWithNullableFormat);
		var returnType = resultTypeName is null
			? "global::System.Threading.Tasks.Task"
			: $"global::System.Threading.Tasks.Task<{resultTypeName}>";
		return (
			new(
				request,
				SymbolDisplay.FormatLiteral(httpMethod ?? mapMethod[3..].ToUpperInvariant(), quote: true),
				returnType,
				resultTypeName,
				isTextResult,
				resultType is not null && HasEndpointMetadata(resultType, compilation)
					? resultType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
					: null,
				HasEndpointMetadata(parameter.Type, compilation),
				Implements(parameter.Type, compilation, "Microsoft.AspNetCore.Http.Metadata.IEndpointParameterMetadataProvider")
			),
			null
		);
	}

	private static bool HasEndpointMetadata(ITypeSymbol type, Compilation compilation) =>
		Implements(type, compilation, "Microsoft.AspNetCore.Http.Metadata.IEndpointMetadataProvider");

	private static bool Implements(ITypeSymbol type, Compilation compilation, string interfaceName) =>
		compilation.GetTypeByMetadataName(interfaceName) is { } interfaceType
		&& (SymbolEqualityComparer.Default.Equals(type, interfaceType)
			|| type.AllInterfaces.Any(candidate => SymbolEqualityComparer.Default.Equals(candidate, interfaceType)));
}
