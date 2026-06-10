using System.Reflection;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;

namespace Coeurva.Api.Infrastructure;

/// <summary>
/// Encrypts and decrypts all [Pii]-annotated string properties on a model in-place.
/// Call EncryptInPlace before a Dapper INSERT/UPDATE and DecryptInPlace after a SELECT.
/// </summary>
public sealed class PiiMapper<T>
{
    private readonly IEncryptionService _encryption;
    private static readonly PropertyInfo[] PiiProperties =
        typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite
                        && p.PropertyType == typeof(string)
                        && p.IsDefined(typeof(PiiAttribute), inherit: true))
            .ToArray();

    public PiiMapper(IEncryptionService encryption) => _encryption = encryption;

    /// <summary>Encrypts all [Pii] fields on <paramref name="model"/>. Mutates in-place.</summary>
    public void EncryptInPlace(T model)
    {
        foreach (var prop in PiiProperties)
        {
            if (prop.GetValue(model) is string plaintext)
                prop.SetValue(model, _encryption.Encrypt(plaintext));
        }
    }

    /// <summary>Decrypts all [Pii] fields on <paramref name="model"/>. Mutates in-place.</summary>
    public void DecryptInPlace(T model)
    {
        foreach (var prop in PiiProperties)
        {
            if (prop.GetValue(model) is string ciphertext)
                prop.SetValue(model, _encryption.Decrypt(ciphertext));
        }
    }
}
