
namespace SeekKit.Core;

/// <summary>
/// Converts keyset column values to and from their stable string representation
/// for cursor-token encoding. The default implementation delegates to registered
/// <see cref="TypeConverter{T}"/> instances.
/// </summary>
public interface ISeekValueConverter
{
    /// <summary>
    /// Converts <paramref name="value"/> to its stable string form for cursor encoding.
    /// Returns <c>null</c> when <paramref name="value"/> is <c>null</c>.
    /// </summary>
    /// <param name="value">The column value to convert.</param>
    /// <param name="type">The CLR type of the column.</param>
    string? ToString(object? value, Type type);

    /// <summary>
    /// Parses a cursor-encoded string back to the original CLR value.
    /// Returns <c>null</c> when <paramref name="value"/> is empty.
    /// </summary>
    /// <param name="value">The encoded string extracted from the cursor token.</param>
    /// <param name="type">The target CLR type.</param>
    object? FromString(string value, Type type);
}

internal sealed class SeekValueConverter : ISeekValueConverter
{
    private readonly ITypeConverterRegistry _registry;
    private static readonly Type _typeString = typeof(string);

    public SeekValueConverter(ITypeConverterRegistry registry)
    {
        _registry = registry;
    }

    public object? FromString(string value, Type type)
    {
        if (_typeString == type)
            return value;
        if (string.IsNullOrEmpty(value))
            return null;

        var converter = FindConverter(type);
        if (converter is not null)
            return converter.FromString(value);

        // Accepts the number ToString wrote (Enum.Parse takes numbers as well as names).
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying.IsEnum)
            return Enum.Parse(underlying, value);

        throw NoConverter(type);
    }

    // A converter registered for T also serves T?: null never reaches a converter.
    private ITypeConverter? FindConverter(Type type)
        => _registry.GetConverter(type)
        ?? (Nullable.GetUnderlyingType(type) is { } underlying ? _registry.GetConverter(underlying) : null);

    private static InvalidOperationException NoConverter(Type type)
    {
        var name = (Nullable.GetUnderlyingType(type) ?? type).Name;
        return new InvalidOperationException(
            $"No converter registered for type {name}, so it can't be used as a sort column. Register one: " +
            $"AddSeekKit(..., c => c.AddConverter<{name}>(value => ..., text => ...)).");
    }

    public string? ToString(object? value, Type type)
    {
        if (_typeString == type)
        {
            if(value == null) return null;
            return (string)value;
        }

        if (value == null)
            return null;

        var converter = FindConverter(type);
        if (converter is not null)
            return converter.ToString(value);

        // The number, not the name: renaming a member must not invalidate tokens.
        if (value is Enum enumValue)
            return enumValue.ToString("D");

        throw NoConverter(type);
    }
}