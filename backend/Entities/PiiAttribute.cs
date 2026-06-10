namespace Coeurva.Api.Entities;

/// <summary>
/// Marks a string property as Personally Identifiable Information (PII).
/// PiiMapper uses this to encrypt before DB writes and decrypt after DB reads.
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class PiiAttribute : Attribute;
