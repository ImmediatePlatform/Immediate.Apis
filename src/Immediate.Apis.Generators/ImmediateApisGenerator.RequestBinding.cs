using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Immediate.Apis.Generators;

public sealed partial class ImmediateApisGenerator
{
	private static CompiledRequest? GetCompiledRequest(ITypeSymbol requestType)
	{
		if (requestType is not INamedTypeSymbol
			{
				TypeKind: TypeKind.Class,
				DeclaredAccessibility: Accessibility.Public,
				IsAbstract: false,
				IsFileLocal: false,
				NullableAnnotation: not NullableAnnotation.Annotated,
				BaseType.SpecialType: SpecialType.System_Object,
			} request
			|| !request.InstanceConstructors.Any(c => c is { DeclaredAccessibility: Accessibility.Public, Parameters: [] })
			|| request.GetMembers().OfType<IFieldSymbol>().Any(field => field.IsRequired))
		{
			return null;
		}

		var parameters = new List<CompiledParameter>();
		foreach (var property in request.GetMembers().OfType<IPropertySymbol>())
		{
			// For a parameterless request, ASP.NET Core binds properties with a public setter.
			if (property is not { DeclaredAccessibility: Accessibility.Public, SetMethod.DeclaredAccessibility: Accessibility.Public })
				continue;

			if (GetCompiledParameter(property) is not { } parameter)
				return null;

			parameters.Add(parameter);
		}

		return new(parameters.ToEquatableReadOnlyList());
	}

	private static CompiledParameter? GetCompiledParameter(IPropertySymbol property)
	{
		if (property is not { IsStatic: false, IsIndexer: false, GetMethod: { DeclaredAccessibility: Accessibility.Public } getter }
			|| !SyntaxFacts.IsValidIdentifier(property.Name)
			|| getter.GetReturnTypeAttributes().Any(ChangesReadNullability))
		{
			return null;
		}

		var propertyType = property.Type;
		var isNullableValueType = propertyType.OriginalDefinition.SpecialType is SpecialType.System_Nullable_T;
		var valueType = isNullableValueType ? ((INamedTypeSymbol)propertyType).TypeArguments[0] : propertyType;
		if (!IsCompiledScalar(valueType))
			return null;

		var isString = valueType.SpecialType is SpecialType.System_String;
		if (isString && property.NullableAnnotation is NullableAnnotation.None)
			return null;

		string? source = null;
		var bindingName = property.Name;
		foreach (var attribute in property.GetAttributes())
		{
			if (attribute.AttributeClass is not { } attributeType)
				continue;

			if (GetCompiledBindingSource(attributeType) is { } bindingSource)
			{
				if (source is not null)
					return null;

				source = bindingSource;
				bindingName = attribute.NamedArguments.FirstOrDefault(p => p.Key is "Name").Value.Value as string ?? property.Name;
			}
			else if (ChangesReadNullability(attribute) || IsUnsupportedBindingAttribute(attributeType))
			{
				return null;
			}
		}

		if (source is null || bindingName.Length == 0)
			return null;

		return new(
			Name: property.Name,
			Type: propertyType.WithNullableAnnotation(property.NullableAnnotation).ToDisplayString(DisplayNameFormatters.FullyQualifiedWithNullableFormat),
			ValueType: valueType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
			Source: source,
			BindingName: SymbolDisplay.FormatLiteral(bindingName, quote: true),
			IsOptional: isNullableValueType || isString && property.NullableAnnotation is NullableAnnotation.Annotated,
			IsString: isString
		);
	}

	private static string? GetCompiledBindingSource(INamedTypeSymbol attributeType) =>
		attributeType is { ContainingType: null, ContainingAssembly.Name: "Microsoft.AspNetCore.Mvc.Core", ContainingNamespace.IsMicrosoftAspNetCoreMvc: true }
			? attributeType.Name switch
			{
				"FromRouteAttribute" => "Route",
				"FromQueryAttribute" => "Query",
				"FromHeaderAttribute" => "Header",
				_ => null,
			}
			: null;

	private static bool ChangesReadNullability(AttributeData attribute) =>
		attribute.AttributeClass?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) is
			"global::System.Diagnostics.CodeAnalysis.MaybeNullAttribute"
			or "global::System.Diagnostics.CodeAnalysis.NotNullAttribute";

	private static bool IsUnsupportedBindingAttribute(INamedTypeSymbol attributeType) =>
		attributeType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) is
			"global::System.ComponentModel.TypeConverterAttribute"
			or "global::Microsoft.AspNetCore.Http.AsParametersAttribute"
			or "global::Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute"
		|| attributeType.AllInterfaces.Any(i => i.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) is
			"global::Microsoft.AspNetCore.Http.Metadata.IFromRouteMetadata"
			or "global::Microsoft.AspNetCore.Http.Metadata.IFromQueryMetadata"
			or "global::Microsoft.AspNetCore.Http.Metadata.IFromHeaderMetadata"
			or "global::Microsoft.AspNetCore.Http.Metadata.IFromBodyMetadata"
			or "global::Microsoft.AspNetCore.Http.Metadata.IFromFormMetadata"
			or "global::Microsoft.AspNetCore.Http.Metadata.IFromServiceMetadata");

	private static bool IsCompiledScalar(ITypeSymbol type) =>
		type.SpecialType is SpecialType.System_String or SpecialType.System_Boolean
			or SpecialType.System_SByte or SpecialType.System_Byte
			or SpecialType.System_Int16 or SpecialType.System_UInt16
			or SpecialType.System_Int32 or SpecialType.System_UInt32
			or SpecialType.System_Int64 or SpecialType.System_UInt64
		|| type is INamedTypeSymbol
		{
			Name: "Guid",
			Arity: 0,
			ContainingType: null,
			ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
			ContainingAssembly.Name: "System.Runtime" or "System.Private.CoreLib",
		};

	private sealed record CompiledRequest(EquatableReadOnlyList<CompiledParameter> Parameters);

	private sealed record CompiledParameter(
		string Name,
		string Type,
		string ValueType,
		string Source,
		string BindingName,
		bool IsOptional,
		bool IsString
	);
}
