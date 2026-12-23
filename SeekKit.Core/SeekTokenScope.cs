using System.Collections;

namespace SeekKit.Core;

/// <summary>Computes the fingerprint of the values passed to <c>WithTokenScope</c>.</summary>
internal static class SeekTokenScope
{
    /// <summary>Returns <see langword="null"/> (no scope) when there are no values at all.</summary>
    public static string? Compute(object?[]? values)
    {
        // WithTokenScope(null) binds to params as a null array: one null value was meant.
        values ??= [null];

        return values.Length == 0 ? null : Fnv1a.ToText(Add(Fnv1a.Start, values));
    }

    private static uint Add(uint hash, IEnumerable values)
    {
        hash = Fnv1a.Add(hash, '[');
        foreach (var value in values)
            hash = AddValue(hash, value);
        return Fnv1a.Add(hash, ']');
    }

    private static uint AddValue(uint hash, object? value)
    {
        switch (value)
        {
            case null:
                return Fnv1a.Add(hash, 'n');

            case string text:
                return AddText(hash, text);

            case bool flag:
                return AddText(hash, flag ? "true" : "false");

            // The default date formats drop fractions of a second.
            case DateTime or DateTimeOffset:
#if NET6_0_OR_GREATER
            case TimeOnly:
#endif
                return AddText(hash, ((IFormattable)value).ToString("O", CultureInfo.InvariantCulture));

            // Numbers, Guid, enums, DateOnly, TimeSpan, ...
            case IFormattable formattable:
                return AddText(hash, formattable.ToString(null, CultureInfo.InvariantCulture));

            case IEnumerable sequence:
                return Add(hash, sequence);

            default:
                // object.ToString() is usually just the type name, which would make every
                // value look the same — the one failure a scope must not have.
                throw new ArgumentException(
                    $"WithTokenScope can't tell values of type {value.GetType().Name} apart. " +
                    "Pass strings, numbers, bool, Guid, enums, dates, or sequences of those.", nameof(value));
        }
    }

    // Length-prefixed, so ("ab", "c") and ("a", "bc") differ.
    private static uint AddText(uint hash, string text)
        => Fnv1a.Add(Fnv1a.Add(Fnv1a.Add(hash, text.Length.ToString(CultureInfo.InvariantCulture)), ':'), text);
}
