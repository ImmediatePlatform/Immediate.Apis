namespace Immediate.Apis.Shared;

/// <summary>
///     Enables compile-time request delegates for supported endpoints in this assembly.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, Inherited = false)]
public sealed class GenerateRequestDelegatesAttribute : Attribute
{
	/// <summary>
	///     Reports an error for endpoints that require runtime delegate creation.
	/// </summary>
	public bool RequireAll { get; set; }
}
