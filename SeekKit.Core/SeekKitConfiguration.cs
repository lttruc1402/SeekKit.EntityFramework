namespace SeekKit.Core;

/// <summary>
/// Provides an API to extend SeekKit with custom type converters.
/// Passed as the second argument to <c>AddSeekKit(..., configure)</c>.
/// </summary>
public sealed class SeekKitConfiguration
{
    private readonly ITypeConverterRegistry _registry;
    private readonly IServiceCollection _services;

    public SeekKitConfiguration(ITypeConverterRegistry registry, IServiceCollection services)
    {
        _registry = registry;
        _services = services;
    }

    /// <summary>
    /// Registers a custom <see cref="TypeConverter{T}"/> for a type not supported out of the box.
    /// Built-in converters cover all .NET primitive types, <see cref="Guid"/>, <see cref="DateTime"/>,
    /// <c>DateOnly</c>, <c>TimeOnly</c>, <see cref="TimeSpan"/>, and their nullable variants.
    /// </summary>
    /// <typeparam name="T">The CLR type the converter handles.</typeparam>
    /// <param name="converter">The converter instance to register.</param>
    public SeekKitConfiguration AddConverter<T>(TypeConverter<T> converter)
    {
        _registry.Register(converter);
        return this;
    }


    public SeekKitConfiguration AddConverter<T>(Func<T, string?> toString, Func<string?, T> fromString)
    {
        return AddConverter(new DelegateTypeConverter<T>(toString, fromString));
    }


    public SeekKitConfiguration UseSeekSerializer<T>()
        where T : class, ISeekSerializer
    {
        _services.RemoveAll<ISeekSerializer>();
        _services.AddSingleton<ISeekSerializer, T>();
        return this;
    }

    /// <summary>
    /// Signs pagination tokens with HMAC-SHA256 so clients cannot tamper with or
    /// forge them. Tokens produced without the key (or with a different key) are
    /// rejected and treated as "first page".
    /// </summary>
    /// <param name="key">
    /// Secret key, at least 16 bytes — use a long random value (e.g. 32 bytes from
    /// a secure generator) stored in configuration, not in source code.
    /// </param>
    public SeekKitConfiguration UseHmacSigning(byte[] key)
    {
        _services.RemoveAll<ISeekSerializer>();
        _services.AddSingleton<ISeekSerializer>(new HmacSeekSerializer(key));
        return this;
    }

    /// <inheritdoc cref="UseHmacSigning(byte[])"/>
    public SeekKitConfiguration UseHmacSigning(string key)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        return UseHmacSigning(System.Text.Encoding.UTF8.GetBytes(key));
    }

    /// <summary>
    /// Like <see cref="UseHmacSigning(byte[])"/>, but also accepts tokens signed with one of
    /// <paramref name="previousKeys"/>, so the key can be rotated without breaking the tokens
    /// clients are holding. New tokens are always signed with <paramref name="key"/>.
    /// </summary>
    /// <remarks>
    /// With several instances, rotate in two deployments: first add the new key to
    /// <paramref name="previousKeys"/> everywhere, then make it <paramref name="key"/> and move
    /// the old one to <paramref name="previousKeys"/>. Drop the old key once its tokens are no
    /// longer in use, or right away if it leaked.
    /// </remarks>
    /// <param name="key">The key new tokens are signed with; at least 16 bytes.</param>
    /// <param name="previousKeys">Keys that are still accepted; at least 16 bytes each.</param>
    public SeekKitConfiguration UseHmacSigning(byte[] key, IEnumerable<byte[]> previousKeys)
    {
        if (previousKeys is null) throw new ArgumentNullException(nameof(previousKeys));
        _services.RemoveAll<ISeekSerializer>();
        _services.AddSingleton<ISeekSerializer>(new HmacSeekSerializer(key, previousKeys));
        return this;
    }

    /// <inheritdoc cref="UseHmacSigning(byte[], IEnumerable{byte[]})"/>
    public SeekKitConfiguration UseHmacSigning(string key, IEnumerable<string> previousKeys)
    {
        if (key is null) throw new ArgumentNullException(nameof(key));
        if (previousKeys is null) throw new ArgumentNullException(nameof(previousKeys));
        return UseHmacSigning(
            System.Text.Encoding.UTF8.GetBytes(key),
            previousKeys.Select(k => System.Text.Encoding.UTF8.GetBytes(k)));
    }
}
